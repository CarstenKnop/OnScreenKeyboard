using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Threading;
using OnScreenKeyboard.App.Native;
using OnScreenKeyboard.App.Services;
using OnScreenKeyboard.App.Views;
using OnScreenKeyboard.Core.Engine;
using OnScreenKeyboard.Core.Layout;
using OnScreenKeyboard.Prediction;
using static OnScreenKeyboard.App.Native.NativeMethods;

namespace OnScreenKeyboard.App;

/// <summary>
/// Everything between a key press and the application that receives it: key repeat, word
/// suggestions, emoji, lock-key indicators, and keeping the Windows keyboard layout of the
/// target window in step with the layout shown on the keys.
/// </summary>
internal sealed partial class MainWindow
{
    private const ushort ScanBackspace = 0x0E;
    private const ushort ScanSpace = 0x39;
    private const ushort ScanEnter = 0x1C;

    /// <summary>Added to the pointer numbers of the keys beside the emoji picker, so they never collide with the keys' own.</summary>
    private const int PanelPointerOffset = 1 << 20;

    /// <summary>How long a requested layout switch may take before the keyboard reports a mismatch.</summary>
    private const long SwitchWaitMs = 1500;

    /// <summary>Characters that belong right after a word: the space a suggestion added goes away before them.</summary>
    private const string AttachingPunctuation = ".,!?:;)";

    /// <summary>How often a keyboard that closes by itself waits again for a finger on it before it closes anyway.</summary>
    private const int MaxAutoHideWaits = 3;

    /// <summary>How long after the focus left text fields a keyboard that opened by itself closes.</summary>
    private const int AutoHideMs = 450;

    /// <summary>
    /// The same, counted from a finger that came down on another window (see <see cref="OnTouchedElsewhere"/>):
    /// long enough for a tap on a text field to end and for its focus to be reported, which keeps the keyboard.
    /// </summary>
    private const int AutoHideAfterTouchMs = 1500;

    /// <summary>
    /// How long after the mouse pad was last used a text field that loses the focus lost it to the pad: a click
    /// made with the pad takes a moment to arrive (Windows holds the button of a tap for 0.2 s), and the
    /// application another to move the focus.
    /// </summary>
    private const int PadFocusMs = 4000;

    /// <summary>The most repeats one tick of the repeat timer sends (see <see cref="OnRepeatTick"/>).</summary>
    private const int MaxRepeatsAtOnce = 4;

