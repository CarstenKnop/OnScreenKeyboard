using System;
using System.ComponentModel;
using System.Drawing;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace OnScreenKeyboard.Setup;

/// <summary>The one window of setup and of the uninstaller: what will happen, a few choices, progress, result.</summary>
internal sealed class SetupForm : Form
{
    private readonly bool _uninstall;
    private readonly InstalledState? _installed;
    private readonly float _scale;
    private readonly bool _asksForApproval;
    private readonly Label _body;
    private readonly CheckBox _startWithWindows;
    private readonly CheckBox _desktopShortcut;
    private readonly CheckBox _openWhenDone;
    private readonly CheckBox _removeUserData;
    private readonly ProgressBar _progress;
    private readonly Label _status;
    private readonly Button _primary;
    private readonly Button _cancel;
    private bool _busy;
    private bool _finished;

    public SetupForm(bool uninstall)
    {
        _uninstall = uninstall;
        _installed = uninstall ? null : Installer.GetInstalled();
        _scale = SystemScale();

        // Windows will ask for administrator approval (not in a test run, and not when setup has those rights already).
        _asksForApproval = Product.TestRoot is null && !NativeMethods.IsElevated();

        SuspendLayout();
        Text = uninstall ? $"Remove {Product.DisplayName}" : $"{Product.DisplayName} Setup";
        Font = SystemFonts.MessageBoxFont;
        AutoScaleMode = AutoScaleMode.None;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Icon? appIcon = TryGetIcon();
        if (appIcon is not null)
        {
            Icon = appIcon;
        }

        int width = S(470);
        var layout = new TableLayoutPanel
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 1,
            Padding = new Padding(S(22), S(18), S(22), S(16)),
        };
        Controls.Add(layout);

