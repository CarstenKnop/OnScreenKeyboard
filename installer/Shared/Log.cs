using System;
using System.Globalization;
using System.IO;
using System.Text;

namespace OnScreenKeyboard.Setup;

/// <summary>
/// A short record of what setup did, for when something goes wrong: %TEMP%\OnScreenKeyboard-Setup.log (in a
/// test run, in the test folder). The administrator part writes no file of its own: its lines go to setup's
/// window (<see cref="AdminPart"/>), and setup writes them into its log.
/// </summary>
internal static class Log
{
    private const string FileName = "OnScreenKeyboard-Setup.log";
    private static readonly object Gate = new();
    private static readonly Encoding Utf8 = new UTF8Encoding(false);
    private static Action<string>? s_sink;

    /// <summary>The log file; null when lines do not go to a file (the administrator part).</summary>
    public static string? FilePath { get; private set; }

    /// <summary>Writes the lines to the log file. The part that runs with the user's own rights only (it uses the user's temp folder).</summary>
    /// <remarks>
    /// The lines go only into a plain file of that name: never through a link (a symbolic link, a junction's
    /// reparse point or a hard link) that a program could have put there. When setup was started as administrator,
    /// this part writes with administrator rights, and such a link could point at any file of the PC.
    /// </remarks>
    public static void ToFile()
    {
        Product.ThrowIfAdministratorPart("the temp folder");
        string path = Path.Combine(Product.TestRoot ?? Path.GetTempPath(), FileName);
        FilePath = path;
        s_sink = line => NativeMethods.AppendToPlainFile(path, Utf8.GetBytes(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) + "  " + line + Environment.NewLine));
    }

    /// <summary>Sends the lines somewhere else, or nowhere (null).</summary>
    public static void To(Action<string>? sink)
    {
        FilePath = null;
        s_sink = sink;
    }

    public static void Write(string message)
    {
        try
        {
            lock (Gate)
            {
                s_sink?.Invoke(message);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The log must never stop setup.
        }
    }
}
