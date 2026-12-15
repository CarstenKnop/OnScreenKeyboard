using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using static OnScreenKeyboard.App.Native.NativeMethods;

namespace OnScreenKeyboard.App.Native;

/// <summary>A command picked from the tray icon's menu.</summary>
internal enum TrayCommand
{
    Toggle = 1,
    Settings = 2,
    Exit = 3,
    StayInTray = 4,
}

/// <summary>
/// The notification-area icon: a tap shows or hides the keyboard, a right-click (or
/// press-and-hold) opens a small menu. Written against Shell_NotifyIcon directly, so the app
/// does not have to load Windows Forms.
/// </summary>
internal sealed class TrayIcon : IDisposable
{
    private const int CallbackMessage = WM_APP + 1;
    private const uint IconId = 1;

    /// <summary>Explorer can be busy for minutes after sign-in: keep trying this long.</summary>
    private const int MaxAttempts = 45;

    private static readonly TimeSpan RetryInterval = TimeSpan.FromSeconds(4);

    private readonly MessageWindow _window;
    private readonly uint _taskbarCreated;
    private readonly Func<bool> _isKeyboardVisible;
    private readonly Func<bool> _staysInTray;

    // Shell_NotifyIcon may be called from a background thread (it only talks to Explorer);
    // this lock keeps an add from running at the same time as Dispose.
    private readonly Lock _gate = new();
    private CancellationTokenSource? _retry;
    private long _lastToggle;
    private nint _icon;
    private volatile bool _version4;
    private bool _disposed;

    /// <param name="window">The window that gets the icon's messages.</param>
    /// <param name="isKeyboardVisible">Whether the keyboard is in sight (the menu offers to show or to hide it).</param>
    /// <param name="staysInTray">Whether "Stay in the tray" is on (its menu item has a check mark then).</param>
    public TrayIcon(MessageWindow window, Func<bool> isKeyboardVisible, Func<bool> staysInTray)
    {
        _window = window;
        _isKeyboardVisible = isKeyboardVisible;
        _staysInTray = staysInTray;
        _taskbarCreated = RegisterWindowMessageW("TaskbarCreated");

        // Explorer runs at a lower integrity level than a keyboard with UI access:
        // let its messages through explicitly.
        ChangeWindowMessageFilterEx(window.Handle, _taskbarCreated, MSGFLT_ALLOW, 0);
        ChangeWindowMessageFilterEx(window.Handle, CallbackMessage, MSGFLT_ALLOW, 0);

        _window.AddHook(WndProc);
        int size = GetSystemMetricsForDpi(SM_CXSMICON, GetDpiForSystem());
        _icon = CreateIcon(Math.Clamp(size, 16, 64));

        if (!TryAdd(afterFailure: false))
        {
            // Explorer did not answer in time (it may not even be ready yet): keep trying in the background.
            StartRetrying(immediately: false);
        }
    }

    /// <summary>Raised on the UI thread when the user picks something.</summary>
    public event Action<TrayCommand>? Command;

    public void Dispose()
    {
        _window.RemoveHook(WndProc);
        _retry?.Cancel();
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;

            // Also when the add seemed to fail: a request that timed out may still have been carried out.
            NOTIFYICONDATAW data = NewData();
            Shell_NotifyIconW(NIM_DELETE, ref data);
        }

