using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using OnScreenKeyboard.App.Native;
using OnScreenKeyboard.App.Services;
using OnScreenKeyboard.App.Views;
using OnScreenKeyboard.Docking;
using static OnScreenKeyboard.App.Native.NativeMethods;

namespace OnScreenKeyboard.App;

/// <summary>Showing, hiding and placing the keyboard: floating, on top of the screen, or pushing the screen up.</summary>
internal sealed partial class MainWindow
{
    /// <summary>Width of the mouse pad relative to its height.</summary>
    private const double TouchpadAspect = 1.15;

    /// <summary>Height of a key row at the bottom of the screen, as a share of the monitor height (before the key-size setting).</summary>
    private const double RowShareOfMonitor = 0.052;

    private const double MinRowDip = 40;

    /// <summary>The keyboard at the bottom never takes more of the monitor's height than this.</summary>
    private const double MaxShareOfMonitor = 0.7;

    /// <summary>How much taller the bottom row is at the bottom of the screen (see <see cref="KeyboardView.BottomExtension"/>).</summary>
    private const double BottomRowExtension = 0.22;
    private const double MaxRowDip = 84;

    /// <summary>The floating keyboard is never narrower than this, nor than its toolbar (see <see cref="MinFloatingWidthDip"/>).</summary>
    private const double MinFloatingWidthBaseDip = 520;
    private const double MinFloatingHeightDip = 230;

    /// <summary>How much of a floating keyboard that is moved partly off the screen stays visible (DIP).</summary>
    private const double KeepVisibleDip = 120;

    /// <summary>Space between a text field and the top of the keyboard when the screen is pushed up.</summary>
    private const double FieldMarginDip = 16;

    /// <summary>How long an action that hides, moves or resizes the keyboard waits after a finger left it (see <see cref="AfterTouch"/>).</summary>
    private const int AfterTouchMs = 150;

    /// <summary>The longest <see cref="AfterTouch"/> holds an action back for fingers that keep touching the keyboard.</summary>
    private const int AfterTouchMaxMs = 1000;

    /// <summary>
    /// After the work area shrinks the shell rearranges windows by itself, a little later.
    /// Windows that are still in the way are moved after this delay.
    /// </summary>
    private static readonly TimeSpan PushDelay = TimeSpan.FromMilliseconds(250);

    private readonly DispatcherTimer _reapplyTimer = new() { Interval = TimeSpan.FromMilliseconds(150) };

    /// <summary>Tries to reserve the space again while "push the screen up" had to lie on top instead (Explorer did not answer).</summary>
    private readonly DispatcherTimer _redockTimer = new() { Interval = TimeSpan.FromSeconds(3) };

    /// <summary>Runs what <see cref="AfterTouch"/> held back.</summary>
    private readonly DispatcherTimer _afterTouchTimer = new() { Interval = TimeSpan.FromMilliseconds(AfterTouchMs) };
    private readonly List<PointerDrag> _drags = [];

    /// <summary>The fingers on the keyboard now, each with the number of its touch (see <see cref="_touchNumber"/>).</summary>
    private readonly Dictionary<TouchDevice, long> _touches = [];

    /// <summary>The fingers that touched the keyboard while <see cref="AfterTouch"/> held an action back.</summary>
    private readonly HashSet<TouchDevice> _lateTouches = [];

    /// <summary>The actions <see cref="AfterTouch"/> holds back, in the order they came.</summary>
    private Action? _afterTouch;

    /// <summary>When the first action <see cref="AfterTouch"/> holds back came (Environment.TickCount64).</summary>
    private long _afterTouchSince;

    /// <summary>When a finger was last lifted from the keyboard (Environment.TickCount64).</summary>
    private long _lastTouchUp;

    /// <summary>
    /// Counts the touches: every finger that touches the keyboard gets the next number, so they tell
    /// which finger came first even when two land within the same clock tick.
    /// </summary>
    private long _touchNumber;

    /// <summary>The number of the touch of the finger last lifted from the keyboard.</summary>
    private long _liftedTouch;

    /// <summary>How many mouse button messages were ignored as the copy Windows makes of a finger (see <see cref="MouseOrigin"/>).</summary>
    private long _fingerCopies;

    /// <summary>How many of <see cref="_fingerCopies"/> WPF alone would have taken for a real mouse click.</summary>
    private long _fingerCopiesWpfMissed;
    private AppBarDock? _dock;
    private Placement _placement;
    private bool _shown;
    private bool _autoShown;

    // Which setting the current placement came from (the one for a keyboard that opened by itself,
    // or the one for the tray and the hotkey), and the values of both settings when last applied:
    // a settings change only moves the keyboard when the setting that governs it changed.
    private bool _placementFromAuto;
    private Placement _seenAutoPlacement;
    private Placement _seenManualPlacement;

    /// <summary>The placement from the command line (--placement): it wins until the user picks one.</summary>
    private Placement? _placementOverride;

    /// <summary>
    /// A placement row was tapped on the settings page (true: the row for a keyboard that opens by
    /// itself), also on the value already selected; the change that follows at once takes it.
    /// </summary>
    private bool? _placementPicked;

    private Int32Rect? _floatingBounds;
    private PixelRect _lastDockBounds;
    private PushedWindow? _pushed;

    // See-through floating keyboard: WPF removes WS_EX_LAYERED whenever it updates the window,
    // so while this is set the window procedure keeps the style on (see WndProc).
    private bool _wantLayered;

    /// <summary>True while the keyboard has stepped back behind a full-screen application.</summary>
    private bool _steppedBack;

    /// <summary>True while the session is locked (see <see cref="OnSessionLocked"/>).</summary>
    private bool _sessionLocked;

    /// <summary>
    /// Whether the keyboard was on screen when the session was locked: null when it was not, else whether it had
    /// opened by itself (the <c>automatic</c> of <see cref="ShowKeyboard"/>).
    /// </summary>
    private bool? _shownBeforeLock;

    // Set by display and scale changes, carried out by the next re-placement.
    private bool _takeWindowBoundsOnReapply;
    private bool _rememberBoundsOnReapply;

    /// <summary>True while the keyboard itself puts the floating window somewhere (see <see cref="PlaceFloating"/>).</summary>
    private bool _placingFloating;

    private static readonly uint TaskbarCreatedMessage = RegisterWindowMessageW("TaskbarCreated");

    /// <summary>True while the keyboard is on screen (and not behind a full-screen application).</summary>
    public bool IsKeyboardVisible => _shown && !_steppedBack;

    /// <summary>True while the floating keyboard is being moved or resized.</summary>
    private bool IsDragging => _drags.Exists(d => d.IsActive);

