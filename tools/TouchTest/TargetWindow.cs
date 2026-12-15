using System.Diagnostics;
using System.Drawing;
using System.Windows.Forms;
using static TouchTest.NativeMethods;

namespace TouchTest;

/// <summary>
/// The window that receives what the keyboard types: a form with one multi-line text box, on its own STA thread
/// with a WinForms message loop (which also translates dead keys and AltGr). Every change of the text is
/// time-stamped, so tests can tell when characters arrived. All members may be called from any thread.
/// </summary>
internal sealed class TargetWindow : IDisposable
{
    private const int UiTimeoutMs = 5000;

    private readonly Thread thread;
    private readonly ManualResetEventSlim ready = new(false);
    private readonly Lock changesGate = new();
    private readonly List<(long Timestamp, int Length)> changes = [(Stopwatch.GetTimestamp(), 0)];
    private Form? form;
    private TextBox? textBox;
    private Exception? startupError;

    private TargetWindow(PixelRect bounds)
    {
        thread = new Thread(() => UiThread(bounds)) { IsBackground = true, Name = "TouchTest target window" };
        thread.SetApartmentState(ApartmentState.STA);
    }

    /// <summary>The top-level window.</summary>
    public nint Handle { get; private set; }

    /// <summary>Opens the window at <paramref name="bounds"/> (physical pixels) and waits until it is shown.</summary>
    public static TargetWindow Open(PixelRect bounds)
    {
        var window = new TargetWindow(bounds);
        window.thread.Start();
        if (!window.ready.Wait(15_000))
        {
            throw new RunAbortedException("the target window did not open within 15 s");
        }

        if (window.startupError != null)
        {
            throw new RunAbortedException("the target window could not be opened: " + window.startupError.Message);
        }

        return window;
    }

    /// <summary>The text in the text box.</summary>
    public string ReadText() => OnUi(() => textBox!.Text);

    /// <summary>Empties the text box (the keyboard app is not told).</summary>
    public void ClearText() => OnUi(() =>
    {
        textBox!.Clear();
        lock (changesGate)
        {
            changes.Clear();
            changes.Add((Stopwatch.GetTimestamp(), textBox.TextLength));
        }

        return true;
    });

    /// <summary>True when the text box has the keyboard focus inside the target window.</summary>
    public bool TextBoxHasFocus() => OnUi(() => textBox!.Focused);

    /// <summary>The text box in screen coordinates (physical pixels).</summary>
    public PixelRect TextBoxScreenRect() => OnUi(() =>
    {
        Rectangle r = textBox!.RectangleToScreen(textBox.ClientRectangle);
        return new PixelRect(r.X, r.Y, r.Width, r.Height);
    });

    /// <summary>The keyboard layout id (KLID) that is active for the target window's thread, for example "00000406".</summary>
    public string ReadKeyboardLayoutName() => OnUi(CurrentKeyboardLayoutName);

    /// <summary>
    /// Makes the target window the foreground window with the text box focused. Tries SetForegroundWindow first and,
    /// when Windows refuses (this process did not receive the last input), attaches to the input of the current
    /// foreground thread for the call. Returns true when the window is in the foreground afterwards.
    /// </summary>
    public bool BringToForeground() => OnUi(() =>
    {
        nint hwnd = form!.Handle;
        if (GetForegroundWindow() != hwnd)
        {
            form.Activate();
        }

        if (GetForegroundWindow() != hwnd)
        {
            nint foreground = GetForegroundWindow();
            uint foregroundThread = foreground == 0 ? 0 : GetWindowThreadProcessId(foreground, out _);
            uint self = GetCurrentThreadId();
            bool attached = foregroundThread != 0 && foregroundThread != self && AttachThreadInput(self, foregroundThread, true);
            try
            {
                _ = BringWindowToTop(hwnd);
                _ = SetForegroundWindow(hwnd);
            }
            finally
            {
                if (attached)
                {
                    _ = AttachThreadInput(self, foregroundThread, false);
                }
            }
        }

        textBox!.Focus();
        return GetForegroundWindow() == hwnd;
    });

    /// <summary>When the text last changed (<see cref="Stopwatch.GetTimestamp"/>).</summary>
    public long LastChange
    {
        get
        {
            lock (changesGate)
            {
                return changes[^1].Timestamp;
            }
        }
    }

    /// <summary>The length of the text right after the last change at or before <paramref name="timestamp"/> (since the last <see cref="ClearText"/>).</summary>
    public int LengthAt(long timestamp)
    {
        lock (changesGate)
        {
            for (int i = changes.Count - 1; i >= 0; i--)
            {
                if (changes[i].Timestamp <= timestamp)
                {
                    return changes[i].Length;
                }
            }

            return 0;
        }
    }

    /// <summary>Closes the window and ends its thread.</summary>
    public void Dispose()
    {
        if (form != null && thread.IsAlive)
        {
            try
            {
                form.BeginInvoke(new Action(form.Close));
            }
            catch (InvalidOperationException)
            {
                // The window is already gone.
            }

            thread.Join(3000);
        }

        ready.Dispose();
    }

    private void UiThread(PixelRect bounds)
    {
        try
        {
            Application.EnableVisualStyles();
            var box = new TextBox
            {
                Multiline = true,
                AcceptsReturn = true,
                AcceptsTab = true,
                WordWrap = true,
                ScrollBars = ScrollBars.Vertical,
                Dock = DockStyle.Fill,
                Font = new Font("Segoe UI", 16f),
            };
            var window = new Form
            {
                Text = "TouchTest target - do not touch",
                StartPosition = FormStartPosition.Manual,
                Bounds = new Rectangle(bounds.X, bounds.Y, bounds.W, bounds.H),
                MinimizeBox = false,
                MaximizeBox = false,
                ShowInTaskbar = true,
            };
            window.Controls.Add(box);
            box.TextChanged += (_, _) => Record(box.TextLength);
            window.Shown += (_, _) =>
            {
                // WinForms may scale a new form to the monitor's DPI; the harness wants exactly these physical pixels.
                window.Bounds = new Rectangle(bounds.X, bounds.Y, bounds.W, bounds.H);
                window.ActiveControl = box;
                textBox = box;
                form = window;
                Handle = window.Handle;
                ready.Set();
            };
            Application.Run(window);
        }
        catch (Exception ex)
        {
            startupError = ex;
            ready.Set();
        }
    }

    private void Record(int length)
    {
        lock (changesGate)
        {
            changes.Add((Stopwatch.GetTimestamp(), length));
        }
    }

    private T OnUi<T>(Func<T> function)
    {
        Form window = form ?? throw new RunAbortedException("the target window is not open");
        IAsyncResult pending;
        try
        {
            pending = window.BeginInvoke(function);
        }
        catch (InvalidOperationException ex)
        {
            throw new RunAbortedException("the target window is gone: " + ex.Message);
        }

        if (!pending.AsyncWaitHandle.WaitOne(UiTimeoutMs))
        {
            throw new RunAbortedException("the target window did not respond within 5 s");
        }

        return (T)window.EndInvoke(pending)!;
    }
}
