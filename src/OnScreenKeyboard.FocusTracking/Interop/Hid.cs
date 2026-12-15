using System.Runtime.InteropServices;

namespace OnScreenKeyboard.FocusTracking.Interop;

/// <summary>HIDP_CAPS from hidpi.h (64 bytes).</summary>
[StructLayout(LayoutKind.Explicit, Size = 64)]
internal struct HIDP_CAPS
{
    [FieldOffset(0)] public ushort Usage;
    [FieldOffset(2)] public ushort UsagePage;
    [FieldOffset(4)] public ushort InputReportByteLength;
    [FieldOffset(44)] public ushort NumberLinkCollectionNodes;
    [FieldOffset(46)] public ushort NumberInputButtonCaps;
    [FieldOffset(48)] public ushort NumberInputValueCaps;
}

/// <summary>HIDP_BUTTON_CAPS from hidpi.h (72 bytes); the trailing union is exposed as its Range member.</summary>
[StructLayout(LayoutKind.Explicit, Size = 72)]
internal struct HIDP_BUTTON_CAPS
{
    [FieldOffset(0)] public ushort UsagePage;
    [FieldOffset(2)] public byte ReportID;
    [FieldOffset(6)] public ushort LinkCollection;
    [FieldOffset(12)] public byte IsRange;

    /// <summary>Range.UsageMin, or NotRange.Usage when <see cref="IsRange"/> is 0.</summary>
    [FieldOffset(56)] public ushort UsageMin;

    /// <summary>Range.UsageMax; only meaningful when <see cref="IsRange"/> is not 0.</summary>
    [FieldOffset(58)] public ushort UsageMax;

    public readonly bool Covers(ushort usage) =>
        IsRange != 0 ? usage >= UsageMin && usage <= UsageMax : usage == UsageMin;
}

/// <summary>HIDP_VALUE_CAPS from hidpi.h (72 bytes); the trailing union is exposed as its Range member.</summary>
[StructLayout(LayoutKind.Explicit, Size = 72)]
internal struct HIDP_VALUE_CAPS
{
    [FieldOffset(0)] public ushort UsagePage;
    [FieldOffset(2)] public byte ReportID;
    [FieldOffset(6)] public ushort LinkCollection;
    [FieldOffset(12)] public byte IsRange;
    [FieldOffset(18)] public ushort BitSize;
    [FieldOffset(40)] public int LogicalMin;
    [FieldOffset(44)] public int LogicalMax;

    /// <summary>Range.UsageMin, or NotRange.Usage when <see cref="IsRange"/> is 0.</summary>
    [FieldOffset(56)] public ushort UsageMin;

    /// <summary>Range.UsageMax; only meaningful when <see cref="IsRange"/> is not 0.</summary>
    [FieldOffset(58)] public ushort UsageMax;

    public readonly bool Covers(ushort usage) =>
        IsRange != 0 ? usage >= UsageMin && usage <= UsageMax : usage == UsageMin;
}

/// <summary>The HID parser entry points of hid.dll (user-mode HidP_ functions) and the usages this library reads.</summary>
internal static unsafe partial class Hid
{
    private const string Lib = "hid.dll";

    internal const int HidP_Input = 0;
    internal const int HIDP_STATUS_SUCCESS = 0x00110000;

    internal const ushort PageGenericDesktop = 0x01;
    internal const ushort PageDigitizer = 0x0D;

    internal const ushort UsagePen = 0x02;
    internal const ushort UsageTouchScreen = 0x04;

    internal const ushort UsageX = 0x30;
    internal const ushort UsageY = 0x31;
    internal const ushort UsageTipSwitch = 0x42;
    internal const ushort UsageEraser = 0x45;
    internal const ushort UsageConfidence = 0x47;
    internal const ushort UsageContactId = 0x51;
    internal const ushort UsageContactCount = 0x54;

    [LibraryImport(Lib)]
    internal static partial int HidP_GetCaps(void* preparsedData, out HIDP_CAPS caps);

    [LibraryImport(Lib)]
    internal static partial int HidP_GetButtonCaps(int reportType, HIDP_BUTTON_CAPS* buttonCaps, ref ushort length, void* preparsedData);

    [LibraryImport(Lib)]
    internal static partial int HidP_GetValueCaps(int reportType, HIDP_VALUE_CAPS* valueCaps, ref ushort length, void* preparsedData);

    [LibraryImport(Lib)]
    internal static partial int HidP_GetUsageValue(
        int reportType, ushort usagePage, ushort linkCollection, ushort usage, out uint value,
        void* preparsedData, byte* report, uint reportLength);

    [LibraryImport(Lib)]
    internal static partial int HidP_GetUsages(
        int reportType, ushort usagePage, ushort linkCollection, ushort* usageList, ref uint usageLength,
        void* preparsedData, byte* report, uint reportLength);
}
