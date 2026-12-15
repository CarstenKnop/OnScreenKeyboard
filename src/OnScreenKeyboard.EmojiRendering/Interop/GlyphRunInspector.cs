using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace OnScreenKeyboard.EmojiRendering.Interop;

/// <summary>
/// A native-callable <c>IDWriteTextRenderer</c> that draws nothing: it only records which glyphs a text
/// layout would draw. This is how the renderer learns whether the font really has a glyph for an emoji.
/// </summary>
/// <remarks>
/// <para>
/// The COM object is a process-lifetime singleton without state: one block of native memory holding the
/// vtable followed by the object itself (a single vtable pointer). <c>AddRef</c> and <c>Release</c> do no
/// counting, which is valid for an object that is never destroyed. The result of an inspection lives in a
/// <see cref="Summary"/> on the caller's stack and reaches the callbacks through DirectWrite's
/// <c>clientDrawingContext</c> argument, so any number of threads can inspect layouts at the same time.
/// </para>
/// <para>
/// Slot order from <c>dwrite.h</c> (Windows SDK 10.0.26100.0): <c>IUnknown</c> 0-2,
/// <c>IDWritePixelSnapping</c> 3-5 (IsPixelSnappingDisabled, GetCurrentTransform, GetPixelsPerDip),
/// <c>IDWriteTextRenderer</c> 6-9 (DrawGlyphRun, DrawUnderline, DrawStrikethrough, DrawInlineObject).
/// </para>
/// </remarks>
internal static unsafe class GlyphRunInspector
{
    private const int VtableSlotCount = 10;
    private const int Ok = 0; // S_OK

    private static readonly Guid PixelSnappingId = new("eaf3a2da-ecf4-4d24-b644-b34f6842024b");
    private static readonly Guid TextRendererId = new("ef8a8135-5cc6-45fe-8825-c5a0724eb819");

    private static readonly nint Instance = CreateInstance();

    /// <summary>What a text layout draws, reduced to the facts <see cref="ColorEmojiRenderer.IsSingleGlyph"/> needs.</summary>
    public struct Summary
    {
        /// <summary>Total number of glyphs in all glyph runs.</summary>
        public int GlyphCount;

        /// <summary>At least one glyph is glyph index 0, the font's "missing glyph" box.</summary>
        public bool HasMissingGlyph;

        /// <summary>
        /// At least one glyph run has no glyphs: DirectWrite dropped characters the font could not combine
        /// with their neighbours (seen for the tag characters of a subdivision flag the font lacks).
        /// </summary>
        public bool HasEmptyRun;
    }

    /// <summary>Runs the layout's drawing pass through the inspector and returns what it saw.</summary>
    public static Summary Inspect(nint layout)
    {
        Summary summary = default;
        DirectWrite.Draw(layout, &summary, Instance);
        return summary;
    }

    private static nint CreateInstance()
    {
        // One allocation that lives as long as this type: [0..9] is the vtable, [10] is the COM object,
        // whose only field is the pointer to its vtable.
        void** memory = (void**)RuntimeHelpers.AllocateTypeAssociatedMemory(
            typeof(GlyphRunInspector), sizeof(void*) * (VtableSlotCount + 1));

        memory[0] = (delegate* unmanaged[Stdcall, MemberFunction]<nint, Guid*, nint*, int>)&QueryInterface;
        memory[1] = (delegate* unmanaged[Stdcall, MemberFunction]<nint, uint>)&AddRefOrRelease;
        memory[2] = (delegate* unmanaged[Stdcall, MemberFunction]<nint, uint>)&AddRefOrRelease;
        memory[3] = (delegate* unmanaged[Stdcall, MemberFunction]<nint, void*, int*, int>)&IsPixelSnappingDisabled;
        memory[4] = (delegate* unmanaged[Stdcall, MemberFunction]<nint, void*, float*, int>)&GetCurrentTransform;
        memory[5] = (delegate* unmanaged[Stdcall, MemberFunction]<nint, void*, float*, int>)&GetPixelsPerDip;
        memory[6] = (delegate* unmanaged[Stdcall, MemberFunction]<nint, void*, float, float, int, DirectWrite.GlyphRun*, void*, nint, int>)&DrawGlyphRun;
        memory[7] = (delegate* unmanaged[Stdcall, MemberFunction]<nint, void*, float, float, void*, nint, int>)&DrawDecoration;
        memory[8] = (delegate* unmanaged[Stdcall, MemberFunction]<nint, void*, float, float, void*, nint, int>)&DrawDecoration;
        memory[9] = (delegate* unmanaged[Stdcall, MemberFunction]<nint, void*, float, float, nint, int, int, nint, int>)&DrawInlineObject;
        memory[VtableSlotCount] = memory;
        return (nint)(&memory[VtableSlotCount]);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall), typeof(CallConvMemberFunction)])]
    private static int QueryInterface(nint self, Guid* interfaceId, nint* result)
    {
        if (*interfaceId == TextRendererId || *interfaceId == PixelSnappingId || *interfaceId == Com.IUnknownId)
        {
            *result = self;
            return Ok;
        }

        *result = 0;
        return Com.NoInterface;
    }

    /// <summary>Serves as both <c>AddRef</c> and <c>Release</c>: the singleton is never freed, the count stays 1.</summary>
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall), typeof(CallConvMemberFunction)])]
    private static uint AddRefOrRelease(nint self) => 1;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall), typeof(CallConvMemberFunction)])]
    private static int IsPixelSnappingDisabled(nint self, void* context, int* isDisabled)
    {
        *isDisabled = 1;
        return Ok;
    }

    /// <summary>Reports the identity transform (<c>DWRITE_MATRIX</c> is six floats: m11, m12, m21, m22, dx, dy).</summary>
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall), typeof(CallConvMemberFunction)])]
    private static int GetCurrentTransform(nint self, void* context, float* matrix)
    {
        matrix[0] = 1f;
        matrix[1] = 0f;
        matrix[2] = 0f;
        matrix[3] = 1f;
        matrix[4] = 0f;
        matrix[5] = 0f;
        return Ok;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall), typeof(CallConvMemberFunction)])]
    private static int GetPixelsPerDip(nint self, void* context, float* pixelsPerDip)
    {
        *pixelsPerDip = 1f;
        return Ok;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall), typeof(CallConvMemberFunction)])]
    private static int DrawGlyphRun(
        nint self,
        void* context,
        float baselineOriginX,
        float baselineOriginY,
        int measuringMode,
        DirectWrite.GlyphRun* glyphRun,
        void* glyphRunDescription,
        nint clientDrawingEffect)
    {
        Summary* summary = (Summary*)context;
        uint glyphCount = glyphRun->GlyphCount;
        if (glyphCount == 0)
        {
            summary->HasEmptyRun = true;
            return Ok;
        }

        summary->GlyphCount += (int)glyphCount;
        if (new ReadOnlySpan<ushort>(glyphRun->GlyphIndices, (int)glyphCount).Contains((ushort)0))
        {
            summary->HasMissingGlyph = true;
        }

        return Ok;
    }

    /// <summary>Serves as both <c>DrawUnderline</c> and <c>DrawStrikethrough</c>, which share a signature; neither matters here.</summary>
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall), typeof(CallConvMemberFunction)])]
    private static int DrawDecoration(nint self, void* context, float baselineOriginX, float baselineOriginY, void* decoration, nint clientDrawingEffect) => Ok;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall), typeof(CallConvMemberFunction)])]
    private static int DrawInlineObject(nint self, void* context, float originX, float originY, nint inlineObject, int isSideways, int isRightToLeft, nint clientDrawingEffect) => Ok;
}
