using System;
using System.IO;

namespace OnScreenKeyboard.Setup;

/// <summary>Names and places shared by setup, the uninstaller and the keyboard itself.</summary>
/// <remarks>
/// Two kinds of places: the machine-wide ones (the program folder under C:\Program Files, the Start menu
/// shortcut for everyone), which setup's administrator part writes, and the user's own ones (desktop,
/// %APPDATA%, the copy version 0.1 installed for the user only), which only the part that runs with the
/// user's own rights may use: the administrator part can run as another account (a standard user types an
/// administrator's password), so "the user's own" would be that account's. <see cref="AdministratorPart"/>
/// makes the user's places throw, so a slip shows at once instead of quietly changing the wrong account.
/// </remarks>
internal static class Product
{
    /// <summary>The name people see: Start menu, Settings &gt; Apps, setup's window.</summary>
    public const string DisplayName = "On-Screen Keyboard";

    public const string Description = "Touch keyboard and mouse pad";

    /// <summary>Folder name, Settings &gt; Apps entry and "Start with Windows" value. The keyboard's own setting uses the same value name.</summary>
    public const string Id = "OnScreenKeyboard";

    public const string ExeName = "OnScreenKeyboard.exe";
    public const string UninstallerName = "Uninstall.exe";

    /// <summary>The keyboard's hidden window and the message that asks it to close (App.cs in the keyboard).</summary>
    public const string MessageWindowTitle = "OnScreenKeyboard.Messages";
    public const string ExitMessageName = "OnScreenKeyboard.Exit";

    /// <summary>
    /// The subject of the one-time certificate every signed release carries (tools/ReleaseSigner). Setup trusts
    /// only a certificate with exactly this subject, and removes only such certificates again.
    /// </summary>
    public const string CertificateSubject = "CN=On-Screen Keyboard (self-signed on this PC)";

    /// <summary>
    /// The entry in Settings &gt; Apps: under HKEY_LOCAL_MACHINE (64-bit view) for the install for everyone,
    /// under HKEY_CURRENT_USER for the copy version 0.1 installed for the user only.
    /// </summary>
    public const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\" + Id;

    /// <summary>The value of the entry in Settings &gt; Apps that names the certificate this install added to the trusted roots.</summary>
    public const string CertificateValue = "CertificateThumbprint";

    public const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    public const string StartupApprovedKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";

    /// <summary>
    /// For tests only (the /test-root option): every file goes below this folder, the registry values go to
    /// files there (machine.txt, user.txt), the certificate store is only written down in machine.txt, nothing
    /// asks for administrator rights and the keyboard is never started. A test run changes nothing else on the PC.
    /// </summary>
    public static string? TestRoot { get; set; }

    /// <summary>
    /// True in setup's administrator part (<c>/elevated</c>): the user's own places are off limits (see the
    /// remarks of this class).
    /// </summary>
    public static bool AdministratorPart { get; set; }

    /// <summary>
    /// The program folder for everyone, C:\Program Files\OnScreenKeyboard. Windows lets the keyboard type into
    /// windows that run as administrator only when it starts from below C:\Program Files (and is signed by a
    /// trusted certificate); only administrators can change that folder.
    /// </summary>
    public static string InstallDir =>
        TestRoot is { } root
            ? Path.Combine(root, "Program Files", Id)
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), Id);

    /// <summary>The Start menu shortcut for everyone, in the all-users Start menu (C:\ProgramData\Microsoft\Windows\Start Menu\Programs).</summary>
    public static string CommonStartMenuShortcut =>
        Path.Combine(TestRoot is { } root ? Path.Combine(root, "Common Start Menu") : Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms), DisplayName + ".lnk");

    /// <summary>Where the keyboard keeps its settings, learned words and error log (%APPDATA%\OnScreenKeyboard). The user's own.</summary>
    public static string DataDir => Path.Combine(UserFolder("AppData", Environment.SpecialFolder.ApplicationData), Id);

    /// <summary>The user's desktop shortcut (the "Put a shortcut on the desktop" choice). The user's own.</summary>
    public static string DesktopShortcut => Path.Combine(UserFolder("Desktop", Environment.SpecialFolder.DesktopDirectory), DisplayName + ".lnk");

    /// <summary>
    /// The folder version 0.1 installed into for the user only, %LOCALAPPDATA%\Programs\OnScreenKeyboard. Setup
    /// removes that copy after it has installed for everyone. The user's own.
    /// </summary>
    public static string LegacyInstallDir => Path.Combine(UserFolder(null, Environment.SpecialFolder.LocalApplicationData), "Programs", Id);

    /// <summary>The Start menu shortcut of version 0.1, in the user's own Start menu.</summary>
    public static string LegacyStartMenuShortcut => Path.Combine(UserFolder("Start Menu", Environment.SpecialFolder.Programs), DisplayName + ".lnk");

    public static string Exe => Path.Combine(InstallDir, ExeName);

    public static string LegacyExe => Path.Combine(LegacyInstallDir, ExeName);

    /// <summary>The version of the keyboard this setup carries (setup is built with the same version number).</summary>
    public static Version Version
    {
        get
        {
            Version? version = typeof(Product).Assembly.GetName().Version;
            return version is null ? new Version(0, 0, 0) : new Version(version.Major, version.Minor, Math.Max(0, version.Build));
        }
    }

    /// <summary>Throws in the administrator part, which must not touch anything of the user's own.</summary>
    public static void ThrowIfAdministratorPart(string what)
    {
        if (AdministratorPart)
        {
            throw new InvalidOperationException($"The administrator part of setup must not use {what}: it may run as another account.");
        }
    }

    /// <summary>A folder of the user's own: below the test folder in a test run (directly in it when <paramref name="testName"/> is null).</summary>
    private static string UserFolder(string? testName, Environment.SpecialFolder folder)
    {
        ThrowIfAdministratorPart("the user's own folders");
        if (TestRoot is { } root)
        {
            return testName is null ? root : Path.Combine(root, testName);
        }

        return Environment.GetFolderPath(folder);
    }
}
