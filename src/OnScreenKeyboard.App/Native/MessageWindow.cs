using System.Windows.Interop;
using static OnScreenKeyboard.App.Native.NativeMethods;

namespace OnScreenKeyboard.App.Native;

/// <summary>
/// An invisible top-level window that receives messages for the tray icon and the hotkey.
/// It is a real top-level window (not message-only), because only those get the
/// "TaskbarCreated" broadcast after Explorer restarts.
/// </summary>
internal sealed class MessageWindow : IDisposable
{
    private readonly HwndSource _source;

    /// <param name="title">Window title; another copy of the program finds the window by it.</param>
    public MessageWindow(string title)
    {
        var parameters = new HwndSourceParameters(title)
        {
            Width = 0,
            Height = 0,
            WindowStyle = WS_POPUP,
            ExtendedWindowStyle = unchecked((int)(WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE)),
        };

        _source = new HwndSource(parameters);
    }

    public nint Handle => _source.Handle;

    public void AddHook(HwndSourceHook hook) => _source.AddHook(hook);

    public void RemoveHook(HwndSourceHook hook) => _source.RemoveHook(hook);

    public void Dispose() => _source.Dispose();
}