        if (_icon != 0)
        {
            DestroyIcon(_icon);
            _icon = 0;
        }
    }

    /// <summary>
    /// Draws the app icon: a small keyboard. Used for the tray and, at larger sizes, anywhere
    /// else the app needs its picture.
    /// </summary>
    public static BitmapSource RenderIcon(int pixels)
    {
        var visual = new DrawingVisual();
        using (DrawingContext dc = visual.RenderOpen())
        {
            double s = pixels;
            var body = new Rect(s * 0.03, s * 0.19, s * 0.94, s * 0.62);
            var fill = new SolidColorBrush(Color.FromRgb(0x3B, 0x82, 0xF6));
            var edge = new Pen(new SolidColorBrush(Color.FromRgb(0x1D, 0x4E, 0xD8)), Math.Max(1, s / 32));
            dc.DrawRoundedRectangle(fill, edge, body, s * 0.12, s * 0.12);

            Brush keys = Brushes.White;
            double key = s * 0.13;
            double gap = s * 0.055;
            double left = body.Left + ((body.Width - ((key * 5) + (gap * 4))) / 2);
            for (int row = 0; row < 2; row++)
            {
                for (int column = 0; column < 5; column++)
                {
                    dc.DrawRectangle(keys, null, new Rect(left + (column * (key + gap)), body.Top + (s * 0.1) + (row * (key + gap)), key, key));
                }
            }

            dc.DrawRectangle(keys, null, new Rect(left + key + gap, body.Top + (s * 0.1) + (2 * (key + gap)), (key * 3) + (gap * 2), key * 0.8));
        }

        var bitmap = new RenderTargetBitmap(pixels, pixels, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        bitmap.Freeze();
        return bitmap;
    }

    private static nint CreateIcon(int pixels)
    {
        // An icon resource may be a PNG image; that keeps the alpha channel without GDI bitmaps.
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(RenderIcon(pixels)));
        using var stream = new MemoryStream();
        encoder.Save(stream);
        byte[] png = stream.ToArray();
        return CreateIconFromResourceEx(png, (uint)png.Length, true, 0x00030000, pixels, pixels, 0);
    }

    private NOTIFYICONDATAW NewData() => new()
    {
        cbSize = Marshal.SizeOf<NOTIFYICONDATAW>(),
        hWnd = _window.Handle,
        uID = IconId,
        szTip = "",
        szInfo = "",
        szInfoTitle = "",
    };

    /// <summary>
    /// Adds the icon. Returns true when the icon is there (or the tray is disposed, so nobody
    /// should try again). Callable from any thread.
    /// </summary>
    private bool TryAdd(bool afterFailure)
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return true;
            }

            NOTIFYICONDATAW data = NewData();
            data.uFlags = NIF_MESSAGE | NIF_ICON | NIF_TIP | NIF_SHOWTIP;
            data.uCallbackMessage = CallbackMessage;
            data.hIcon = _icon;
            data.szTip = "On-Screen Keyboard";

            // After a failed attempt the icon may exist anyway (Explorer carried out a request that
            // timed out): then it only needs updating, and it still needs the version below.
            bool added = (afterFailure && Shell_NotifyIconW(NIM_MODIFY, ref data)) || Shell_NotifyIconW(NIM_ADD, ref data);
            if (added)
            {
                data.uVersion = NOTIFYICON_VERSION_4;
                _version4 = Shell_NotifyIconW(NIM_SETVERSION, ref data);
            }

            return added;
        }
    }

    private void StartRetrying(bool immediately)
    {
        _retry?.Cancel();
        var retry = new CancellationTokenSource();
        _retry = retry;
        CancellationToken token = retry.Token;

        // Each attempt can block for several seconds while Explorer is busy: not on the UI thread.
        _ = Task.Run(
            async () =>
            {
                try
                {
                    for (int attempt = 0; attempt < MaxAttempts; attempt++)
                    {
                        if (attempt > 0 || !immediately)
                        {
                            await Task.Delay(RetryInterval, token).ConfigureAwait(false);
                        }

                        if (token.IsCancellationRequested || TryAdd(afterFailure: true))
                        {
                            return;
                        }
                    }
                }
                catch (OperationCanceledException)
                {
                    // Disposed, or Explorer restarted and a new round of attempts began.
                }
            },
            CancellationToken.None);
    }

    private void Toggle()
    {
        // Enter on the icon reports twice; ignore the echo.
        long now = Stopwatch.GetTimestamp();
        if (Stopwatch.GetElapsedTime(_lastToggle, now) > TimeSpan.FromMilliseconds(250))
        {
            _lastToggle = now;
            Command?.Invoke(TrayCommand.Toggle);
        }
    }

    private nint WndProc(nint hwnd, int message, nint wParam, nint lParam, ref bool handled)
    {
        if ((uint)message == _taskbarCreated)
        {
            // Explorer restarted: the icon is gone and has to be added again.
            _version4 = false;
            StartRetrying(immediately: true);
            return 0;
        }

        if (message != CallbackMessage)
        {
            return 0;
        }

        handled = true;

        // Version 4: the event is in the low word of lParam, the anchor point in wParam.
        // Without version 4 (Explorer did not accept it), lParam is a plain mouse message.
        int notification = (int)(lParam.ToInt64() & 0xFFFF);
        switch (notification)
        {
            case NIN_SELECT:
            case NIN_KEYSELECT:
                Toggle();
                break;

            case WM_CONTEXTMENU:
                int x = (short)(wParam.ToInt64() & 0xFFFF);
                int y = (short)((wParam.ToInt64() >> 16) & 0xFFFF);
                ShowMenu(x, y);
                break;

            case WM_LBUTTONUP when !_version4:
                Toggle();
                break;

            case WM_RBUTTONUP when !_version4:
                if (GetCursorPos(out POINT cursor))
                {
                    ShowMenu(cursor.X, cursor.Y);
                }

                break;
        }

        return 0;
    }

    private void ShowMenu(int x, int y)
    {
        nint menu = CreatePopupMenu();
        if (menu == 0)
        {
            return;
        }

        try
        {
            AppendMenuW(menu, MF_STRING, (nuint)TrayCommand.Toggle, _isKeyboardVisible() ? "Hide keyboard" : "Show keyboard");
            AppendMenuW(menu, MF_STRING | (_staysInTray() ? MF_CHECKED : 0), (nuint)TrayCommand.StayInTray, "Stay in the tray");
            AppendMenuW(menu, MF_STRING, (nuint)TrayCommand.Settings, "Settings");
            AppendMenuW(menu, MF_SEPARATOR, 0, null);
            AppendMenuW(menu, MF_STRING, (nuint)TrayCommand.Exit, "Exit");

            // Without this the menu does not close when the user taps somewhere else.
            SetForegroundWindow(_window.Handle);
            int picked = TrackPopupMenuEx(menu, TPM_RETURNCMD | TPM_NONOTIFY | TPM_RIGHTBUTTON | TPM_BOTTOMALIGN, x, y, _window.Handle, 0);
            PostMessage(_window.Handle, WM_NULL, 0, 0);

            if (picked != 0)
            {
                Command?.Invoke((TrayCommand)picked);
            }
        }
        finally
        {
            DestroyMenu(menu);
        }
    }
}