    private readonly DispatcherTimer _repeatTimer = new(DispatcherPriority.Input);
    private readonly DispatcherTimer _pollTimer = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(150) };
    private readonly DispatcherTimer _autoHideTimer = new() { Interval = TimeSpan.FromMilliseconds(AutoHideMs) };
    private readonly Dictionary<string, Task<LoadedDictionary?>> _dictionaries = new(StringComparer.OrdinalIgnoreCase);
    private ForegroundTracker? _foreground;
    private bool _repeating;

    /// <summary>When the repeating key went down (a Stopwatch timestamp).</summary>
    private long _repeatStart;

    /// <summary>How many repeats the repeating key has had (counted, sent or let go).</summary>
    private int _repeatsSent;
    private bool _capsLock;
    private bool _numLock = true;
    private bool _scrollLock;
    private bool _textFocused;
    private int _autoHideWaits;
    private int _dictionaryVersion;
    private string? _dictionaryId;
    private LoadedDictionary? _dictionary;

    private nint _targetWindow;

    /// <summary>When <see cref="_targetWindow"/> was last seen in front (a Stopwatch timestamp).</summary>
    private long _targetSeen;
    private nint _targetHkl;
    private string _targetKlid = "";
    private bool _targetBlocked;
    private bool _layoutMismatch;
    private nint _switchWindow;
    private long _switchTime;
    private IReadOnlyList<Suggestion> _shownSuggestions = [];

    /// <summary>Where the pointer was when the last suggestion was inserted.</summary>
    private POINT? _acceptCursor;

    /// <summary>
    /// The user touched a text field in another application (from the text-field watcher).
    /// <paramref name="window"/> is the window that contains the field, 0 when unknown;
    /// <paramref name="touchTimestamp"/> is when the finger went down (a Stopwatch timestamp), null when unknown.
    /// </summary>
    public void OnTextFieldTouched(bool isPassword, bool isTerminal, Int32Rect? field, nint window = 0, long? touchTimestamp = null)
    {
        _textFocused = true;
        _autoHideTimer.Stop();
        SetFieldKind(isPassword, isTerminal);

        // The tap may have put the caret anywhere, also in the same field: start the word afresh.
        _tracker.OnCaretMoved(touchTimestamp);

        // "Open by itself" decides whether a hidden keyboard opens. One that is open follows the field
        // either way: to its monitor, pushing its window up, and forward from behind a full-screen window.
        if (_shown || _settings.AutoShow || _options.AutoShow)
        {
            ShowKeyboard(automatic: true, field, window);
            if (_settings.EditorAutoOpen && !isPassword && !isTerminal)
            {
                OpenEditorSoon();
            }
        }
    }

    /// <summary>
    /// The app carries on after an error: the keyboard lets go of every key, finger and button and
    /// forgets the word being typed, but stays where and as it is.
    /// </summary>
    public void RecoverAfterError()
    {
        try
        {
            ReleaseAllInput();
        }
        catch (Exception)
        {
            // At the very least nothing may stay pressed in Windows.
            _sender.ReleaseEverything();
        }

        try
        {
            _tracker.StartAfresh();
        }
        catch (Exception)
        {
            // The suggestion bar could not be cleared; the word is forgotten all the same.
        }
    }

    /// <summary>
    /// A touch moved focus into a text field without landing on it (a window brought forward, a pan) while
    /// only a tap right on the field opens the keyboard; called after the finger lifted. An open keyboard
    /// follows the field as for a touched field; a hidden one stays hidden.
    /// </summary>
    public void FollowTouchedField(Int32Rect? field, nint window)
    {
        if (_shown)
        {
            ShowKeyboard(automatic: true, field, window);
        }
    }

    /// <summary>
    /// Keyboard focus entered a text field, by touch or otherwise. <paramref name="focusTimestamp"/>
    /// is when the watcher saw it (a Stopwatch timestamp), null when unknown.
    /// </summary>
    public void OnTextFocusGained(bool isPassword, bool isTerminal, long? focusTimestamp = null)
    {
        _textFocused = true;
        _autoHideTimer.Stop();
        SetFieldKind(isPassword, isTerminal);

        // Keys typed after the focus moved went to the new field already: their word gets no suggestions.
        _tracker.OnFocusMoved(focusTimestamp);
    }

    /// <summary>
    /// A finger or pen went down on another window: it may move the caret, so the space after the
    /// last suggestion no longer goes away before punctuation. And a keyboard that opened by itself and only
    /// stayed for the mouse pad (see <see cref="PadInUse"/>) closes now, as it would have when the focus left
    /// the text field: the user has gone on to something else. A tap on a text field keeps it open.
    /// </summary>
    public void OnTouchedElsewhere()
    {
        _tracker.CancelAutoSpace();
        if (_shown && _autoShown && _settings.AutoHide && !_textFocused && !EditorInUse && _touchpadPanel?.IsInUse != true)
        {
            _touchpadPanel?.Leave();
            _autoHideWaits = 0;
            _autoHideTimer.Stop();
            _autoHideTimer.Interval = TimeSpan.FromMilliseconds(AutoHideAfterTouchMs);
            _autoHideTimer.Start();
        }
    }

    /// <summary>Keyboard focus left text fields: a keyboard that opened by itself closes again shortly.</summary>
    public void OnTextFocusLost()
    {
        if (EditorInUse)
        {
            // The focus went to the text editor, and comes back when its text is sent.
            return;
        }

        _textFocused = false;
        SetFieldKind(isPassword: false, isTerminal: false);
        if (_shown && _autoShown && _settings.AutoHide)
        {
            _autoHideWaits = 0;
            _autoHideTimer.Stop();
            if (!PadInUse())
            {
                _autoHideTimer.Interval = TimeSpan.FromMilliseconds(AutoHideMs);
                _autoHideTimer.Start();
            }
        }
    }

    /// <summary>
    /// True while the mouse pad is used, and for a moment after. A keyboard that opened by itself does not close
    /// then: the click that took the focus from the text field was made with the pad, and closing would take the
    /// pad away from under the finger, whose next touch would land on the window behind it and throw the pointer
    /// there. The keyboard stays until the user closes it, a text field loses the focus another time, or a
    /// finger comes down on another window (<see cref="OnTouchedElsewhere"/>).
    /// </summary>
    private bool PadInUse() => _touchpadPanel?.UsedWithin(PadFocusMs) == true;

    /// <summary>Opens the panels asked for on the command line (--show emoji, settings, editor or heatmap).</summary>
    public void ApplyStartupPanels()
    {
        if (_options.Show.Contains("emoji"))
        {
            ShowPanel(ActivePanel.Emoji);
        }
        else if (_options.Show.Contains("clipboard"))
        {
            ShowPanel(ActivePanel.Clipboard);
        }
        else if (_options.Show.Contains("settings"))
        {
            ShowPanel(ActivePanel.Settings);
        }
        else if (_options.Show.FirstOrDefault(page => page.StartsWith("heatmap", StringComparison.OrdinalIgnoreCase)) is { } heatmap)
        {
            ShowPanel(ActivePanel.Heatmap);
            _heatmapView!.ShowMode(heatmap.ToLowerInvariant() switch
            {
                "heatmap-aim" => HeatmapMode.Aim,
                "heatmap-back" => HeatmapMode.TakenBack,
                _ => HeatmapMode.Touches,
            });
        }
        else if (_options.Show.Contains("editor"))
        {
            OpenEditor();
            _editor!.Text = _options.EditorText ?? "";
        }
    }

    private void InitializeInput()
    {
        _foreground = new ForegroundTracker();
        _foreground.Changed += _ => PollTarget();

        _repeatTimer.Tick += (_, _) => OnRepeatTick();
        _pollTimer.Tick += (_, _) => Poll();
        _autoHideTimer.Tick += (_, _) =>
        {
            _autoHideTimer.Stop();
            if (!_autoShown || _textFocused || EditorInUse || PadInUse())
            {
                return;
            }

            if (IsTouched() && _autoHideWaits++ < MaxAutoHideWaits)
            {
                // A finger is on the keyboard (typing on after Tab left the field), or just left it: hidden
                // under it, the keyboard would leave that tap to the window behind it (see AfterTouch).
                _autoHideTimer.Start();
                return;
            }

            HideKeyboard();
        };

        InitializeEditor();
        InitializeRecords();
        InitializeClipboard();
        PollLocks();
        _pollTimer.Start();
    }

    /// <summary>Lets go of every key, finger and mouse button the keyboard holds.</summary>
    private void ReleaseAllInput()
    {
        _repeatTimer.Stop();

        // The keyboard, not the user, lets go of Alt or Win here: that must not open a menu or Start.
        _sender.MaskMenuKeys();
        _keys.CancelPointers();
        _emojiPanel?.CancelPointers();
        _clipboardPanel?.CancelPointers();
        _settingsPanel?.CancelPointers();
        _engine.ReleaseAll();
        _touchpadPanel?.Cancel();
        _sender.ReleaseEverything();
    }

    /// <summary>True while Ctrl, Alt, Win or AltGr is held, latched or locked: keys then make shortcuts, not text.</summary>
    private bool ShortcutModifierActive() =>
        _engine.IsModifierActive(ModifierKind.Ctrl)
        || _engine.IsModifierActive(ModifierKind.Alt)
        || _engine.IsModifierActive(ModifierKind.Win)
        || _engine.IsModifierActive(ModifierKind.AltGr);

    private void SendKeyDown(KeyDefinition key)
    {
        // "word ." becomes "word." when the space came from a suggestion.
        if (key.Type == KeyType.Char && _tracker.AutoSpacePending && AttachesToWord(key))
        {
            _sender.Tap(ScanBackspace, extended: false);
            _tracker.OnBackspaceSent();
        }

        _sender.KeyDown(key);
    }

    private bool AttachesToWord(KeyDefinition key)
    {
        KeyContext context = CurrentContext();
        if (context.Ctrl || context.Alt || context.Win)
        {
            return false;
        }

        KeyTranslation typed = InputLanguage.Translate(key.ScanCode, context.Hkl, context.Shift, context.AltGr, context.CapsLock);
        return !typed.IsDead && typed.Text.Length == 1 && AttachingPunctuation.Contains(typed.Text[0], StringComparison.Ordinal);
    }

    private KeyContext CurrentContext()
    {
        // Read the lock keys now: the poll may not have seen a Caps Lock or Num Lock tapped a moment ago.
        PollLocks();
        return new(
            _engine.IsModifierActive(ModifierKind.Shift),
            _engine.IsModifierActive(ModifierKind.AltGr),
            _engine.IsModifierActive(ModifierKind.Ctrl),
            _engine.IsModifierActive(ModifierKind.Alt),
            _engine.IsModifierActive(ModifierKind.Win),
            _capsLock,
            _numLock,
            InputLanguage.GetForegroundLayout(out _, out _));
    }

    private void OnKeyTyped(KeyDefinition key) => _tracker.OnKey(key, CurrentContext());

    private void OnRepeatKeyChanged(KeyDefinition? key)
    {
        _repeatTimer.Stop();
        _repeating = false;
        if (key is not null)
        {
            _repeatStart = Stopwatch.GetTimestamp();
            _repeatsSent = 0;
            _repeatTimer.Interval = TimeSpan.FromMilliseconds(_settings.RepeatDelayMs);
            _repeatTimer.Start();
        }
    }

    /// <summary>
    /// Sends the repeats that are due. The timer counts in clock ticks of about 16 ms and starts each wait
    /// anew when it comes, so it mostly comes late (a 33 ms wait takes about 47 ms), and now and then up to
    /// a clock tick early: counted from the press instead, the key repeats as often as set, and a tick sends
    /// the one or two repeats due by then (one due within that early margin counts as due, else that tick
    /// would send nothing and the next two at once). After the keyboard was held up (a busy PC) the repeats
    /// it missed are let go, not sent in a burst.
    /// </summary>
    private void OnRepeatTick()
    {
        double interval = 1000.0 / _settings.RepeatPerSecond;
        if (!_repeating)
        {
            _repeating = true;
            _repeatTimer.Interval = TimeSpan.FromMilliseconds(interval);
        }

        double repeating = Stopwatch.GetElapsedTime(_repeatStart).TotalMilliseconds - _settings.RepeatDelayMs;
        double early = Math.Min(interval / 2, 16);
        int due = _repeatsSent == 0 ? 1 : 1 + (int)((Math.Max(0, repeating) + early) / interval);
        int send = Math.Min(due - _repeatsSent, MaxRepeatsAtOnce);
        _repeatsSent = Math.Max(_repeatsSent, due);
        for (int i = 0; i < send && _engine.RepeatKey is not null; i++)
        {
            _engine.RepeatTick();
        }

        if (_engine.RepeatKey is null)
        {
            _repeatTimer.Stop();
        }
    }

    private void OnSuggestionsChanged() => UpdateSuggestionBar();

    /// <summary>
    /// Shows the tracker's suggestions, except while Ctrl, Alt, Win or AltGr is down: a tap on a
    /// suggestion would then send its Backspaces and letters as shortcuts.
    /// </summary>
    private void UpdateSuggestionBar()
    {
        IReadOnlyList<Suggestion> shown = ShortcutModifierActive() ? [] : EditorActive ? _editor!.Suggestions : _tracker.Suggestions;
        if (ReferenceEquals(shown, _shownSuggestions) || (shown.Count == 0 && _shownSuggestions.Count == 0))
        {
            return;
        }

        _shownSuggestions = shown;
        _suggestions.Show(shown);
        RequestStateDump();
    }

    private void AcceptSuggestion(Suggestion suggestion)
    {
        PollLocks();

        // A latched Shift belongs to the next key the user types, not to the inserted word.
        _sender.MaskMenuKeys();
        _engine.ReleaseLatchedModifiers();
        if (ShortcutModifierActive())
        {
            // Ctrl, Alt or Win still held or locked: the edit would become shortcuts. Do nothing.
            _tracker.Reset();
            UpdateSuggestionBar();
            return;
        }

        if (EditorActive)
        {
            _editor!.Accept(suggestion);
            return;
        }

        bool forceUnicode = _capsLock || _engine.ActiveModifiers.Any();

        TextEdit edit = _tracker.Accept(suggestion);
        if (edit.Backspaces > 0)
        {
            _sender.Tap(ScanBackspace, extended: false, edit.Backspaces);
        }

        _sender.TypeText(edit.Insert, InputLanguage.GetForegroundLayout(out _, out _), forceUnicode);
        _acceptCursor = GetCursorPos(out POINT cursor) ? cursor : null;
        RequestStateDump();
    }

    /// <summary>
    /// A pointer that went elsewhere since the last suggestion was inserted may have clicked there and
    /// moved the caret: the space that suggestion added no longer goes away before punctuation.
    /// (Touches elsewhere are reported by the watcher at once; this catches the mouse. It also
    /// watches while an accent waits: a Backspace that cancels the accent makes the space pending again.)
    /// </summary>
    private void WatchAutoSpace()
    {
        if (_tracker.AutoSpaceArmed
            && GetCursorPos(out POINT p)
            && (_acceptCursor is not { } at || at.X != p.X || at.Y != p.Y)
            && !IsOverKeyboard(p))
        {
            _tracker.CancelAutoSpace();
        }
    }

    private bool IsOverKeyboard(POINT p)
    {
        Int32Rect own = WindowInterop.GetBounds(_hwnd);
        return p.X >= own.X && p.X < own.X + own.Width && p.Y >= own.Y && p.Y < own.Y + own.Height;
    }

    private void OnEmojiPicked(string emoji)
    {
        _sender.MaskMenuKeys();
        _engine.ReleaseLatchedModifiers();
        _sender.SendUnicode(emoji);
        _tracker.OnInserted(emoji);
    }

    /// <summary>
    /// A key beside the emoji picker went down. It is the layout's own key, pressed through the
    /// engine: it repeats when held, uses latched modifiers and is tracked like any other key.
    /// </summary>
    private void OnPanelKeyPressed(string keyId, int pointer)
    {
        KeyDefinition? key = _layout.Keys.FirstOrDefault(k => k.Id == keyId && k.When == KeyCondition.Always)
            ?? _layout.Keys.FirstOrDefault(k => k.Id == keyId);
        if (key is null)
        {
            // A layout without this key: a single tap is the best that can be done.
            TapPanelKey(keyId);
            return;
        }

        _engine.Press(PanelPointerOffset + pointer, key);
    }

    private void OnPanelKeyReleased(string keyId, int pointer) => _engine.Release(PanelPointerOffset + pointer);

    /// <summary>Fallback for <see cref="OnPanelKeyPressed"/>: types the key once, straight through SendInput.</summary>
    private void TapPanelKey(string key)
    {
        switch (key)
        {
            case "Backspace":
                _sender.Tap(ScanBackspace, extended: false);
                _tracker.OnBackspaceSent();
                break;

            case "Space":
                _sender.Tap(ScanSpace, extended: false);
                _tracker.OnSpaceSent(InputLanguage.GetForegroundLayout(out _, out _));
                break;

            case "Enter":
                _sender.Tap(ScanEnter, extended: false);
                _tracker.OnEnterSent();
                break;
        }
    }

    /// <summary>The layout whose dictionary is in use: the one the user picked, else the one of the keys.</summary>
    private KeyboardLayout DictionaryLayout =>
        _layouts.FirstOrDefault(l => string.Equals(l.Id, _settings.DictionaryLanguage, StringComparison.OrdinalIgnoreCase)) ?? _layout;

    /// <summary>A dictionary button: that language suggests words, whatever the keys are. The keys' own language follows the keys again.</summary>
    private void SelectDictionary(KeyboardLayout layout)
    {
        _settings.DictionaryLanguage = ReferenceEquals(layout, _layout) ? "" : layout.Id;
        ApplySettings();
    }

    /// <summary>Switches the keys to another layout and, when asked, the target window's Windows layout with it.</summary>
    private void SelectLayout(KeyboardLayout layout, bool switchWindows = true)
    {
        if (!ReferenceEquals(layout, _layout))
        {
            ReleaseAllInput();
            _layout = layout;
            _settings.Layout = layout.Id;
            _keys.SetLayout(layout, _engine);
            LoadDictionary();
            SettingsChanged?.Invoke();
        }

        UpdateToolbar();
        if (switchWindows)
        {
            // The user chose this layout: ask again even where an earlier request was ignored.
            _switchWindow = 0;
            RequestWindowsSwitch();
        }

        UpdateBadge();
        RequestStateDump();
    }

    private void RequestWindowsSwitch()
    {
        nint hkl = InputLanguage.GetForegroundLayout(out nint window, out _);
        if (window == 0 || window == _hwnd || (hkl != 0 && InputLanguage.DeviceOf(hkl) == _layout.DeviceId))
        {
            return;
        }

        nint wanted = InputLanguage.FindOrLoad(_layout.Klid);
        if (wanted != 0 && InputLanguage.RequestSwitch(window, wanted))
        {
            _switchWindow = window;
            _switchTime = Environment.TickCount64;
        }
    }

    private void ApplySections()
    {
        if (_keys.ShowFunctionRow == _settings.ShowFunctionRow && _keys.ShowNav == _settings.ShowNav && _keys.ShowNumpad == _settings.ShowNumpad)
        {
            return;
        }

        _repeatTimer.Stop();

        // Changing the sections lets go of every key (below): the keyboard, not the user, releases a latched Alt or Win.
        _sender.MaskMenuKeys();
        double unitX = _keys.ActualWidth > 0 ? _keys.ActualWidth / _keys.UnitsWide : 0;
        double unitY = _keys.ActualHeight > 0 ? _keys.ActualHeight / _keys.UnitsHigh : 0;
        double oldWide = _keys.UnitsWide;
        double oldHigh = _keys.UnitsHigh;

        // The view lets go of any key that is held before it rebuilds itself, and with it the engine lets
        // go of every key, also those held beside the emoji grid: they must not stay pressed on screen.
        _emojiPanel?.CancelPointers();
        _keys.ShowFunctionRow = _settings.ShowFunctionRow;
        _keys.ShowNav = _settings.ShowNav;
        _keys.ShowNumpad = _settings.ShowNumpad;

        if (unitX > 0 && unitY > 0)
        {
            ResizeFloating((_keys.UnitsWide - oldWide) * unitX, (_keys.UnitsHigh - oldHigh) * unitY);
        }
    }

    private void Poll()
    {
        PollLocks();
        if (_shown)
        {
            PollTarget();
            WatchAutoSpace();
            _touchpadPanel?.NotePointer();
        }
    }

    private void PollLocks()
    {
        bool caps = (GetKeyState(VK_CAPITAL) & 1) != 0;
        bool num = (GetKeyState(VK_NUMLOCK) & 1) != 0;
        bool scroll = (GetKeyState(VK_SCROLL) & 1) != 0;
        if (caps == _capsLock && num == _numLock && scroll == _scrollLock)
        {
            return;
        }

        _capsLock = caps;
        _numLock = num;
        _scrollLock = scroll;
        _keys.SetLocks(caps, num, scroll);
        RequestStateDump();
    }

    /// <summary>Looks at the window that receives the keys: which layout it uses, whether input can reach it.</summary>
    private void PollTarget()
    {
        if (!_shown)
        {
            return;
        }

        nint hkl = InputLanguage.GetForegroundLayout(out nint window, out uint processId);
        if (window == 0 || window == _hwnd)
        {
            return;
        }

        if (_editor is { IsVisible: true } editor && window == editor.Handle)
        {
            // The text editor simply uses the layout of the keys.
            _targetBlocked = false;
            _layoutMismatch = false;
            _targetWindow = window;
            _targetHkl = hkl;
            if (InputLanguage.DeviceOf(hkl) != _layout.DeviceId && !(_switchWindow == window && Environment.TickCount64 - _switchTime < SwitchWaitMs))
            {
                RequestWindowsSwitch();
            }

            UpdateBadge();
            return;
        }

        bool windowChanged = window != _targetWindow;
        bool layoutChanged = hkl != _targetHkl;
        long lastSeen = _targetSeen;
        _targetSeen = Stopwatch.GetTimestamp();
        _targetWindow = window;
        _targetHkl = hkl;

        string klid = InputLanguage.KlidOf(hkl);
        if (klid != _targetKlid)
        {
            _targetKlid = klid;
            RequestStateDump();
        }

        if (windowChanged)
        {
            // The caret is somewhere else now, since some moment after the old window was last seen in front.
            _tracker.OnCaretMoved(lastSeen);
            _targetBlocked = ProcessIntegrity.IsInputBlocked(processId);
        }

        SyncWindowsLayout(window, hkl, windowChanged, layoutChanged);
        UpdateBadge();
    }

    /// <summary>
    /// Keeps the keys and the Windows layout of the target window in step. When the user changes
    /// the Windows layout of the window they are in (Win+Space), the keys follow if that layout is
    /// available. When they switch to a window that uses another layout, that window is asked to
    /// use the keyboard's layout (setting "keep the window on the same layout"), or the keys
    /// follow the window (setting off). Anything that cannot be matched is shown as a warning.
    /// </summary>
    private void SyncWindowsLayout(nint window, nint hkl, bool windowChanged, bool layoutChanged)
    {
        _layoutMismatch = false;
        if (hkl == 0)
        {
            return;
        }

        ushort device = InputLanguage.DeviceOf(hkl);
        if (device == _layout.DeviceId)
        {
            return;
        }

        if (_switchWindow == window && Environment.TickCount64 - _switchTime < SwitchWaitMs)
        {
            // Our request is on its way.
            return;
        }

        KeyboardLayout? match = _layouts.FirstOrDefault(l => l.DeviceId == device);
        if (!windowChanged && layoutChanged && match is not null)
        {
            SelectLayout(match, switchWindows: false);
            return;
        }

        if (_settings.MatchWindowsLayout && _switchWindow != window)
        {
            RequestWindowsSwitch();
            if (_switchWindow == window)
            {
                return;
            }
        }
        else if (!_settings.MatchWindowsLayout && match is not null)
        {
            SelectLayout(match, switchWindows: false);
            return;
        }

        _layoutMismatch = true;
    }

    private void UpdateBadge()
    {
        string text = "";
        if (_shown && _targetBlocked)
        {
            text = "⚠ Runs as administrator: keys can't reach it";
        }
        else if (_shown && _layoutMismatch)
        {
            ushort device = InputLanguage.DeviceOf(_targetHkl);
            string name = _layouts.FirstOrDefault(l => l.DeviceId == device)?.ShortName ?? (_targetKlid.Length > 0 ? _targetKlid : "another");
            text = $"⚠ Window uses the {name} layout";
        }

        if (_badge.Text != text)
        {
            _badge.Text = text;
            _badge.ToolTip = text.Length == 0 ? null : text;
            _badge.Visibility = text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
            RequestStateDump();
        }
    }

    /// <summary>Loads the word list of the chosen language in the background (once per file) and hands it to the tracker.</summary>
    private void LoadDictionary()
    {
        KeyboardLayout language = DictionaryLayout;
        if (language.Id == _dictionaryId)
        {
            return;
        }

        _dictionaryId = language.Id;
        int version = ++_dictionaryVersion;
        UseDictionary(null);

        string? path = FindDictionary(language.Id);
        if (path is null)
        {
            return;
        }

        if (!_dictionaries.TryGetValue(path, out Task<LoadedDictionary?>? task))
        {
            CultureInfo culture = CultureOf(language.Id);
            bool restore = _settings.RememberWords && _options.KeepsRecords;
            task = Task.Run(() =>
            {
                LoadedDictionary? loaded = LoadedDictionary.TryLoad(path, culture);
                if (loaded is not null && restore)
                {
                    UserFiles.RestoreWords(Path.GetFileNameWithoutExtension(path), loaded.Engine);
                }

                return loaded;
            });
            _dictionaries[path] = task;
        }

        task.ContinueWith(
            done => Dispatcher.BeginInvoke(() =>
            {
                if (version == _dictionaryVersion && done.Result is { } dictionary)
                {
                    UseDictionary(dictionary);
                }
            }),
            TaskScheduler.Default);
    }

    private void UseDictionary(LoadedDictionary? dictionary)
    {
        _dictionary = dictionary;
        _tracker.SetDictionary(dictionary?.Words, dictionary?.Engine);
        _editor?.SetEngine(dictionary?.Engine);
        RequestStateDump();
    }

    /// <summary>Dictionaries/da-DK.txt, else Dictionaries/da.txt, else any Dictionaries/da-*.txt.</summary>
    private static string? FindDictionary(string layoutId)
    {
        string folder = Path.Combine(AppContext.BaseDirectory, "Dictionaries");
        if (!Directory.Exists(folder))
        {
            return null;
        }

        string language = layoutId.Split('-')[0];
        foreach (string name in new[] { layoutId + ".txt", language + ".txt" })
        {
            string path = Path.Combine(folder, name);
            if (File.Exists(path))
            {
                return path;
            }
        }

        return Directory.EnumerateFiles(folder, language + "-*.txt").Order(StringComparer.OrdinalIgnoreCase).FirstOrDefault();
    }

    private static CultureInfo CultureOf(string layoutId)
    {
        try
        {
            return CultureInfo.GetCultureInfo(layoutId);
        }
        catch (CultureNotFoundException)
        {
            return CultureInfo.InvariantCulture;
        }
    }

    /// <summary>Passes the engine's key events on to SendInput.</summary>
    private sealed class EngineSink(MainWindow owner) : IKeySink
    {
        public void KeyDown(KeyDefinition key) => owner.SendKeyDown(key);

        public void KeyUp(KeyDefinition key) => owner._sender.KeyUp(key);
    }

    /// <summary>A word list with the prediction engine that suggests from it (one per file, kept for the session).</summary>
    private sealed record LoadedDictionary(WordList Words, PredictionEngine Engine)
    {
        public static LoadedDictionary? TryLoad(string path, CultureInfo culture)
        {
            try
            {
                WordList words = WordList.Load(path);
                return new LoadedDictionary(words, new PredictionEngine(words, culture));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FormatException or ArgumentException)
            {
                return null;
            }
        }
    }
}