    /// <summary>
    /// Shows the keyboard. <paramref name="automatic"/> is true when it opens by itself because a
    /// text field was touched; <paramref name="field"/> is that field's rectangle in screen pixels
    /// and <paramref name="fieldWindow"/> the window that contains it (0 when unknown).
    /// </summary>
    public void ShowKeyboard(bool automatic, Int32Rect? field = null, nint fieldWindow = 0)
    {
        if (_sessionLocked)
        {
            // Never on the lock screen (see OnSessionLocked), not even for a text field touched there.
            return;
        }

        _autoHideTimer.Stop();
        if (_shown)
        {
            ShowAgain(automatic, field, fieldWindow);
            return;
        }

        _autoShown = automatic;
        _placementFromAuto = automatic;
        _seenAutoPlacement = _settings.AutoPlacement;
        _seenManualPlacement = _settings.ManualPlacement;
        _placement = _placementOverride
            ?? (_options.TestMode ? Placement.Floating : automatic ? _settings.AutoPlacement : _settings.ManualPlacement);

        _shown = true;
        _padTrace.Add(PadEvent.Keyboard, 1, automatic ? 1 : 0);
        try
        {
            ShowPanel(ActivePanel.Keys);
            ApplyPlacement(push: true, field, fieldWindow, opening: true);
        }
        catch
        {
            // Nothing is on screen: give back any reserved space, so the next attempt starts clean.
            _shown = false;
            _autoShown = false;
            UndockAndRestore();
            throw;
        }

        if (!_shown)
        {
            // Hidden again while it was being placed (a request handled while Explorer was asked for
            // the space): it stays hidden, and gives back what the placement reserved after that.
            UndockAndRestore();
            return;
        }

        if (_placement == Placement.Floating && _floatingBounds is { } floating)
        {
            // Placed while hidden: Windows may tell the window about its new monitor's scale only now.
            WhilePlacingFloating(floating, Show);
        }
        else
        {
            Show();
        }

        BringToFront();
        UpdateToolbar();
        UpdateBadge();

        if (!automatic)
        {
            // Opened from the tray icon, the taskbar has the focus now: give it back to the application.
            _foreground?.RestoreApplicationWindow();
        }

        RequestStateDump();
    }

    /// <summary>Hides the keyboard. Every key it holds is released first.</summary>
    public void HideKeyboard()
    {
        _autoHideTimer.Stop();
        if (!_shown)
        {
            return;
        }

        CloseEditor(giveFocusBack: EditorActive);
        ReleaseAllInput();
        CancelDrags();

        // A finger still on the keyboard now may never be heard of again once the window is gone.
        _touches.Clear();
        _lateTouches.Clear();

        // What was typed so far is no longer known: the user may move the caret meanwhile.
        _tracker.StartAfresh();
        _padTrace.Add(PadEvent.Keyboard, 0, _autoShown ? 1 : 0);
        _shown = false;
        _autoShown = false;
        _steppedBack = false;
        Hide();
        UndockAndRestore();

        // The taskbar it lay over is in sight again.
        _coverRaiseTimer.Stop();
        _coveredTaskbar = default;
        ShowPanel(ActivePanel.Keys);
        RequestStateDump();
    }

    /// <summary>The tray icon and the hotkey: hides a keyboard that is in sight, else shows it (also one behind a full-screen application).</summary>
    public void ToggleKeyboard()
    {
        if (IsKeyboardVisible)
        {
            HideKeyboard();
        }
        else
        {
            ShowKeyboard(automatic: false);
        }
    }

    /// <summary>Opens the keyboard on its settings page.</summary>
    public void OpenSettings()
    {
        ShowKeyboard(automatic: false);
        ShowPanel(ActivePanel.Settings);
    }

    /// <summary>
    /// The session was locked: the keyboard hides, and stays hidden until it is unlocked. The window of the signed
    /// copy, which has UI access, could float above the lock screen, and its word suggestions would show anyone at
    /// the PC words the user typed and the keyboard learned. (Windows brings its own keyboard to the lock screen.)
    /// </summary>
    public void OnSessionLocked()
    {
        if (_sessionLocked)
        {
            return;
        }

        _shownBeforeLock = _shown ? _autoShown : null;
        HideKeyboard();
        _sessionLocked = true;
    }

    /// <summary>The session was unlocked: a keyboard that was on screen when it was locked comes back, placed as it was.</summary>
    public void OnSessionUnlocked()
    {
        if (!_sessionLocked)
        {
            return;
        }

        _sessionLocked = false;
        bool? shownBefore = _shownBeforeLock;
        _shownBeforeLock = null;
        if (shownBefore is bool automatic)
        {
            // The same kind of opening picks the same placement setting.
            ShowKeyboard(automatic);
        }
    }

    /// <summary>
    /// Last-resort cleanup that is safe on any thread (crash and process-exit handlers): lets go of
    /// every key and mouse button, gives the reserved screen space back and moves a window that
    /// was pushed up back down.
    /// </summary>
    public void EmergencyCleanup()
    {
        _sender.ReleaseEverything();

        // The pushed window first: moving it back never waits, giving the space back may (up to a second).
        if (Interlocked.Exchange(ref _pushed, null) is { } pushed)
        {
            RestoreWindow(pushed);
        }

        _dock?.Dispose();
    }

    /// <summary>A show request while the keyboard is already shown.</summary>
    private void ShowAgain(bool automatic, Int32Rect? field, nint fieldWindow)
    {
        if (!automatic)
        {
            if (_autoShown)
            {
                // Opened by hand while it was open for a text field: from now on only the user closes
                // it, and it counts as opened by hand when a placement setting changes.
                _autoShown = false;
                _placementFromAuto = false;
            }

            _foreground?.RestoreApplicationWindow();
        }
        else if (field is { IsEmpty: false } f && _placement != Placement.Floating && !IsOnKeyboardMonitor(f))
        {
            // The touched field is on another monitor: the keyboard moves there.
            UndockAndRestore();
            ApplyPlacement(push: true, field, fieldWindow, opening: true);
        }
        else if (_placement == Placement.Push)
        {
            // Another field was touched: it may be lower down than the last one.
            SchedulePush(field, fieldWindow);
        }

        // It may have stepped back behind a full-screen window: a touched field or a request
        // to show it brings it up again.
        if (!IsVisible)
        {
            Show();
        }

        BringToFront();
        RequestStateDump();
    }

    private bool IsOnKeyboardMonitor(Int32Rect area)
    {
        var rect = new RECT { Left = area.X, Top = area.Y, Right = area.X + area.Width, Bottom = area.Y + area.Height };
        return MonitorFromRect(ref rect, MONITOR_DEFAULTTONEAREST) == MonitorFromWindow(_hwnd, MONITOR_DEFAULTTONEAREST);
    }

    /// <summary>
    /// Runs an action that may hide, move or resize the keyboard. A button acts when the finger is
    /// lifted, but Windows makes the mouse click it turns that tap into only after the keyboard has
    /// handled the lift, at the point where the finger was: had the window left that point by then,
    /// the click would land in the window behind the keyboard and bring that window to the front
    /// (seen on Windows 11 when F1-12 was switched off and the floating keyboard got lower). So for a
    /// moment after a finger left the keyboard the action waits, and also while a finger that touched
    /// the keyboard after the lifted one did is still on it (the second tap of a double tap, or a
    /// finger that came down before the first was lifted: the window must not move from under it),
    /// for a second at most; otherwise it runs at once. Fingers that were on the keyboard before the
    /// lifted one (one holding Shift) do not hold it back. Actions keep their order.
    /// </summary>
    private void AfterTouch(Action action)
    {
        if (_afterTouch is null)
        {
            if (!LiftedJustNow())
            {
                action();
                return;
            }

            _afterTouchSince = Environment.TickCount64;
            _lateTouches.Clear();
            ForgetGoneTouches();
            foreach ((TouchDevice touch, long number) in _touches)
            {
                if (number > _liftedTouch)
                {
                    _lateTouches.Add(touch);
                }
            }
        }

        _afterTouch += action;
        _afterTouchTimer.Stop();
        _afterTouchTimer.Start();
    }

