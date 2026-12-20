using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;
using OnScreenKeyboard.Touchpad;
using static TouchTest.NativeMethods;

namespace TouchTest;

/// <summary>
/// A mouse pad to try with a real finger, and a recording of what the finger and the cursor did; injects no touch.
/// It shows a window with one pad that runs the keyboard's own gesture engine with the keyboard's settings and
/// moves the real cursor the way the keyboard does. Clicks and scrolling are only counted on screen, never sent,
/// so that trying it clicks nothing. The log holds every frame of the finger (position, contact size, pressure),
/// what the engine made of it, every mouse event of the desktop and the cursor's position and visibility about
/// every tenth of a millisecond. No keys are recorded.
/// </summary>
internal static class FingerRecord
{
    private const int MDT_EFFECTIVE_DPI = 0;
    private const int MDT_RAW_DPI = 2;

    /// <summary>Runs the session and writes the log to <paramref name="outPath"/>. Returns 0.</summary>
    public static int Run(string outPath)
    {
        using var trace = new CursorTrace();
        using var window = new PadWindow(trace);
        Application.Run(window);
        File.WriteAllText(outPath, window.Log(), Encoding.UTF8);
        Console.WriteLine("recorded: " + outPath);
        return 0;
    }

    [DllImport("user32.dll")]
    private static extern bool GetPointerTouchInfo(uint pointerId, out POINTER_TOUCH_INFO info);

    [DllImport("user32.dll")]
    private static extern nint MonitorFromWindow(nint hwnd, uint flags);

    [DllImport("shcore.dll")]
    private static extern int GetDpiForMonitor(nint monitor, int dpiType, out uint dpiX, out uint dpiY);

    private sealed class PadWindow : Form, IMouseSink
    {
        private const int WM_MOUSEACTIVATE = 0x0021;
        private const int WM_POINTERUPDATE = 0x0245;
        private const int WM_POINTERDOWN = 0x0246;
        private const int WM_POINTERUP = 0x0247;
        private const int WM_POINTERACTIVATE = 0x024B;
        private const int WM_POINTERCAPTURECHANGED = 0x024C;
        private const int WS_EX_NOACTIVATE = 0x08000000;
        private const int WS_EX_TOPMOST = 0x00000008;
        private const nuint MoveSignature = 0x4F534B31;

        private readonly CursorTrace trace;
        private readonly List<(double Ms, string Line)> lines = [];
        private readonly Dictionary<uint, char> contacts = [];
        private readonly TouchpadSettings settings = new() { TapMaxTravel = 10, TapForgivenTravel = 16 };
        private readonly TouchpadGestureEngine engine;
        private readonly Stopwatch clock = Stopwatch.StartNew();
        private readonly System.Windows.Forms.Timer tick = new() { Interval = 15 };
        private readonly System.Windows.Forms.Timer closeTimer = new() { Interval = 1200 };
        private Rectangle pad;
        private Rectangle done;
        private double unitsPerPixel = 1;
        private int clicks;
        private int rightClicks;
        private int wheel;
        private bool dragging;
        private bool finished;
        private long flashUntil;

        public PadWindow(CursorTrace trace)
        {
            this.trace = trace;
            engine = new TouchpadGestureEngine(this, settings);
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false;
            TopMost = true;
            DoubleBuffered = true;
            BackColor = Color.FromArgb(30, 30, 34);
            Rectangle area = Screen.PrimaryScreen!.WorkingArea;
            Bounds = new Rectangle(area.X + area.Width / 20, area.Y + area.Height / 40, area.Width * 9 / 10, area.Height * 42 / 100);
            tick.Tick += (_, _) => OnTick();
            tick.Start();
            closeTimer.Tick += (_, _) => Close();
        }

