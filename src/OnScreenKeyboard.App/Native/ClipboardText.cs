using System.Runtime.InteropServices;
using OnScreenKeyboard.Core.Clipboard;
using static OnScreenKeyboard.App.Native.NativeMethods;

namespace OnScreenKeyboard.App.Native;

/// <summary>What <see cref="ClipboardText.Read"/> found.</summary>
internal enum ClipboardRead
{
    /// <summary>The clipboard holds text, and it may be remembered.</summary>
    Text,

    /// <summary>The clipboard holds no text (a picture, files, nothing), or text too long to remember.</summary>
    NoText,

    /// <summary>The program that copied asked others not to keep it: a password manager, typically.</summary>
    Private,

    /// <summary>Another program has the clipboard open: try again in a moment.</summary>
    Busy,
}

/// <summary>
/// Reads and writes the clipboard's plain text straight through Win32 (WPF's clipboard goes through OLE, which
/// throws while another program holds the clipboard).
/// </summary>
internal static class ClipboardText
{
    // Password managers put one of these on the clipboard with a password; Windows' own clipboard history and
    // other clipboard tools then leave it alone.
    private static readonly uint ExcludeFormat = RegisterClipboardFormat("ExcludeClipboardContentFromMonitorProcessing");
    private static readonly uint ViewerIgnoreFormat = RegisterClipboardFormat("Clipboard Viewer Ignore");
    private static readonly uint HistoryFormat = RegisterClipboardFormat("CanIncludeInClipboardHistory");

    /// <summary>Reads the text on the clipboard, unless the program that copied it asked for it not to be kept.</summary>
    public static ClipboardRead Read(nint owner, out string? text)
    {
        text = null;
        if (!IsClipboardFormatAvailable(CF_UNICODETEXT))
        {
            return ClipboardRead.NoText;
        }

        if ((ExcludeFormat != 0 && IsClipboardFormatAvailable(ExcludeFormat))
            || (ViewerIgnoreFormat != 0 && IsClipboardFormatAvailable(ViewerIgnoreFormat)))
        {
            return ClipboardRead.Private;
        }

        if (!OpenClipboard(owner))
        {
            return ClipboardRead.Busy;
        }

        try
        {
            // "CanIncludeInClipboardHistory" holds a number: 0 asks that the text is not kept in any history.
            if (HistoryFormat != 0 && IsClipboardFormatAvailable(HistoryFormat) && ReadNumber(GetClipboardData(HistoryFormat)) == 0)
            {
                return ClipboardRead.Private;
            }

            nint data = GetClipboardData(CF_UNICODETEXT);
            nuint bytes = data == 0 ? 0 : GlobalSize(data);
            if (bytes < 2 || bytes / 2 > (nuint)ClipboardHistory.MaxLength + 1)
            {
                return ClipboardRead.NoText;
            }

            nint memory = GlobalLock(data);
            if (memory == 0)
            {
                return ClipboardRead.NoText;
            }

            try
            {
                string raw = Marshal.PtrToStringUni(memory, (int)(bytes / 2));
                int end = raw.IndexOf('\0', StringComparison.Ordinal);
                text = end >= 0 ? raw[..end] : raw;
                return ClipboardRead.Text;
            }
            finally
            {
                GlobalUnlock(data);
            }
        }
        finally
        {
            CloseClipboard();
        }
    }

    /// <summary>Puts plain text on the clipboard. Returns false when another program held the clipboard all the time.</summary>
    public static bool Set(nint owner, string text)
    {
        bool open = false;
        for (int attempt = 0; attempt < 10 && !(open = OpenClipboard(owner)); attempt++)
        {
            Thread.Sleep(15);
        }

        if (!open)
        {
            return false;
        }

        try
        {
            if (!EmptyClipboard())
            {
                return false;
            }

            nint memory = GlobalAlloc(GMEM_MOVEABLE, (nuint)((text.Length + 1) * 2));
            if (memory == 0)
            {
                return false;
            }

            nint target = GlobalLock(memory);
            if (target == 0)
            {
                GlobalFree(memory);
                return false;
            }

            Marshal.Copy(text.ToCharArray(), 0, target, text.Length);
            Marshal.WriteInt16(target, text.Length * 2, 0);
            GlobalUnlock(memory);

            // Once Windows has it, the memory is the clipboard's; only a refused handover leaves it ours to free.
            if (SetClipboardData(CF_UNICODETEXT, memory) == 0)
            {
                GlobalFree(memory);
                return false;
            }

            return true;
        }
        finally
        {
            CloseClipboard();
        }
    }

    private static int? ReadNumber(nint data)
    {
        if (data == 0 || GlobalSize(data) < 4)
        {
            return null;
        }

        nint memory = GlobalLock(data);
        if (memory == 0)
        {
            return null;
        }

        try
        {
            return Marshal.ReadInt32(memory);
        }
        finally
        {
            GlobalUnlock(data);
        }
    }
}