    private void RunAfterTouch()
    {
        _afterTouchTimer.Stop();
        ForgetGoneTouches();
        if ((_lateTouches.Count > 0 || LiftedJustNow()) && Environment.TickCount64 - _afterTouchSince < AfterTouchMaxMs)
        {
            _afterTouchTimer.Start();
            return;
        }

        _lateTouches.Clear();
        Action? pending = _afterTouch;
        _afterTouch = null;
        pending?.Invoke();
    }

    /// <summary>True when a finger left the keyboard a moment ago (less than <see cref="AfterTouchMs"/>).</summary>
    private bool LiftedJustNow() => Environment.TickCount64 - _lastTouchUp < AfterTouchMs;

    /// <summary>True while a finger is on the keyboard (the mouse pad included), or left it a moment ago.</summary>
    private bool IsTouched()
    {
        ForgetGoneTouches();
        return _touches.Count > 0 || LiftedJustNow() || _touchpadPanel?.IsInUse == true;
    }

    /// <summary>
    /// Forgets the fingers the keyboard will not hear of again: a lifted one, and one that left the
    /// window with no button holding on to it, whose lift then never reaches the window. (A finger
    /// stays active after an ordinary lift, so that alone does not tell; one that a button holds on
    /// to is over that button.)
    /// </summary>
    private void ForgetGoneTouches()
    {
        static bool IsGone(TouchDevice touch) => !touch.IsActive || touch.DirectlyOver is null;

        foreach (TouchDevice touch in _touches.Keys.Where(IsGone).ToList())
        {
            _touches.Remove(touch);
        }

        _lateTouches.RemoveWhere(IsGone);
    }

    /// <summary>
    /// Notes for the mouse pad's report that a finger is on the keyboard beside the pad while the pad is used (or
    /// was a moment ago): Windows makes mouse input of such a finger, which moves the pointer too. Only that there
    /// was one, never on which key.
    /// </summary>
    private void NotePadNeighbour(bool down, int device)
    {
        // A test run notes every finger: a tap that did nothing must be told from one that never arrived.
        if (_options.TestMode || _touchpadPanel?.UsedWithin(PadNeighbourMs) == true)
        {
            _padTrace.Add(PadEvent.KeyTouch, down ? 1 : 0, _touches.Count, device);
        }
    }

    /// <summary>
    /// The finger among <see cref="_touches"/> that this one is, or null when it is not among them. Fingers are told
    /// apart by their number: WPF may have made a new object for a finger since it came down (it does so for all
    /// fingers when a touch device it has not seen yet sends its first input), and the old object never lifts.
    /// </summary>
    private TouchDevice? KnownTouch(TouchDevice finger)
    {
        if (_touches.ContainsKey(finger))
        {
            return finger;
        }

        foreach (TouchDevice known in _touches.Keys)
        {
            if (known.Id == finger.Id)
            {
                return known;
            }
        }

        return null;
    }

    /// <summary>
    /// Notes for the mouse pad's report what a mouse button message on the keyboard was made from (see
    /// <see cref="MouseOrigin"/>). A test run notes every one; in daily use only those where WPF's own answer would
    /// have been the wrong one, which is what the check is there for, and a release that went the way of its press.
    /// Only the kind of device and its number, never where the click was or on which key.
    /// </summary>
    private void OnMouseButtonNoted(MouseButtonNote note)
    {
        if (note.Copy)
        {
            _fingerCopies++;
            if (!note.WpfSaysFinger)
            {
                _fingerCopiesWpfMissed++;
            }
        }

        if (!_options.TestMode && note.Copy == note.WpfSaysFinger && !note.AsItsPress)
        {
            return;
        }

        int sinceTouch = note.AfterTouchMs is { } ms ? Math.Clamp(ms, short.MinValue + 1, short.MaxValue) : PadTrace.NoTouchYet;
        _padTrace.Add(
            PadEvent.MouseMessage,
            (note.Down ? PadTrace.MouseDown : 0)
                | (note.Copy ? PadTrace.MouseIgnored : 0)
                | (note.WpfSaysFinger ? PadTrace.MouseWpfFinger : 0)
                | (note.FingerSeen ? PadTrace.MouseFingerSeen : 0)
                | (note.Asked ? PadTrace.MouseAsked : 0)
                | (note.AsItsPress ? PadTrace.MouseAsItsPress : 0),
            (int)((note.DeviceType & 0xFF) | ((note.OriginId & 0xFF) << 8)) | (sinceTouch << 16),
            unchecked((int)note.ExtraInformation),
            note.WpfDevice);
        RequestStateDump();
    }