        protected override bool ShowWithoutActivation => true;

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams p = base.CreateParams;
                p.ExStyle |= WS_EX_NOACTIVATE | WS_EX_TOPMOST;
                return p;
            }
        }

        /// <summary>Everything that was seen, in order of time.</summary>
        public string Log()
        {
            var all = new List<(double Ms, string Line)>(lines);
            all.AddRange(trace.Events().Select(e => (e.Ms, "M " + CursorTrace.Describe(e))));
            all.AddRange(trace.Cursor().Select(c => (c.Ms, string.Create(CultureInfo.InvariantCulture, $"C {c.Ms,8:0.0} ms  cursor {c.X},{c.Y} flags {c.Flags}"))));
            var text = new StringBuilder();
            text.AppendLine("# " + trace.PollStats);
            foreach ((_, string line) in all.OrderBy(entry => entry.Ms))
            {
                text.AppendLine(line);
            }

            return text.ToString();
        }

        void IMouseSink.Move(int dx, int dy)
        {
            if (!GetCursorPos(out POINT from))
            {
                return;
            }

            int x = from.x + dx;
            int y = from.y + dy;
            var input = new INPUT { type = INPUT_MOUSE };
            input.u.mi.dx = PadGeometry.ToAbsolute(x, GetSystemMetrics(SM_XVIRTUALSCREEN), GetSystemMetrics(SM_CXVIRTUALSCREEN));
            input.u.mi.dy = PadGeometry.ToAbsolute(y, GetSystemMetrics(SM_YVIRTUALSCREEN), GetSystemMetrics(SM_CYVIRTUALSCREEN));
            input.u.mi.dwFlags = MOUSEEVENTF_MOVE | MOUSEEVENTF_ABSOLUTE | MOUSEEVENTF_VIRTUALDESK;
            input.u.mi.dwExtraInfo = MoveSignature;
            _ = SendInput(1, [input], Marshal.SizeOf<INPUT>());
            _ = GetCursorPos(out POINT to);
            Note(string.Create(CultureInfo.InvariantCulture, $"engine Move {dx},{dy}: {from.x},{from.y} -> wanted {x},{y}, got {to.x},{to.y}"));
        }

        void IMouseSink.ButtonDown(OnScreenKeyboard.Touchpad.MouseButton button)
        {
            Note("engine ButtonDown " + button);
            dragging = engine.IsDragging;
        }

        void IMouseSink.ButtonUp(OnScreenKeyboard.Touchpad.MouseButton button)
        {
            Note("engine ButtonUp " + button);
            dragging = false;
            if (button == OnScreenKeyboard.Touchpad.MouseButton.Left)
            {
                clicks++;
            }
            else
            {
                rightClicks++;
            }

            flashUntil = clock.ElapsedMilliseconds + 180;
            Invalidate();
        }

        void IMouseSink.Wheel(int delta, bool horizontal)
        {
            Note(string.Create(CultureInfo.InvariantCulture, $"engine Wheel {delta} {(horizontal ? "horizontal" : "vertical")}"));
            wheel += delta;
            Invalidate();
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            nint monitor = MonitorFromWindow(Handle, 2);
            _ = GetDpiForMonitor(monitor, MDT_EFFECTIVE_DPI, out uint effective, out _);
            uint raw = 0;
            _ = monitor != 0 && GetDpiForMonitor(monitor, MDT_RAW_DPI, out raw, out _) == 0;
            unitsPerPixel = PadGeometry.UnitsPerPixel(raw, effective);
            settings.Speed = 1.5 / unitsPerPixel;
            Note(string.Create(
                CultureInfo.InvariantCulture,
                $"window {Bounds}, screen {Screen.PrimaryScreen!.Bounds}, effective dpi {effective}, raw dpi {raw}, units per pixel {unitsPerPixel:0.0000}, tap travel {settings.TapMaxTravel}, forgiven {settings.TapForgivenTravel}, guard {settings.LiftGuardMs} ms below {settings.LiftGuardSpeed}"));
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Layout();
            Graphics g = e.Graphics;
            int margin = Height / 20;
            using var big = new Font("Segoe UI", Math.Max(12f, Height / 26f), FontStyle.Bold, GraphicsUnit.Pixel);
            using var white = new SolidBrush(Color.White);
            string text = finished
                ? "Thank you!"
                : "Try this mouse pad with your finger: move the cursor, aim at something small and lift, tap, double-tap, "
                    + "tap-and-drag, two fingers to scroll.\nClicks are only counted here, nothing is really clicked.\n"
                    + "Touch DONE with your finger when you have seen enough.\n\n"
                    + string.Create(CultureInfo.InvariantCulture, $"Clicks: {clicks}     Right-clicks: {rightClicks}     Scroll: {wheel / 120.0:0.0}{(dragging ? "     DRAGGING" : string.Empty)}");
            g.DrawString(text, big, white, new RectangleF(margin, margin, pad.X - (2 * margin), Height - (2 * margin)));

            bool flash = clock.ElapsedMilliseconds < flashUntil;
            using var fill = new SolidBrush(flash ? Color.FromArgb(90, 170, 255) : dragging ? Color.FromArgb(60, 140, 120) : Color.FromArgb(40, 110, 200));
            g.FillRectangle(fill, pad);
            SizeF size = g.MeasureString("Mouse pad", big);
            g.DrawString("Mouse pad", big, white, pad.X + ((pad.Width - size.Width) / 2), pad.Y + ((pad.Height - size.Height) / 2));

            using var green = new SolidBrush(Color.FromArgb(30, 150, 80));
            g.FillRectangle(green, done);
            size = g.MeasureString("DONE", big);
            g.DrawString("DONE", big, white, done.X + ((done.Width - size.Width) / 2), done.Y + ((done.Height - size.Height) / 2));
        }

        protected override void WndProc(ref Message m)
        {
            switch (m.Msg)
            {
                case WM_MOUSEACTIVATE:
                case WM_POINTERACTIVATE:
                    m.Result = 3; // MA_NOACTIVATE / PA_NOACTIVATE
                    return;
                case WM_POINTERDOWN:
                case WM_POINTERUPDATE:
                case WM_POINTERUP:
                case WM_POINTERCAPTURECHANGED:
                    if (OnPointer(m.Msg, m.WParam, m.LParam))
                    {
                        m.Result = 0;
                        return;
                    }

                    break;
                default:
                    break;
            }

            base.WndProc(ref m);
        }

        private new void Layout()
        {
            int margin = Height / 20;
            int padWidth = Width * 30 / 100;
            int doneWidth = Width / 8;
            done = new Rectangle(Width - margin - doneWidth, margin, doneWidth, Height / 4);
            pad = new Rectangle(done.X - margin - padWidth, margin, padWidth, Height - (2 * margin));
        }

        private void OnTick()
        {
            engine.Tick(clock.ElapsedMilliseconds);
            if (flashUntil != 0 && clock.ElapsedMilliseconds >= flashUntil)
            {
                flashUntil = 0;
                Invalidate();
            }
        }

        /// <summary>Logs a pointer message; true when the window keeps it to itself (the finger came down on the pad or on DONE).</summary>
        private bool OnPointer(int message, nint wParam, nint lParam)
        {
            Layout();
            uint id = (uint)((long)wParam & 0xFFFF);
            int x = (short)((long)lParam & 0xFFFF);
            int y = (short)(((long)lParam >> 16) & 0xFFFF);
            long now = clock.ElapsedMilliseconds;
            if (message == WM_POINTERDOWN)
            {
                Point client = PointToClient(new Point(x, y));
                contacts[id] = pad.Contains(client) ? 'P' : done.Contains(client) ? 'D' : '-';
            }

            if (!contacts.TryGetValue(id, out char where))
            {
                return false;
            }

            string name = message switch
            {
                WM_POINTERDOWN => "DOWN",
                WM_POINTERUPDATE => "UPDATE",
                WM_POINTERUP => "UP",
                _ => "CAPTURECHANGED",
            };
            string detail = string.Empty;
            if (GetPointerTouchInfo(id, out POINTER_TOUCH_INFO info))
            {
                detail = string.Create(
                    CultureInfo.InvariantCulture,
                    $" contact {info.rcContact.right - info.rcContact.left}x{info.rcContact.bottom - info.rcContact.top} pressure {info.pressure} himetric {info.pointerInfo.ptHimetricLocationRaw.x},{info.pointerInfo.ptHimetricLocationRaw.y} history {info.pointerInfo.historyCount} frame {info.pointerInfo.frameId} flags 0x{info.pointerInfo.pointerFlags:X}");
            }

            Note(string.Create(CultureInfo.InvariantCulture, $"pointer {name} id {id} on {where} at {x},{y} t {now}{detail}"));

            if (message != WM_POINTERDOWN && message != WM_POINTERUPDATE)
            {
                contacts.Remove(id);
            }

            if (where == 'P')
            {
                double ux = x * unitsPerPixel;
                double uy = y * unitsPerPixel;
                switch (message)
                {
                    case WM_POINTERDOWN:
                        if (GetCursorPos(out POINT at))
                        {
                            // What the keyboard does when a finger lands: the smallest movement and back shows the cursor.
                            Nudge(1);
                            Nudge(-1);
                            _ = SetCursorPos(at.x, at.y);
                        }

                        engine.ContactDown((int)id, ux, uy, now);
                        break;
                    case WM_POINTERUPDATE:
                        engine.ContactMove((int)id, ux, uy, now);
                        break;
                    case WM_POINTERUP:
                        engine.ContactUp((int)id, ux, uy, now);
                        break;
                    default:
                        engine.Cancel();
                        break;
                }
            }
            else if (where == 'D' && message == WM_POINTERUP && !finished)
            {
                finished = true;
                Note("=== done");
                Invalidate();
                closeTimer.Start();
            }

            return where != '-';
        }

        private static void Nudge(int dx)
        {
            var input = new INPUT { type = INPUT_MOUSE };
            input.u.mi.dx = dx;
            input.u.mi.dwFlags = MOUSEEVENTF_MOVE;
            input.u.mi.dwExtraInfo = MoveSignature;
            _ = SendInput(1, [input], Marshal.SizeOf<INPUT>());
        }

        private void Note(string text)
        {
            double now = trace.Now;
            lines.Add((now, string.Create(CultureInfo.InvariantCulture, $"P {now,8:0.0} ms  {text}")));
        }
    }
}