        // Heading: the app icon and what this window does.
        var header = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, 0, 0, S(10)) };
        if (appIcon is not null)
        {
            header.Controls.Add(new PictureBox
            {
                Image = new Icon(appIcon, S(40), S(40)).ToBitmap(),
                SizeMode = PictureBoxSizeMode.Zoom,
                Size = new Size(S(40), S(40)),
                Margin = new Padding(0, 0, S(12), 0),
            });
        }

        (string heading, string body, string action) = Texts();
        header.Controls.Add(new Label
        {
            Text = heading,
            AutoSize = true,
            Font = new Font(Font.FontFamily, Font.SizeInPoints * 1.4f, FontStyle.Bold),
            Anchor = AnchorStyles.Left,
            Margin = new Padding(0, S(8), 0, 0),
        });
        layout.Controls.Add(header);

        // Wrapping labels get the full width (in an auto-sized table they would otherwise wrap much narrower).
        _body = new Label { Text = body, AutoSize = true, MinimumSize = new Size(width, 0), MaximumSize = new Size(width, 0), Margin = new Padding(0, 0, 0, S(12)) };
        layout.Controls.Add(_body);

        _startWithWindows = Choice(layout, "Start with Windows (the keyboard waits in the notification area)", _installed?.StartsWithWindows ?? true, !uninstall);
        _desktopShortcut = Choice(layout, "Put a shortcut on the desktop", _installed?.HasDesktopShortcut ?? false, !uninstall);
        _openWhenDone = Choice(layout, "Open the keyboard when setup has finished", true, !uninstall);
        _removeUserData = Choice(layout, "Also delete my settings and learned words", false, uninstall);

        _progress = new ProgressBar { Width = width, Height = S(14), Visible = false, Margin = new Padding(0, S(14), 0, S(4)), MarqueeAnimationSpeed = 30 };
        layout.Controls.Add(_progress);
        _status = new Label { AutoSize = true, MinimumSize = new Size(width, 0), MaximumSize = new Size(width, 0), Margin = new Padding(0, S(6), 0, 0) };
        layout.Controls.Add(_status);

        var buttons = new FlowLayoutPanel
        {
            AutoSize = true,
            FlowDirection = FlowDirection.RightToLeft,
            WrapContents = false,
            Anchor = AnchorStyles.Right,
            Margin = new Padding(0, S(18), 0, 0),
        };
        _cancel = new Button { Text = "Cancel", AutoSize = true, MinimumSize = new Size(S(92), S(28)), Margin = new Padding(S(8), 0, 0, 0) };
        _cancel.Click += (_, _) => Close();

        // The shield on the button tells that Windows asks for administrator approval when it is clicked (it
        // needs the system look of the button, and a little more room).
        _primary = new Button
        {
            Text = action,
            AutoSize = true,
            MinimumSize = new Size(S(_asksForApproval ? 112 : 92), S(28)),
            Margin = new Padding(0),
            FlatStyle = _asksForApproval ? FlatStyle.System : FlatStyle.Standard,
        };
        _primary.HandleCreated += (_, _) => UpdateShield();
        _primary.Click += OnPrimaryClick;
        buttons.Controls.Add(_cancel);
        buttons.Controls.Add(_primary);
        layout.Controls.Add(buttons);
        AcceptButton = _primary;
        CancelButton = _cancel;

        ResumeLayout(performLayout: true);
    }

    /// <summary>
    /// 0 after a successful install or removal; 1602 when the window was closed without one (or the administrator
    /// prompt was answered with No), 1603 when the last try failed (as for setup programs in general).
    /// </summary>
    public int ExitCode { get; private set; } = ExitCodes.Cancelled;

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        // Half-copied files and half-written entries must not be left behind.
        if (_busy)
        {
            e.Cancel = true;
        }

        base.OnFormClosing(e);
    }

    protected override void WndProc(ref Message m)
    {
        // Status texts, log lines and errors of the administrator part (it runs as another process).
        if (m.Msg == NativeMethods.WmCopyData && AdminPart.Receive(m.LParam))
        {
            m.Result = new IntPtr(1);
            return;
        }

        base.WndProc(ref m);
    }

    private static Icon? TryGetIcon()
    {
        try
        {
            return Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    /// <summary>
    /// The display scaling (1.5 at 150 %). Not <see cref="Control.DeviceDpi"/>: on .NET Framework that stays 96 unless
    /// high-DPI mode is switched on in app.config, while the fonts do follow the system DPI.
    /// </summary>
    private static float SystemScale()
    {
        using Graphics screen = Graphics.FromHwnd(IntPtr.Zero);
        return Math.Max(1f, screen.DpiX / 96f);
    }

    private int S(int pixels) => (int)Math.Round(pixels * _scale);

    private CheckBox Choice(TableLayoutPanel layout, string text, bool isChecked, bool visible)
    {
        var box = new CheckBox { Text = text, Checked = isChecked, AutoSize = true, Visible = visible, Margin = new Padding(0, S(2), 0, S(2)) };
        layout.Controls.Add(box);
        return box;
    }

    private (string Heading, string Body, string Action) Texts()
    {
        string approval = _asksForApproval ? " Windows asks for administrator approval for this." : "";
        if (_uninstall)
        {
            // Only a signed release was trusted (its entry in Settings > Apps names the certificate).
            string what = Installer.IsTrustedRelease
                ? "the program, its Start menu shortcut and the trust in its signature"
                : "the program and its Start menu shortcut";
            return (
                $"Remove {Product.DisplayName}",
                $"This removes the keyboard from this PC for everyone: {what}. For you, it also removes the desktop shortcut and the start-up entry.{approval}",
                "Remove");
        }

        Version version = Product.Version;
        string dir = Product.InstallDir;
        string why = Installer.IsSigned ? ", so that it can also type into windows that run as administrator" : "";
        string trust = Installer.IsSigned
            ? "\n\nSetup also tells Windows to trust this version's own signature. That signature was made for this version only; "
                + "setup removes the trust again when you update or remove the keyboard."
            : "\n\nThis is a test build without a signature: the keyboard cannot type into windows that run as administrator.";
        string kept = "Your settings and learned words are kept.";
        bool forYouOnly = _installed?.ForThisUserOnly == true;
        return _installed?.Version switch
        {
            null when _installed is null => (
                $"Install {Product.DisplayName}",
                $"{Product.Description} for Windows, version {version.ToString(3)}.\n\nSetup installs it for everyone on this PC, into {dir}{why}.{approval}{trust}",
                "Install"),
            var old when forYouOnly => (
                $"Update {Product.DisplayName}",
                $"{(old is null ? "The keyboard" : $"Version {old.ToString(3)}")} is installed for you only. Setup installs version {version.ToString(3)} "
                + $"for everyone on this PC instead, into {dir}{why}, and removes the copy that was installed for you. {kept}{approval}{trust}",
                "Update"),
            null => (
                $"Update {Product.DisplayName}",
                $"Setup replaces the installed keyboard with version {version.ToString(3)}, for everyone on this PC. {kept}{approval}{trust}",
                "Update"),
            Version old when old < version => (
                $"Update {Product.DisplayName}",
                $"Version {old.ToString(3)} is installed. Setup replaces it with version {version.ToString(3)}, for everyone on this PC. {kept}{approval}{trust}",
                "Update"),
            Version old when old == version => (
                $"Reinstall {Product.DisplayName}",
                $"Version {old.ToString(3)} is already installed. Setup installs it again. {kept}{approval}{trust}",
                "Reinstall"),
            Version old => (
                "Install an older version",
                $"Version {old.ToString(3)} is installed, which is newer than this setup (version {version.ToString(3)}). Setup replaces it with the older version. {kept}{approval}{trust}",
                "Install"),
        };
    }

    private async void OnPrimaryClick(object? sender, EventArgs e)
    {
        if (_finished)
        {
            Close();
            return;
        }

        SetBusy(true);
        IProgress<(string Status, int Percent)> progress = new Progress<(string Status, int Percent)>(p =>
        {
            _status.Text = p.Status;
            if (p.Percent < 0)
            {
                // Nothing to count while Windows asks for approval and the administrator part starts.
                _progress.Style = ProgressBarStyle.Marquee;
            }
            else
            {
                _progress.Style = ProgressBarStyle.Blocks;
                _progress.Value = Math.Max(_progress.Minimum, Math.Min(_progress.Maximum, p.Percent));
            }
        });

        var options = new InstallOptions
        {
            StartWithWindows = _startWithWindows.Checked,
            DesktopShortcut = _desktopShortcut.Checked,
            OpenWhenDone = _openWhenDone.Checked,
        };
        bool removeUserData = _removeUserData.Checked;

        // Read here, on the window's own thread.
        IntPtr window = Handle;
        void Report(string status, int percent) => progress.Report((status, percent));

        try
        {
            if (_uninstall)
            {
                await Task.Run(() => Installer.Uninstall(removeUserData, Report, window, quiet: false));
                _status.Text = $"Done. {Product.DisplayName} has been removed.";
            }
            else
            {
                await Task.Run(() => Installer.Install(options, Report, window, quiet: false));
                _status.Text = $"Done. {Product.DisplayName} is installed: you find it in the Start menu.";
                if (options.OpenWhenDone)
                {
                    try
                    {
                        Installer.Launch();
                        _status.Text += " It is starting now.";
                    }
                    catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or FileNotFoundException)
                    {
                        Log.Write("Could not start the keyboard: " + ex.Message);
                        _status.Text += $" It could not be started ({ex.Message}); start it from the Start menu.";
                    }
                }
            }

            _finished = true;
            ExitCode = ExitCodes.Success;
            _primary.Text = "Close";
            _cancel.Visible = false;
        }
        catch (Exception ex)
        {
            Log.Write("Failed: " + ex);
            ExitCode = ex is SetupException setup ? setup.ExitCode : ExitCodes.Failure;
            _status.ForeColor = Color.Firebrick;
            _status.Text = ex is SetupException ? ex.Message : $"Something went wrong: {ex.Message} (details in {Log.FilePath})";
            _primary.Text = "Try again";
        }
        finally
        {
            SetBusy(false);
            UpdateShield();
        }
    }

    /// <summary>The administrator shield on the primary button while clicking it makes Windows ask.</summary>
    private void UpdateShield()
    {
        if (_asksForApproval && _primary.IsHandleCreated)
        {
            NativeMethods.SetButtonShield(_primary.Handle, !_finished);
        }
    }

    private void SetBusy(bool busy)
    {
        _busy = busy;
        _primary.Enabled = !busy;
        _cancel.Enabled = !busy;
        foreach (CheckBox box in new[] { _startWithWindows, _desktopShortcut, _openWhenDone, _removeUserData })
        {
            box.Enabled = !busy && !_finished;
        }

        if (busy)
        {
            _status.ForeColor = SystemColors.ControlText;
            _progress.Style = ProgressBarStyle.Blocks;
            _progress.Value = 0;
            _progress.Visible = true;
        }
        else
        {
            _progress.Visible = false;
        }

        UseWaitCursor = busy;
    }
}