    private void InitializePlacement()
    {
        _afterTouchTimer.Tick += (_, _) => RunAfterTouch();
        AddHandler(
            PreviewTouchDownEvent,
            new EventHandler<TouchEventArgs>((_, e) =>
            {
                if (KnownTouch(e.TouchDevice) is { } replaced && !ReferenceEquals(replaced, e.TouchDevice))
                {
                    // A finger comes down once: the object WPF had for it before is of no use any more.
                    _touches.Remove(replaced);
                    _lateTouches.Remove(replaced);
                }

                _touches[e.TouchDevice] = ++_touchNumber;
                NotePadNeighbour(down: true, e.TouchDevice.Id);
                RequestStateDump();
                if (_afterTouch is not null)
                {
                    _lateTouches.Add(e.TouchDevice);
                }
            }),
            handledEventsToo: true);
        AddHandler(
            PreviewTouchUpEvent,
            new EventHandler<TouchEventArgs>((_, e) =>
            {
                _lastTouchUp = Environment.TickCount64;
                if (KnownTouch(e.TouchDevice) is { } known && _touches.Remove(known, out long number))
                {
                    _liftedTouch = number;
                    NotePadNeighbour(down: false, e.TouchDevice.Id);
                    _lateTouches.Remove(known);
                }

                _lateTouches.Remove(e.TouchDevice);
            }),
            handledEventsToo: true);

        // The signed copy runs at a higher integrity level than Explorer and the user's other programs, and Windows
        // drops messages from those (UIPI) unless the window lets them through. These three only make the keyboard
        // look at the screen again, so letting any program send them is harmless: the work area changed (the
        // taskbar moved, another bar appeared), the monitors changed, Explorer started anew. The dock lets the same
        // through for the same window, and Explorer's messages to an appbar besides (see AppBarDock).
        ChangeWindowMessageFilterEx(_hwnd, WM_SETTINGCHANGE, MSGFLT_ALLOW, 0);
        ChangeWindowMessageFilterEx(_hwnd, WM_DISPLAYCHANGE, MSGFLT_ALLOW, 0);
        if (TaskbarCreatedMessage != 0)
        {
            ChangeWindowMessageFilterEx(_hwnd, TaskbarCreatedMessage, MSGFLT_ALLOW, 0);
        }

        InitializeTaskbarCover();

        // The dock reserves only the part of the keyboard above a taskbar the keyboard covers (see ReachBelowStrip).
        _dock = new AppBarDock(_hwnd) { ReachBeyondStrip = ReachBelowStrip };
        _dock.BoundsChanged += OnDockBoundsChanged;
        _dock.FullScreenAppChanged += fullScreen =>
        {
            // A full-screen game or video covers the keyboard's strip: step back while it runs.
            if (!_shown || _placement != Placement.Push)
            {
                return;
            }

            if (fullScreen)
            {
                if (!_steppedBack)
                {
                    // To the bottom of the z-order (which also ends "topmost"), behind the full-screen window.
                    SetWindowPos(_hwnd, HWND_BOTTOM, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | SWP_NOOWNERZORDER);
                    _steppedBack = true;
                }
            }
            else if (_steppedBack)
            {
                BringToFront();
            }
        };
        _reapplyTimer.Tick += (_, _) =>
        {
            _reapplyTimer.Stop();
            if (!_shown)
            {
                return;
            }

            if (_placement == Placement.Floating && IsDragging)
            {
                // The drag moves the window; its end stores the new place.
                return;
            }

            if (_takeWindowBoundsOnReapply && _placement == Placement.Floating)
            {
                // The monitors changed: Windows may have moved the keyboard (off a monitor that is gone,
                // for example). Carry on from where it is now, fully on that monitor.
                _floatingBounds = ClampToWork(WindowInterop.GetBounds(_hwnd), WindowInterop.GetScreen(_hwnd));
            }

            _takeWindowBoundsOnReapply = false;
            ApplyPlacement();
            if (_rememberBoundsOnReapply && _placement == Placement.Floating)
            {
                // The scale changed: the size in pixels that keeps the keys as they look is the one to remember.
                RememberFloatingBounds();
            }

            _rememberBoundsOnReapply = false;
        };
        _redockTimer.Tick += (_, _) =>
        {
            if (!_shown || _placement != Placement.Push || _dock is not { IsDocked: false } dock)
            {
                _redockTimer.Stop();
                return;
            }

            // Without the appbar no word comes when a full-screen application ends: look for that here.
            if (_steppedBack && !FullScreenWindowInFront())
            {
                BringToFront();
            }

            // Only when Explorer looks able to answer: trying while it is hung would keep the keyboard waiting.
            if (dock.ShellLooksReady)
            {
                ApplyPlacement();
            }
        };

        if (_options.Bounds is { } bounds)
        {
            _floatingBounds = bounds;
        }
        else if (_settings.FloatingBounds is [int x, int y, int w, int h] && w > 0 && h > 0)
        {
            _floatingBounds = new Int32Rect(x, y, w, h);
        }

        _placementOverride = _options.Placement;
        _placement = _placementOverride ?? (_options.TestMode ? Placement.Floating : _settings.ManualPlacement);
        _seenAutoPlacement = _settings.AutoPlacement;
        _seenManualPlacement = _settings.ManualPlacement;
    }

    private nint WndProc(nint hwnd, int message, nint wParam, nint lParam, ref bool handled)
    {
        if (WindowInterop.TryHandleActivation(message, out nint result))
        {
            handled = true;
            return result;
        }

        if (_touchpadPanel is not null && _touchpadPanel.HandlePointerMessage(message, wParam, lParam))
        {
            if (message == WM_POINTERUP)
            {
                _lastTouchUp = Environment.TickCount64;
            }

            handled = true;
            return 0;
        }

        if (_dock is not null && _dock.HandleMessage(message, wParam, lParam))
        {
            handled = true;
            return 0;
        }

        switch (message)
        {
            case WM_CLIPBOARDUPDATE:
                OnClipboardUpdate();
                break;

            case WM_STYLECHANGING when _wantLayered && unchecked((int)(long)wParam) == GWL_EXSTYLE:
                // WPF takes WS_EX_LAYERED away again on every show, move and resize (it only keeps it
                // for its own per-pixel transparency). Keep it while the keyboard is see-through;
                // handling the message here keeps WPF's own handler from removing it.
                int styleNew = Marshal.ReadInt32(lParam, 4);
                Marshal.WriteInt32(lParam, 4, styleNew | (int)WS_EX_LAYERED);
                handled = true;
                break;

            case WM_DPICHANGED:
                if (_shown && _placement == Placement.Floating && lParam != 0 && !_placingFloating)
                {
                    // Dragged onto a monitor with another scale, or the scale changed: keep the size Windows
                    // suggests for the new scale, at the place the window is going. (Put there by the
                    // keyboard itself, the bounds were meant for that monitor already: the re-placement
                    // below puts it back to them.)
                    RECT suggested = Marshal.PtrToStructure<RECT>(lParam);
                    _floatingBounds = new Int32Rect(suggested.Left, suggested.Top, suggested.Width, suggested.Height);
                    _rememberBoundsOnReapply = true;
                }

                // WPF resizes the window to the size Windows suggests; put it where it belongs afterwards.
                _reapplyTimer.Stop();
                _reapplyTimer.Start();
                break;

            case WM_DISPLAYCHANGE:
                _takeWindowBoundsOnReapply = true;
                _reapplyTimer.Stop();
                _reapplyTimer.Start();
                break;

            case WM_SETTINGCHANGE when wParam == SPI_SETWORKAREA && (_placement == Placement.Overlay || (_placement == Placement.Push && _dock is not { IsDocked: true })):
                // The taskbar moved or another bar appeared: follow the new bottom of the work area.
                // A keyboard that could not reserve its space (Explorer was not there) tries again.
                _reapplyTimer.Stop();
                _reapplyTimer.Start();
                break;

            case var _ when message == (int)TaskbarCreatedMessage && TaskbarCreatedMessage != 0
                && ((_placement == Placement.Push && _dock is not { IsDocked: true }) || (_settings.CoverTaskbar && _placement != Placement.Floating)):
                // Explorer (re)started: a keyboard that could not reserve its space can now. One that may cover the
                // taskbar looks at the new taskbar, and comes in front of it again (see KeepInFrontOfTaskbar).
                _reapplyTimer.Stop();
                _reapplyTimer.Start();
                break;
        }

        return 0;
    }

