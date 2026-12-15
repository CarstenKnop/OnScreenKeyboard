using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;

namespace OnScreenKeyboard.Setup;

/// <summary>Folder and file steps with the retries setup needs, and the path helpers it shares.</summary>
internal static class Files
{
    /// <summary>
    /// Deletes a folder and everything in it, retrying for a few seconds while files are still in use. Files
    /// named in <paramref name="keep"/> (full paths) stay, and so do the folders that hold them.
    /// </summary>
    /// <remarks>
    /// Links in the folder (junctions, symbolic links) are deleted themselves, never followed: what they point
    /// to stays untouched, however the folder came to hold them.
    /// </remarks>
    /// <param name="folder">The folder.</param>
    /// <param name="keep">Files that stay (full paths); null for none.</param>
    /// <param name="attempts">How often to try (300 ms apart) before giving up.</param>
    public static void DeleteDirectory(string folder, ICollection<string>? keep = null, int attempts = 15)
    {
        for (int attempt = 1; ; attempt++)
        {
            try
            {
                var info = new DirectoryInfo(folder);
                if (info.Exists)
                {
                    DeleteTree(info, keep);
                }

                return;
            }
            catch (Exception ex) when ((ex is IOException or UnauthorizedAccessException) && attempt < attempts)
            {
                Thread.Sleep(300);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Log.Write($"Could not delete {folder}: {ex}");
                throw new SetupException($"Could not remove {folder} ({ex.Message}) Close any program or window that uses it, then try again.", ExitCodes.Failure, ex);
            }
        }
    }

    public static void TryDeleteDirectory(string folder, ICollection<string>? keep = null, int attempts = 15)
    {
        try
        {
            DeleteDirectory(folder, keep, attempts);
        }
        catch (SetupException)
        {
            // A leftover that does no harm; the next setup or removal tries again.
        }
    }

    public static void TryDeleteFile(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Write($"Could not delete {path}: {ex.Message}");
        }
    }

    /// <summary>Renames a folder, retrying for a few seconds while files in it are still in use.</summary>
    public static void MoveDirectory(string from, string to)
    {
        for (int attempt = 1; ; attempt++)
        {
            try
            {
                Directory.Move(from, to);
                return;
            }
            catch (Exception ex) when ((ex is IOException or UnauthorizedAccessException) && attempt < 15)
            {
                Thread.Sleep(300);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Log.Write($"Could not move {from} to {to}: {ex}");
                throw new SetupException($"Could not replace the files in {from} ({ex.Message}) Close any program or window that uses them, then try again.", ExitCodes.Failure, ex);
            }
        }
    }

    /// <summary>Renames a folder; false when that failed (logged).</summary>
    public static bool TryMoveDirectory(string from, string to)
    {
        try
        {
            MoveDirectory(from, to);
            return true;
        }
        catch (SetupException)
        {
            // Logged; the error that brought us here is the one the user sees.
            return false;
        }
    }

    /// <summary>The files and folders still in <paramref name="folder"/>, deepest first and the folder itself last (empty when it is gone).</summary>
    public static List<string> Leftovers(string folder)
    {
        var left = new List<string>();
        var info = new DirectoryInfo(folder);
        if (info.Exists)
        {
            try
            {
                CollectLeftovers(info, left);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Log.Write($"Could not list what is left in {folder}: {ex.Message}");
            }

            left.Add(info.FullName);
        }

        return left;
    }

    public static long DirectorySize(string folder)
    {
        try
        {
            return new DirectoryInfo(folder).EnumerateFiles("*", SearchOption.AllDirectories).Sum(file => file.Length);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return 0;
        }
    }

    /// <summary>True when <paramref name="path"/> is a file or folder inside <paramref name="folder"/>.</summary>
    public static bool IsInside(string? path, string folder)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        try
        {
            return Path.GetFullPath(path).StartsWith(Path.GetFullPath(folder).TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }
    }

    /// <summary>True when both name the same file or folder (as written: no links are resolved).</summary>
    public static bool SamePath(string? a, string? b)
    {
        if (string.IsNullOrWhiteSpace(a) || string.IsNullOrWhiteSpace(b))
        {
            return false;
        }

        try
        {
            return string.Equals(Path.GetFullPath(a).TrimEnd('\\'), Path.GetFullPath(b).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }
    }

    public static string Quote(string text) => "\"" + text + "\"";

    /// <summary>The program of a command line such as <c>"C:\...\OnScreenKeyboard.exe" --hidden</c>.</summary>
    public static string? ProgramOf(string? commandLine)
    {
        string text = (commandLine ?? "").Trim();
        if (text.StartsWith("\"", StringComparison.Ordinal))
        {
            int end = text.IndexOf('"', 1);
            return end > 1 ? text.Substring(1, end - 1) : null;
        }

        int space = text.IndexOf(' ');
        return space > 0 ? text.Substring(0, space) : (text.Length > 0 ? text : null);
    }

    /// <summary>Deletes what is in <paramref name="folder"/> and then the folder; returns false when a kept file holds it.</summary>
    private static bool DeleteTree(DirectoryInfo folder, ICollection<string>? keep)
    {
        // What the folder is now, not what it was when its parent was listed: a folder can be replaced by a link
        // in between, and a link is never followed (with administrator rights it could lead anywhere).
        folder.Refresh();
        if ((folder.Attributes & FileAttributes.ReparsePoint) != 0)
        {
            // A link: only the link goes.
            folder.Delete();
            return true;
        }

        bool kept = false;
        foreach (FileSystemInfo entry in folder.EnumerateFileSystemInfos())
        {
            if (entry is DirectoryInfo child)
            {
                kept |= !DeleteTree(child, keep);
                continue;
            }

            if (keep is not null && keep.Contains(entry.FullName))
            {
                kept = true;
                continue;
            }

            if ((entry.Attributes & FileAttributes.ReadOnly) != 0)
            {
                entry.Attributes &= ~FileAttributes.ReadOnly;
            }

            entry.Delete();
        }

        if (!kept)
        {
            folder.Delete();
        }

        return !kept;
    }

    private static void CollectLeftovers(DirectoryInfo folder, List<string> left)
    {
        foreach (FileSystemInfo entry in folder.EnumerateFileSystemInfos())
        {
            if (entry is DirectoryInfo child && (child.Attributes & FileAttributes.ReparsePoint) == 0)
            {
                CollectLeftovers(child, left);
            }

            left.Add(entry.FullName);
        }
    }
}
