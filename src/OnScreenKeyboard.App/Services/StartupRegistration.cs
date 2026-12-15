using Microsoft.Win32;

namespace OnScreenKeyboard.App.Services;

/// <summary>
/// "Start with Windows" for the current user: an entry under the user's Run key that starts the
/// keyboard hidden in the tray at sign-in. Nothing is written unless the user switches it on.
/// </summary>
/// <remarks>
/// <para>
/// Task Manager (Startup apps) and Settings (Apps &gt; Startup) switch an entry off without
/// removing it: they write a value with the same name under StartupApproved\Run whose first byte
/// is odd. Explorer then skips the entry, so the keyboard treats it as off too, and switching it
/// on here removes that mark again.
/// </para>
/// <para>
/// Explorer starts the entries of the Run key through the shell, so the signed copy under
/// C:\Program Files keeps its UI access when it starts from this entry (a program started any other
/// way than through the shell cannot get it; see app.uiaccess.manifest). Setup writes the same value
/// for the copy it installs. The entry names the program that switched it on: switched on from a
/// development build, it starts that build instead.
/// </para>
/// </remarks>
internal static class StartupRegistration
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ApprovedKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";
    private const string ValueName = "OnScreenKeyboard";

    /// <summary>Test mode: the value the switch shows, kept in memory; null when the registry is used.</summary>
    private static bool? s_testValue;

    public static bool IsEnabled
    {
        get
        {
            if (s_testValue is { } test)
            {
                return test;
            }

            try
            {
                using RegistryKey? key = Registry.CurrentUser.OpenSubKey(RunKey);
                if (key?.GetValue(ValueName) is not string)
                {
                    return false;
                }

                using RegistryKey? approved = Registry.CurrentUser.OpenSubKey(ApprovedKey);
                return approved?.GetValue(ValueName) is not byte[] { Length: > 0 } state || (state[0] & 1) == 0;
            }
            catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or System.IO.IOException)
            {
                return false;
            }
        }
    }

    /// <summary>
    /// Test mode (--test-mode): the switch then only changes a value in memory, so a test that taps
    /// the settings page never adds a test build to the user's startup apps.
    /// </summary>
    public static void UseTestValue() => s_testValue = false;

    /// <summary>Adds or removes the entry. Returns false when the registry could not be changed.</summary>
    public static bool Set(bool enabled)
    {
        if (s_testValue is not null)
        {
            s_testValue = enabled;
            return true;
        }

        try
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(RunKey, writable: true);
            if (key is null)
            {
                return false;
            }

            if (enabled)
            {
                string? exe = Environment.ProcessPath;
                if (string.IsNullOrEmpty(exe))
                {
                    return false;
                }

                key.SetValue(ValueName, $"\"{exe}\" --hidden", RegistryValueKind.String);
            }
            else
            {
                key.DeleteValue(ValueName, throwOnMissingValue: false);
            }

            // No mark means "enabled"; a mark Task Manager left would keep the new entry switched off.
            using RegistryKey? approved = Registry.CurrentUser.OpenSubKey(ApprovedKey, writable: true);
            approved?.DeleteValue(ValueName, throwOnMissingValue: false);
            return true;
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or System.IO.IOException)
        {
            return false;
        }
    }
}