    /// <summary>Puts the window where the current placement wants it.</summary>
    /// <param name="push">True when windows in the way may be moved up.</param>
    /// <param name="field">The touched text field, when known.</param>
    /// <param name="fieldWindow">The window of the touched field, when known.</param>
    /// <param name="opening">
    /// True when the keyboard opens (or moves to the monitor of a touched field): it then goes to the
    /// monitor of the field or of the application. Otherwise it stays on the monitor it is on.
    /// </param>
    private void ApplyPlacement(bool push = false, Int32Rect? field = null, nint fieldWindow = 0, bool opening = false)
    {
        if (_hwnd == 0)
        {
            return;
        }

        ArrangeForPlacement();
        if (_placement != Placement.Floating)
        {
            // A drag of the floating keyboard must not carry on with the docked or bottom keyboard.
            CancelDrags();
        }

        Int32Rect before = WindowInterop.GetBounds(_hwnd);
        bool wasDocked = _dock is { IsDocked: true };
        ScreenInfo screen = opening ? TargetScreen(field) : WindowInterop.GetScreen(_hwnd);

        // The strip reserved until now, or before an earlier failure or a hide while the shell did not
        // answer. Until the shell takes the queued removal it keeps the strip reserved: the work area
        // ends above it, and a keyboard that cannot dock lies on top of the strip, not above it.
        PixelRect previousStrip = wasDocked || StillReserved(_lastDockBounds, screen) ? _lastDockBounds : default;
        switch (_placement)
        {
            case Placement.Push when TryDock(screen, previousStrip, out Int32Rect docked):
                _redockTimer.Stop();
                WindowInterop.SetBounds(_hwnd, docked.X, docked.Y, docked.Width, docked.Height);
                SetSeeThrough(1);
                if (push)
                {
                    SchedulePush(field, fieldWindow);
                }
                else if (!opening && (!wasDocked || docked.Y < before.Y))
                {
                    // Docked after all (Explorer answers again), or the keyboard grew (a row or the mouse
                    // pad was added): the window it pushed up may be covered again, or the field that was
                    // still above the keyboard may now be under it.
                    PushLastAgain();
                }

                break;

            case Placement.Floating:
                UndockAndRestore();
                _coveredTaskbar = default;
                Int32Rect floating = opening || _floatingBounds is null
                    ? ClampToWork(_floatingBounds is { } saved ? SizedFor(saved, screen) : DefaultFloatingBounds(screen), screen)
                    : KeepVisible(_floatingBounds.Value, resize: true);
                _floatingBounds = floating;
                PlaceFloating(floating);
                SetSeeThrough(_settings.FloatingOpacity);
                break;

            default:
                // Overlay, and Push when the shell refused the docking or did not answer, or when the keyboard
                // is not taller than the taskbar it covers (there is nothing to reserve then).
                if (_placement == Placement.Push)
                {
                    // Still pushing: a window pushed up stays up, and a touched field still moves its
                    // window above the keyboard, which lies on top of the screen until the docking works.
                    _dock?.Undock();
                }
                else
                {
                    UndockAndRestore();
                }

                // Right above the taskbar, or over it (see TaskbarCover).
                BottomLayout layout = PlanBottom(screen, BottomHeight(screen), previousStrip);
                PixelRect lying = layout.Window;
                WindowInterop.SetBounds(_hwnd, lying.X, lying.Y, lying.Width, lying.Height);
                _coveredTaskbar = layout.Taskbar;
                int top = lying.Y;
                SetSeeThrough(1);
                if (_placement == Placement.Push)
                {
                    if (push)
                    {
                        SchedulePush(field, fieldWindow);
                    }
                    else if (!opening && top < before.Y)
                    {
                        // The keyboard grew: the field above it may be under it now.
                        PushLastAgain();
                    }

                    if (layout.ReserveHeight <= 0)
                    {
                        // Nothing to reserve, so nothing to try again. A change of the work area (the taskbar got
                        // smaller, say) places the keyboard again (see WndProc).
                        _redockTimer.Stop();
                    }
                    else if (!_redockTimer.IsEnabled)
                    {
                        // Try to reserve the space again now and then.
                        _redockTimer.Start();
                    }
                }

                break;
        }

        if (_editor is { IsVisible: true })
        {
            PlaceEditor();
        }

        // A taskbar that came in front meanwhile (one Explorer made anew) goes behind the keyboard again.
        KeepInFrontOfTaskbar();

        // Stepped back behind a full-screen application: without the appbar, or with a new registration
        // that missed the application's end, no word may come when it ends. Come back unless it still runs.
        if (_steppedBack && (_dock is not { IsDocked: true } || !wasDocked) && !FullScreenWindowInFront())
        {
            BringToFront();
        }

        UpdateToolbar();
        RequestStateDump();
    }

    /// <summary>
    /// At the bottom of the screen the keys reach the window's sides and bottom edge (no border, no margin), and
    /// they may be narrower than the window; a floating keyboard has a frame around them.
    /// </summary>
    private void ArrangeForPlacement()
    {
        bool floating = _placement == Placement.Floating;
        _chrome.BorderThickness = floating ? new Thickness(1) : new Thickness(0, 1, 0, 0);
        _keysHost.Margin = floating ? new Thickness(4, 0, 4, 4) : default;
        _keys.BottomExtension = floating ? 0 : BottomRowExtension;
        UpdateKeyWidth();
    }

    /// <summary>Gives the keys the width the user chose, on the side the user chose.</summary>
    private void UpdateKeyWidth()
    {
        double available = _keysHost.ActualWidth;
        bool narrow = _placement != Placement.Floating && _settings.KeyWidth < 0.999 && available > 0;
        _keys.Width = narrow ? Math.Round(available * _settings.KeyWidth) : double.NaN;
        _keys.HorizontalAlignment = !narrow ? HorizontalAlignment.Stretch : _settings.KeySide switch
        {
            KeySide.Left => HorizontalAlignment.Left,
            KeySide.Right => HorizontalAlignment.Right,
            _ => HorizontalAlignment.Center,
        };
    }

    /// <summary>
    /// The bottom of a strip the keyboard reserved, when that strip is on <paramref name="screen"/>'s monitor
    /// (the shell may still keep it reserved: the work area then ends above it); else null.
    /// </summary>
    private static int? StripBottomOn(PixelRect strip, ScreenInfo screen) =>
        TaskbarCover.KeptStripBottom(ToPixelRect(screen.Monitor), ToPixelRect(screen.Work), strip);

    /// <summary>
    /// True when <paramref name="strip"/>, a strip the keyboard reserved earlier, still looks reserved on
    /// <paramref name="screen"/>'s monitor: the work area ends right at its top (the shell has not taken
    /// the removal yet).
    /// </summary>
    private static bool StillReserved(PixelRect strip, ScreenInfo screen) =>
        StripBottomOn(strip, screen) is not null && screen.WorkBottom == strip.Y;

    /// <summary>Moves the window pushed up last (else the one of the field touched last) up again, as far as the keyboard now needs.</summary>
    private void PushLastAgain()
    {
        if (_pushTimer is { IsEnabled: true })
        {
            // A push for the field touched last is on its way: it measures against the keyboard's new place.
            _pushTimer.Stop();
            _pushTimer.Start();
        }
        else if (_pushed is { } pushed)
        {
            SchedulePush(pushed.Field, pushed.Handle);
        }
        else
        {
            SchedulePush(_pushField, _pushWindow);
        }
    }

    /// <summary>Puts the floating keyboard at <paramref name="bounds"/> (see <see cref="WhilePlacingFloating"/>).</summary>
    private void PlaceFloating(Int32Rect bounds) =>
        WhilePlacingFloating(bounds, () => WindowInterop.SetBounds(_hwnd, bounds.X, bounds.Y, bounds.Width, bounds.Height));

    /// <summary>
    /// Runs <paramref name="placeOrShow"/>, which puts the floating keyboard at <paramref name="bounds"/> or
    /// shows it there. On a monitor with another scale, Windows suggests a size for that scale
    /// (<c>WM_DPICHANGED</c>; for a hidden window perhaps only when it is shown) and WPF takes it. These
    /// bounds are meant for that monitor already: the window procedure does not take the suggestion as
    /// the new bounds, and the window is put back to them.
    /// </summary>
    private void WhilePlacingFloating(Int32Rect bounds, Action placeOrShow)
    {
        _placingFloating = true;
        try
        {
            placeOrShow();
            if (!WindowInterop.GetBounds(_hwnd).Equals(bounds))
            {
                WindowInterop.SetBounds(_hwnd, bounds.X, bounds.Y, bounds.Width, bounds.Height);
            }
        }
        finally
        {
            _placingFloating = false;
        }
    }

    /// <summary>True when the window in front is an application's and covers the keyboard's whole monitor (a game or a video).</summary>
    private bool FullScreenWindowInFront()
    {
        nint front = GetForegroundWindow();
        if (front == 0 || front == _hwnd || !IsWindowVisible(front) || IsZoomed(front)
            || !ForegroundTracker.IsApplicationWindow(front) || ForegroundTracker.IsDesktop(front))
        {
            return false;
        }

        Int32Rect window = WindowInterop.GetBounds(front);
        Int32Rect monitor = WindowInterop.GetScreen(_hwnd).Monitor;
        return !window.IsEmpty
            && window.X <= monitor.X && window.Y <= monitor.Y
            && window.X + window.Width >= monitor.X + monitor.Width
            && window.Y + window.Height >= monitor.Y + monitor.Height;
    }

    /// <summary>The monitor to open the keyboard on: the touched field's, else the application's, else its own.</summary>
    private ScreenInfo TargetScreen(Int32Rect? field)
    {
        if (field is { IsEmpty: false } f)
        {
            return WindowInterop.GetScreen(_hwnd, f);
        }

        if (_placement == Placement.Floating && _floatingBounds is { } floating)
        {
            return WindowInterop.GetScreen(_hwnd, floating);
        }

        nint application = _foreground?.LastApplicationWindow ?? 0;
        return application != 0 && IsWindow(application) ? WindowInterop.GetScreen(application) : WindowInterop.GetScreen(_hwnd);
    }

    /// <summary>
    /// Reserves the keyboard's strip at the bottom of the screen. When the keyboard covers the taskbar, only the
    /// part above the taskbar is reserved, and the window reaches from the strip's top down over the taskbar.
    /// </summary>
    /// <param name="screen">The monitor to dock on.</param>
    /// <param name="previousStrip">A strip the shell may still keep reserved (see <see cref="ApplyPlacement"/>).</param>
    /// <param name="bounds">The window's bounds when docked.</param>
    /// <returns>False when it did not dock: the shell did not answer or refused, or there is nothing to reserve.</returns>
    private bool TryDock(ScreenInfo screen, PixelRect previousStrip, out Int32Rect bounds)
    {
        bounds = default;
        if (_dock is null)
        {
            return false;
        }

        int height = BottomHeight(screen);
        BottomLayout layout = PlanBottom(screen, height, previousStrip);
        if (layout.ReserveHeight <= 0)
        {
            // Not taller than the taskbar it covers: nothing is left to reserve, so it lies on top.
            return false;
        }

        PixelRect strip = _dock.Bounds;
        if (TaskbarCover.WindowOverHeldStrip(layout, strip, _dock.Reach, ToPixelRect(screen.Monitor)) is { } same)
        {
            // Docked already, on this monitor, with the strip this placement wants: nothing to ask the shell (a
            // probe that fails while Explorer is busy would drop a dock that works).
            _lastDockBounds = strip;
            _taskbarBelowStrip = layout.Taskbar;
            _coveredTaskbar = layout.Taskbar;
            bounds = new Int32Rect(same.X, same.Y, same.Width, same.Height);
            return true;
        }

        if (!_dock.IsDocked)
        {
            // The dock works on the monitor the window is on: move it there first (onto a strip the shell
            // still keeps, not above it, should the docking fail; over the taskbar when it covers that).
            PixelRect lying = layout.Window;
            WindowInterop.SetBounds(_hwnd, lying.X, lying.Y, lying.Width, lying.Height);
        }

        try
        {
            // The dock reserves the part of the keyboard above the taskbar it may cover, which it looks for while
            // it asks the shell (see ReachBelowStrip); the whole keyboard when there is none (another bar came
            // between, say).
            PixelRect granted = _dock.Dock(height);
            if (granted.IsEmpty)
            {
                return false;
            }

            _lastDockBounds = granted;
            PixelRect window = DockedWindow(granted);
            bounds = new Int32Rect(window.X, window.Y, window.Width, window.Height);
            return true;
        }
        catch (InvalidOperationException)
        {
            // Explorer is not running or refused the bar: lie on top of the screen instead.
            return false;
        }
    }

    private void OnDockBoundsChanged(PixelRect bounds)
    {
        if (_shown && _placement == Placement.Push && !bounds.IsEmpty)
        {
            _lastDockBounds = bounds;

            // Down over the taskbar right below the strip when the dock reserved only the part above it.
            PixelRect window = DockedWindow(bounds);
            WindowInterop.SetBounds(_hwnd, window.X, window.Y, window.Width, window.Height);
            if (_settings.CoverTaskbar)
            {
                // The dock looked at the taskbar while it asked the shell, but a taskbar that is still sliding in or
                // out may not be where it ends up yet. Look again in a moment: that asks the shell again only when
                // the keyboard should now reserve another part (see TryDock).
                _reapplyTimer.Stop();
                _reapplyTimer.Start();
            }

            RequestStateDump();
        }
    }

    /// <summary>Gives the reserved space back and returns windows that were pushed up. Returns the strip that was reserved.</summary>
    private PixelRect UndockAndRestore()
    {
        PixelRect strip = default;
        if (_dock is { IsDocked: true })
        {
            strip = _lastDockBounds;
            _dock.Undock();
        }

        _pushTimer?.Stop();
        RestorePushedWindow();
        return strip;
    }

    /// <summary>Height of the keyboard at the bottom of the screen, in pixels.</summary>
    private int BottomHeight(ScreenInfo screen)
    {
        double scale = screen.Scale;
        double widthDip = screen.Work.Width / scale;
        double row = Math.Clamp(screen.Monitor.Height / scale * RowShareOfMonitor, MinRowDip, MaxRowDip) * _settings.KeySize;
        double unitsHigh = _keys.UnitsHigh - _keys.BottomExtension + BottomRowExtension;
        double keysHigh = row * unitsHigh;

        // On a narrow (portrait) screen the pad gets the room it can, but never less than its minimum.
        double pad = _settings.ShowTouchpad ? Math.Clamp(keysHigh * TouchpadAspect, 170, Math.Max(170, widthDip * 0.3)) : 0;

        // Keys are not taller than they are wide, unless the user made them taller; and the keyboard always
        // leaves a good part of the screen for what is typed into.
        double chrome = ToolbarHeight + (_settings.ShowSuggestions && widthDip < WideLayoutWidth ? SuggestionRowHeight : 0) + 1;
        double highest = Math.Max(1, (screen.Monitor.Height / scale * MaxShareOfMonitor) - chrome) / unitsHigh;
        double widest = (widthDip - pad) * _settings.KeyWidth / _keys.UnitsWide * Math.Max(1, _settings.KeySize);
        row = Math.Max(1, Math.Min(row, Math.Min(widest, highest)));

        return (int)Math.Round((chrome + (row * unitsHigh)) * scale);
    }

    /// <summary>
    /// The smallest floating keyboard at a scale, in pixels: every toolbar button must fit. A window takes
    /// the scale of the monitor that shows most of it, which need not be the one that sets the other limits.
    /// </summary>
    private (int Width, int Height) MinFloatingSize(double scale) =>
        ((int)Math.Ceiling(MinFloatingWidthDip() * scale), (int)Math.Ceiling(MinFloatingHeightDip * scale));

    /// <summary>A comfortable first size for the floating keyboard: centred in the lower part of the screen.</summary>
    private Int32Rect DefaultFloatingBounds(ScreenInfo screen)
    {
        double scale = screen.Scale;
        double workWidth = screen.Work.Width / scale;
        double workHeight = screen.Work.Height / scale;
        double width = Math.Max(MinFloatingWidthDip(), Math.Min(workWidth * 0.62, 1180));
        double pad = _settings.ShowTouchpad ? width * 0.22 : 0;
        double row = Math.Clamp((width - pad - 8) / _keys.UnitsWide * 0.85, MinRowDip, MaxRowDip);
        double chrome = ToolbarHeight + (_settings.ShowSuggestions && width < WideLayoutWidth ? SuggestionRowHeight : 0) + FooterHeight + 4 + 2;
        double height = Math.Min(chrome + (row * _keys.UnitsHigh), workHeight * 0.6);

        int w = (int)Math.Round(width * scale);
        int h = (int)Math.Round(height * scale);
        int x = screen.Work.X + ((screen.Work.Width - w) / 2);
        int y = screen.WorkBottom - h - (int)(screen.Work.Height * 0.04);
        return new Int32Rect(x, y, w, h);
    }

    /// <summary>
    /// A floating rectangle from another monitor (where it was last), sized for <paramref name="screen"/>:
    /// on a monitor with another scale the keys keep the size they had there.
    /// </summary>
    private Int32Rect SizedFor(Int32Rect saved, ScreenInfo screen)
    {
        double from = WindowInterop.GetScreen(_hwnd, saved).Scale;
        if (Math.Abs(from - screen.Scale) < 0.01)
        {
            return saved;
        }

        double ratio = screen.Scale / from;
        return new Int32Rect(saved.X, saved.Y, (int)Math.Round(saved.Width * ratio), (int)Math.Round(saved.Height * ratio));
    }

    /// <summary>Puts a floating rectangle fully on its monitor, no bigger than the work area (used when the keyboard opens).</summary>
    private Int32Rect ClampToWork(Int32Rect r, ScreenInfo screen)
    {
        (int minW, int minH) = MinFloatingSize(screen.Scale);
        int w = Math.Clamp(r.Width, Math.Min(minW, screen.Work.Width), screen.Work.Width);
        int h = Math.Clamp(r.Height, Math.Min(minH, screen.Work.Height), screen.Work.Height);
        int x = Math.Clamp(r.X, screen.Work.X, screen.WorkRight - w);
        int y = Math.Clamp(r.Y, screen.Work.Y, screen.WorkBottom - h);
        return new Int32Rect(x, y, w, h);
    }

    /// <summary>
    /// The rule for a floating keyboard the user put somewhere: it may hang over the left, right and
    /// bottom edges, but the toolbar stays reachable and at least <see cref="KeepVisibleDip"/> of it
    /// stays on the screen. The monitor is the one under the toolbar, so the keyboard can be dragged
    /// onto any monitor, including one above. Moving and every later re-placement use this rule.
    /// </summary>
    /// <param name="r">The wanted rectangle.</param>
    /// <param name="resize">True to also fit the size to the monitor (not while moving).</param>
    private Int32Rect KeepVisible(Int32Rect r, bool resize)
    {
        int toolbarGuess = Math.Max(1, (int)Math.Round(ToolbarHeight * WindowInterop.GetScale(_hwnd)));
        ScreenInfo screen = WindowInterop.GetScreen(_hwnd, new Int32Rect(r.X, r.Y, Math.Max(1, r.Width), toolbarGuess));

        int w = r.Width;
        int h = r.Height;
        if (resize)
        {
            // The window takes the scale of the monitor that shows most of it: the toolbar must fit at that scale too.
            (int minW, int minH) = MinFloatingSize(Math.Max(screen.Scale, WindowInterop.GetScreen(_hwnd, r).Scale));
            w = Math.Clamp(w, Math.Min(minW, screen.Work.Width), screen.Work.Width);
            h = Math.Clamp(h, Math.Min(minH, screen.Work.Height), screen.Work.Height);
        }

        int keep = (int)Math.Round(KeepVisibleDip * screen.Scale);
        int toolbar = (int)Math.Round(ToolbarHeight * screen.Scale);
        int x = ClampSafe(r.X, screen.Work.X - w + keep, screen.WorkRight - keep);
        int y = ClampSafe(r.Y, screen.Work.Y, screen.WorkBottom - toolbar);
        return new Int32Rect(x, y, w, h);
    }

    /// <summary>Math.Clamp that never throws: when the range is empty the lower bound wins.</summary>
    private static int ClampSafe(int value, int min, int max) => Math.Clamp(value, min, Math.Max(min, max));

    /// <summary>
    /// Floating only: grows or shrinks the window by the given amount (device-independent pixels),
    /// so the keys keep their size when a section appears or disappears.
    /// </summary>
    private void ResizeFloating(double extraWidthDip, double extraHeightDip)
    {
        if (!_shown || _placement != Placement.Floating || _hwnd == 0)
        {
            return;
        }

        Int32Rect current = WindowInterop.GetBounds(_hwnd);
        ScreenInfo screen = WindowInterop.GetScreen(_hwnd);
        int dw = (int)Math.Round(extraWidthDip * screen.Scale);
        int dh = (int)Math.Round(extraHeightDip * screen.Scale);

        // Grow to the right and upwards: the bottom edge, nearest the user's hands, stays put. A
        // keyboard that fitted on the screen grows to the left instead where its right edge would
        // leave the screen; one the user hung over an edge stays where the user put it.
        var wanted = new Int32Rect(current.X, current.Y - dh, current.Width + dw, current.Height + dh);
        if (current.X + current.Width <= screen.WorkRight && wanted.X + wanted.Width > screen.WorkRight)
        {
            wanted.X = Math.Max(screen.Work.X, screen.WorkRight - wanted.Width);
        }

        Int32Rect bounds = KeepVisible(wanted, resize: true);
        _floatingBounds = bounds;
        PlaceFloating(bounds);
        RememberFloatingBounds();
    }

    private void RememberFloatingBounds()
    {
        if (_floatingBounds is { } b && !_options.TestMode)
        {
            _settings.FloatingBounds = [b.X, b.Y, b.Width, b.Height];
            SettingsChanged?.Invoke();
        }

        RequestStateDump();
    }

    private void CyclePlacement()
    {
        // A placement picked on the settings page after this button was tapped wins: both waited for the
        // finger (see AfterTouch), and the change that applies the pick is still to come.
        if (_placementPicked == _placementFromAuto)
        {
            return;
        }

        Placement next = _placement switch
        {
            Placement.Overlay => Placement.Push,
            Placement.Push => Placement.Floating,
            _ => Placement.Overlay,
        };

        _placement = next;
        if (!_options.TestMode)
        {
            // The user's choice from now on, also over --placement.
            _placementOverride = null;

            // The setting the current placement came from remembers the choice.
            if (_placementFromAuto)
            {
                _settings.AutoPlacement = next;
                _seenAutoPlacement = next;
            }
            else
            {
                _settings.ManualPlacement = next;
                _seenManualPlacement = next;
            }

            SettingsChanged?.Invoke();
        }

        // Closed meanwhile (with another finger, say): the choice holds for the next opening. A hidden
        // keyboard must not take screen space.
        if (_shown)
        {
            ApplyPlacement(push: next == Placement.Push);
        }

        _settingsPanel?.Refresh();
    }

    /// <summary>The toolbar and the strip at the bottom move the floating keyboard.</summary>
    private void AttachMoveDrag()
    {
        AttachMove(new PointerDrag(_toolbar, source => _placement == Placement.Floating && !Ui.IsInsideButton(source, _toolbar)));
        AttachMove(new PointerDrag(_footer, _ => _placement == Placement.Floating));

        void AttachMove(PointerDrag drag)
        {
            _drags.Add(drag);
            Int32Rect start = default;
            drag.Started += () => start = WindowInterop.GetBounds(_hwnd);
            drag.Moved += (dx, dy) =>
            {
                if (_placement != Placement.Floating)
                {
                    return;
                }

                Int32Rect r = KeepVisible(new Int32Rect(start.X + dx, start.Y + dy, start.Width, start.Height), resize: false);
                WindowInterop.Move(_hwnd, r.X, r.Y);
            };
            drag.Ended += () =>
            {
                if (_placement == Placement.Floating)
                {
                    _floatingBounds = WindowInterop.GetBounds(_hwnd);
                    RememberFloatingBounds();
                }
            };
        }
    }

    /// <summary>The corner at the bottom right resizes the floating keyboard.</summary>
    private void AttachResizeDrag(FrameworkElement grip)
    {
        var drag = new PointerDrag(grip, _ => _placement == Placement.Floating);
        _drags.Add(drag);
        Int32Rect start = default;
        drag.Started += () => start = WindowInterop.GetBounds(_hwnd);
        drag.Moved += (dx, dy) =>
        {
            if (_placement != Placement.Floating)
            {
                return;
            }

            // The monitor under the grip sets the limits. The keyboard never gets smaller than its
            // toolbar needs (nor than the screen, on a very small one), and one that already hangs
            // over an edge does not shrink the moment the grip is touched.
            var grip = new Int32Rect(start.X + start.Width - 1, start.Y + start.Height - 1, 1, 1);
            ScreenInfo screen = WindowInterop.GetScreen(_hwnd, grip);
            (int w, int h) = Fit(screen.Scale);

            // The window takes the scale of the monitor that shows most of it, which need not be the
            // grip's (it may change during the drag): the toolbar must fit at that scale too. For a
            // larger scale it grows only until the grip's monitor shows most of it again, though: else
            // the keyboard would grow while the finger makes it smaller.
            double own = ScaleOf(w, h);
            if (own > screen.Scale)
            {
                (int Width, int Height) fit = (w, h);
                (w, h) = SmallestAtGripScale(fit, Fit(own));

                // That grows both sides together, but usually only one of them decides which monitor shows
                // most of the window (the width for monitors side by side, the height for stacked ones):
                // the other side gives back what it does not need.
                (w, h) = SmallestAtGripScale((w, fit.Height), (w, h));
                (w, h) = SmallestAtGripScale((fit.Width, h), (w, h));
            }

            WindowInterop.Resize(_hwnd, w, h);

            (int Width, int Height) Fit(double scale)
            {
                (int minW, int minH) = MinFloatingSize(scale);
                minW = Math.Min(minW, screen.Work.Width);
                minH = Math.Min(minH, screen.Work.Height);
                return (
                    ClampSafe(start.Width + dx, minW, Math.Max(start.Width, screen.WorkRight - start.X)),
                    ClampSafe(start.Height + dy, minH, Math.Max(start.Height, screen.WorkBottom - start.Y)));
            }

            double ScaleOf(int width, int height) => WindowInterop.GetScreen(_hwnd, new Int32Rect(start.X, start.Y, width, height)).Scale;

            // The smallest size from small to large that a monitor with the grip's scale shows the most
            // of, with a pixel to spare (which monitor Windows picks when two show exactly as much is not
            // known); large when even that stays mostly on the monitor with the larger scale. Every size
            // in between fits the toolbar at the grip's scale.
            (int Width, int Height) SmallestAtGripScale((int Width, int Height) small, (int Width, int Height) large)
            {
                int steps = Math.Max(large.Width - small.Width, large.Height - small.Height);
                if (steps <= 0 || !AtGripScale(steps))
                {
                    return large;
                }

                // Step 0 (small) is shown mostly at the larger scale, the last step is not.
                int tooSmall = 0;
                int enough = steps;
                while (enough - tooSmall > 1)
                {
                    int middle = tooSmall + ((enough - tooSmall) / 2);
                    if (AtGripScale(middle))
                    {
                        enough = middle;
                    }
                    else
                    {
                        tooSmall = middle;
                    }
                }

                if (enough < steps && AtGripScale(enough + 1))
                {
                    enough++;
                }

                return SizeAt(enough);

                (int Width, int Height) SizeAt(int step) => (
                    small.Width + (int)((long)(large.Width - small.Width) * step / steps),
                    small.Height + (int)((long)(large.Height - small.Height) * step / steps));

                bool AtGripScale(int step)
                {
                    (int width, int height) = SizeAt(step);
                    return ScaleOf(width, height) <= screen.Scale;
                }
            }
        };
        drag.Ended += () =>
        {
            if (_placement == Placement.Floating)
            {
                _floatingBounds = WindowInterop.GetBounds(_hwnd);
                RememberFloatingBounds();
            }
        };
    }

    private void CancelDrags()
    {
        foreach (PointerDrag drag in _drags)
        {
            drag.Cancel();
        }
    }

    private void BringToFront()
    {
        _steppedBack = false;
        SetWindowPos(_hwnd, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | SWP_NOOWNERZORDER);
    }

    /// <summary>Makes the window see-through (floating only). 1 means solid.</summary>
    private void SetSeeThrough(double opacity)
    {
        long style = GetWindowLongPtr(_hwnd, GWL_EXSTYLE);
        if (opacity >= 0.99)
        {
            _wantLayered = false;
            if ((style & WS_EX_LAYERED) != 0)
            {
                SetWindowLongPtr(_hwnd, GWL_EXSTYLE, (nint)(style & ~WS_EX_LAYERED));
            }

            return;
        }

        _wantLayered = true;
        if ((style & WS_EX_LAYERED) == 0)
        {
            SetWindowLongPtr(_hwnd, GWL_EXSTYLE, (nint)(style | WS_EX_LAYERED));
        }

        SetLayeredWindowAttributes(_hwnd, 0, (byte)Math.Round(Math.Clamp(opacity, 0.3, 1) * 255), LWA_ALPHA);
    }
}
