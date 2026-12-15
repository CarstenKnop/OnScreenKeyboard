using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;
using OnScreenKeyboard.EmojiRendering.Interop;

namespace OnScreenKeyboard.EmojiRendering;

/// <summary>
/// Draws emoji in colour with DirectWrite and Direct2D and returns them as plain pixel buffers.
/// </summary>
/// <remarks>
/// <para>
/// WPF's own text rendering draws colour fonts such as Segoe UI Emoji as black outlines. This class asks
/// Direct2D to draw the font's colour glyphs into an off-screen bitmap instead; the result can be shown
/// in WPF with <c>BitmapSource.Create(Width, Height, 96, 96, PixelFormats.Pbgra32, null, Pixels, Stride)</c>.
/// </para>
/// <para>
/// <b>Font.</b> Only the font family given to the constructor is used. Font fallback is switched off, so a
/// character the font does not have is drawn as the font's missing-glyph box and never borrowed from
/// another font.
/// </para>
/// <para>
/// <b>Threads.</b> An instance has no thread affinity: it needs no dispatcher, no message loop and no
/// particular COM apartment, and it may be created, used and disposed on different threads, including
/// thread-pool threads. Every member is thread-safe, but calls on one instance run one at a time (they
/// share one drawing surface behind a lock). To render in parallel, create one instance per thread;
/// instances are independent of each other.
/// </para>
/// <para>
/// <b>Speed.</b> The colour glyphs of Segoe UI Emoji on Windows 11 are layered drawings with gradients.
/// The first time an instance draws an emoji at a given pixel size, Direct2D turns its layers into
/// drawing resources, which takes about ten to twenty milliseconds at 64 pixels on a laptop processor
/// (measured on a Core i7-8550U); drawing an emoji the instance has drawn recently at the same size
/// reuses them and takes one to three milliseconds. The first render of an instance also starts Direct2D
/// and takes up to about a tenth of a second. <see cref="IsSingleGlyph"/> draws nothing and takes well
/// under a millisecond. An application that shows hundreds of emoji should therefore keep the bitmaps it
/// got and render new ones on a background thread rather than on its UI thread.
/// </para>
/// <para>
/// <b>Memory.</b> Direct2D keeps the drawing resources of every emoji and size until the Direct2D
/// factory that made them is released, measured at ten to twenty kilobytes per emoji at 64 pixels. An
/// instance therefore starts afresh with a new factory after every 128 different emoji and sizes it has
/// drawn, so the memory it holds stays bounded however many different emoji it draws. The price is that
/// an emoji drawn before the factory was replaced costs a first-time render again.
/// </para>
/// <para>
/// <b>Lifetime.</b> The instance owns native DirectWrite, Direct2D and WIC objects. <see cref="Dispose"/>
/// releases them all; the bitmaps returned by <see cref="Render(string, int)"/> are ordinary managed
/// arrays and stay valid afterwards.
/// </para>
/// </remarks>
public sealed class ColorEmojiRenderer : IDisposable
{
    /// <summary>The smallest bitmap size <see cref="Render(string, int)"/> accepts, in pixels.</summary>
    public const int MinPixelSize = 8;

    /// <summary>The largest bitmap size <see cref="Render(string, int)"/> accepts, in pixels.</summary>
    public const int MaxPixelSize = 1024;

    private const uint OpaqueBlack = 0xFF000000;
    private const int BytesPerPixel = 4;

    /// <summary>Font size of the shared text format; every layout sets its own size, so the value is arbitrary.</summary>
    private const float FormatFontSize = 64f;

    /// <summary>The emoji whose outline stands for the box the font draws its emoji in (U+1F600, grinning face).</summary>
    private const string ReferenceEmoji = "\U0001F600";

    /// <summary>
    /// The scratch surface is this many times larger than the requested bitmap, so that an emoji that comes
    /// out too large can still be measured instead of being cut off unnoticed.
    /// </summary>
    private const int SurfaceScale = 2;

    /// <summary>Upper bound for the draw, measure, shrink loop of one emoji.</summary>
    private const int MaxDrawPasses = 4;

    /// <summary>An outline may be this many pixels larger than the space for it before it is scaled down unseen.</summary>
    private const float OutlineTolerance = 0.5f;

    /// <summary>
    /// How many different emoji and sizes one Direct2D factory draws before it is replaced, which frees
    /// everything Direct2D cached for them. Replacing costs about as much as one first-time render.
    /// </summary>
    private const int EmojiPerDirect2DFactory = 128;

    private readonly Lock _gate = new();
    private readonly float _emojiBoxPerEm;
    private readonly HashSet<(string Emoji, int PixelSize)> _drawnWithFactory = [];
    private nint _directWriteFactory;
    private nint _direct2DFactory;
    private nint _imagingFactory;
    private nint _textFormat;
    private RenderSurface? _surface;
    private bool _disposed;

    /// <summary>Creates a renderer for one font family.</summary>
    /// <param name="fontFamily">Family name of an installed colour font.</param>
    /// <exception cref="ArgumentNullException"><paramref name="fontFamily"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">
    /// <paramref name="fontFamily"/> is empty or white space, or no font family of that name is installed.
    /// </exception>
    /// <exception cref="COMException">DirectWrite, Direct2D or WIC could not be initialised.</exception>
    public ColorEmojiRenderer(string fontFamily = "Segoe UI Emoji")
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fontFamily);
        try
        {
            _directWriteFactory = DirectWrite.CreateFactory();
            if (!DirectWrite.FontFamilyExists(_directWriteFactory, fontFamily))
            {
                throw new ArgumentException($"The font family \"{fontFamily}\" is not installed.", nameof(fontFamily));
            }

            nint noFallback = DirectWrite.CreateEmptyFontFallback(_directWriteFactory);
            try
            {
                _textFormat = DirectWrite.CreateTextFormat(_directWriteFactory, fontFamily, FormatFontSize, noFallback);
            }
            finally
            {
                Com.Release(ref noFallback);
            }

            _direct2DFactory = Direct2D.CreateFactory();
            _imagingFactory = Wic.CreateFactory();
            _emojiBoxPerEm = MeasureEmojiBoxPerEm();
        }
        catch
        {
            ReleaseNativeObjects();
            GC.SuppressFinalize(this);
            throw;
        }

        FontFamily = fontFamily;
    }

    /// <summary>Releases the native objects if <see cref="Dispose"/> was never called.</summary>
    ~ColorEmojiRenderer() => ReleaseNativeObjects();

    /// <summary>The font family this renderer draws with.</summary>
    public string FontFamily { get; }

    /// <summary>
    /// Renders <paramref name="emoji"/> in colour on a transparent square bitmap. Glyphs and glyph layers
    /// that have no colour of their own are drawn in opaque black; see
    /// <see cref="Render(string, int, uint)"/> for the details of scaling and centring.
    /// </summary>
    /// <param name="emoji">The emoji: one or more UTF-16 code units, normally a single emoji sequence.</param>
    /// <param name="pixelSize">
    /// Width and height of the bitmap in pixels, from <see cref="MinPixelSize"/> to <see cref="MaxPixelSize"/>.
    /// </param>
    /// <returns>
    /// A new bitmap of <paramref name="pixelSize"/> by <paramref name="pixelSize"/> pixels: premultiplied
    /// BGRA, 32 bits per pixel, top-down, with a stride of <c>pixelSize * 4</c> bytes.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="emoji"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="emoji"/> is empty.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="pixelSize"/> is out of range.</exception>
    /// <exception cref="ObjectDisposedException">The renderer has been disposed.</exception>
    /// <exception cref="COMException">DirectWrite, Direct2D or WIC reported an error.</exception>
    public EmojiBitmap Render(string emoji, int pixelSize) => Render(emoji, pixelSize, OpaqueBlack);

    /// <summary>Renders <paramref name="emoji"/> in colour on a transparent square bitmap.</summary>
    /// <remarks>
    /// <para>
    /// All emoji of a font are drawn at the same scale, so emoji the font draws smaller, such as U+25AB
    /// "white small square", stay smaller. The scale is the one at which the box the font draws its emoji
    /// in fits the bitmap with a margin of one thirty-second of <paramref name="pixelSize"/> (at least one
    /// pixel) on each side. That box is taken from the outline of U+1F600; in Segoe UI Emoji the largest
    /// emoji just fill it and an ordinary round face covers about 88 % of the bitmap's width.
    /// </para>
    /// <para>
    /// Anything that would not fit at that scale, for example a sequence the font has no single glyph for
    /// and draws as several glyphs side by side, is scaled down until it fits. In every case the drawn
    /// pixels are centred in the bitmap and none are cut off.
    /// </para>
    /// <para>Text without visible ink (a space, for example) gives a fully transparent bitmap.</para>
    /// </remarks>
    /// <param name="emoji">
    /// The emoji: one or more UTF-16 code units, normally a single emoji sequence. Anything the font cannot
    /// show appears as the font's missing-glyph box; use <see cref="IsSingleGlyph"/> to find out beforehand.
    /// </param>
    /// <param name="pixelSize">
    /// Width and height of the bitmap in pixels, from <see cref="MinPixelSize"/> to <see cref="MaxPixelSize"/>.
    /// </param>
    /// <param name="foregroundArgb">
    /// Colour, as 0xAARRGGBB with straight (not premultiplied) alpha, for glyphs and glyph layers that have
    /// no colour of their own, such as the missing-glyph box or a plain text glyph.
    /// </param>
    /// <returns>
    /// A new bitmap of <paramref name="pixelSize"/> by <paramref name="pixelSize"/> pixels: premultiplied
    /// BGRA, 32 bits per pixel, top-down, with a stride of <c>pixelSize * 4</c> bytes.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="emoji"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="emoji"/> is empty.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="pixelSize"/> is out of range.</exception>
    /// <exception cref="ObjectDisposedException">The renderer has been disposed.</exception>
    /// <exception cref="COMException">DirectWrite, Direct2D or WIC reported an error.</exception>
    public EmojiBitmap Render(string emoji, int pixelSize, uint foregroundArgb)
    {
        ArgumentException.ThrowIfNullOrEmpty(emoji);
        ArgumentOutOfRangeException.ThrowIfLessThan(pixelSize, MinPixelSize);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(pixelSize, MaxPixelSize);

        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            NoteDrawing(emoji, pixelSize);

            nint layout = DirectWrite.CreateTextLayout(_directWriteFactory, emoji, _textFormat);
            try
            {
                byte[] pixels = new byte[pixelSize * pixelSize * BytesPerPixel];
                DrawFitted(layout, emoji.Length, pixelSize, foregroundArgb, pixels);
                return new EmojiBitmap(pixelSize, pixelSize, pixelSize * BytesPerPixel, pixels);
            }
            finally
            {
                Com.Release(ref layout);
            }
        }
    }

    /// <summary>
    /// Tells whether the font shows <paramref name="emoji"/> as one emoji, which is how to find out whether
    /// this version of Windows knows the emoji at all.
    /// </summary>
    /// <remarks>
    /// <para>The answer is <see langword="false"/> when</para>
    /// <list type="bullet">
    /// <item><description>the font has no glyph for a character and would show its missing-glyph box;</description></item>
    /// <item><description>
    /// the sequence falls apart into glyphs drawn side by side, as for a country flag in Segoe UI Emoji
    /// (two letters), a skin tone on an emoji that takes none, or a ZWJ sequence the font does not know;
    /// </description></item>
    /// <item><description>
    /// the font silently drops part of the sequence, as for the tag characters of a subdivision flag it
    /// does not have (only the black flag would be drawn);
    /// </description></item>
    /// <item><description><paramref name="emoji"/> is empty or draws nothing that moves the pen.</description></item>
    /// </list>
    /// <para>
    /// "One glyph" means one visual unit. Segoe UI Emoji builds some emoji, such as families and handshakes
    /// with two skin tones, from several glyphs stacked in one place; those count as a single glyph. The
    /// check only looks at how the font maps the text to glyphs, so it is cheap (nothing is drawn) and it
    /// is also <see langword="true"/> for an ordinary letter or digit the font contains.
    /// </para>
    /// </remarks>
    /// <param name="emoji">The emoji sequence to test.</param>
    /// <returns><see langword="true"/> when the font draws the whole sequence as one unit.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="emoji"/> is <see langword="null"/>.</exception>
    /// <exception cref="ObjectDisposedException">The renderer has been disposed.</exception>
    /// <exception cref="COMException">DirectWrite reported an error.</exception>
    public bool IsSingleGlyph(string emoji)
    {
        ArgumentNullException.ThrowIfNull(emoji);
        if (emoji.Length == 0)
        {
            return false;
        }

        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            nint layout = DirectWrite.CreateTextLayout(_directWriteFactory, emoji, _textFormat);
            try
            {
                return ShowsAsOneUnit(layout, emoji.Length);
            }
            finally
            {
                Com.Release(ref layout);
            }
        }
    }

    /// <summary>
    /// Releases every native object the renderer holds. Waits for a call that is running on another thread;
    /// later calls to the other members throw <see cref="ObjectDisposedException"/>. Safe to call repeatedly.
    /// </summary>
    public void Dispose()
    {
        lock (_gate)
        {
            _disposed = true;
            ReleaseNativeObjects();
        }

        GC.SuppressFinalize(this);
    }

    /// <summary>The test behind <see cref="IsSingleGlyph"/>, for a layout of <paramref name="textLength"/> UTF-16 code units.</summary>
    private static bool ShowsAsOneUnit(nint layout, int textLength)
    {
        GlyphRunInspector.Summary glyphs = GlyphRunInspector.Inspect(layout);
        return glyphs.GlyphCount > 0
            && !glyphs.HasMissingGlyph
            && !glyphs.HasEmptyRun
            && DirectWrite.CountAdvancingClusters(layout, textLength) == 1;
    }

    /// <summary>
    /// Works out the side of the box the font draws its emoji in, as a fraction of the font size, from the
    /// outline of <see cref="ReferenceEmoji"/>. In Segoe UI Emoji that outline is a little larger than the
    /// coloured face drawn in its place and is the size the largest emoji of the font reach. A font without
    /// that emoji is treated as filling its em square.
    /// </summary>
    private float MeasureEmojiBoxPerEm()
    {
        nint layout = DirectWrite.CreateTextLayout(_directWriteFactory, ReferenceEmoji, _textFormat);
        try
        {
            if (!ShowsAsOneUnit(layout, ReferenceEmoji.Length))
            {
                return 1f;
            }

            OutlineBox outline = OutlineBox.Of(layout);
            return outline.IsEmpty ? 1f : outline.LongestSide / FormatFontSize;
        }
        finally
        {
            Com.Release(ref layout);
        }
    }

    /// <summary>
    /// Draws the layout as large as the common emoji scale allows, shrinks it as long as the pixels that
    /// were really drawn do not fit, and copies those pixels to the middle of <paramref name="pixels"/>.
    /// </summary>
    private void DrawFitted(nint layout, int textLength, int pixelSize, uint foregroundArgb, Span<byte> pixels)
    {
        int margin = Math.Max(1, (pixelSize + 16) / 32);
        int target = pixelSize - (2 * margin);
        int surfaceSize = pixelSize * SurfaceScale;

        // First guess from the glyph outlines, which costs no drawing. The pixels decide afterwards: what
        // is drawn in colour does not have exactly the size of the outline DirectWrite measures.
        float fontSize = target / _emojiBoxPerEm;
        DirectWrite.SetFontSize(layout, fontSize, textLength);
        OutlineBox outline = OutlineBox.Of(layout);
        if (outline.LongestSide > target + OutlineTolerance)
        {
            fontSize *= target / outline.LongestSide;
            DirectWrite.SetFontSize(layout, fontSize, textLength);
            outline = OutlineBox.Of(layout);
        }

        for (int pass = 1; ; pass++)
        {
            // Centre the outline on the surface, with its top-left corner on a whole pixel.
            float originX = MathF.Round((surfaceSize - outline.Width) / 2f) - outline.Left;
            float originY = MathF.Round((surfaceSize - outline.Height) / 2f) - outline.Top;
            Draw(layout, surfaceSize, originX, originY, foregroundArgb);

            using SurfacePixels drawn = _surface.LockPixels();
            InkBounds ink = drawn.MeasureInk();
            if (ink.IsEmpty)
            {
                return;
            }

            // One pixel of tolerance: antialiasing can make a shape that is exactly `target` wide touch
            // one more column or row of pixels.
            bool cutOff = ink.TouchesEdgeOf(surfaceSize);
            int longestSide = Math.Max(ink.Width, ink.Height);
            if ((!cutOff && longestSide <= target + 1) || pass == MaxDrawPasses)
            {
                drawn.CopyCentered(ink, pixels, pixelSize);
                return;
            }

            // Ink that reaches the edge of the surface has an unknown size; halve and look again.
            fontSize *= cutOff ? 0.5f : (float)target / longestSide;
            DirectWrite.SetFontSize(layout, fontSize, textLength);
            outline = OutlineBox.Of(layout);
        }
    }

    /// <summary>
    /// Draws the layout on the scratch surface, creating the surface first when there is none of the right
    /// size, and creating it once more when Direct2D reports that the render target was lost.
    /// </summary>
    [MemberNotNull(nameof(_surface))]
    private void Draw(nint layout, int surfaceSize, float originX, float originY, uint foregroundArgb)
    {
        if (_surface is null || _surface.Size != surfaceSize)
        {
            // The new surface is made before the old one is released: Direct2D drops part of its cache when
            // the last render target of a factory goes away, which would make the next renders slower.
            RenderSurface resized = new(_direct2DFactory, _imagingFactory, surfaceSize);
            _surface?.Dispose();
            _surface = resized;
        }

        if (_surface.TryDraw(layout, originX, originY, foregroundArgb))
        {
            return;
        }

        _surface.Dispose();
        _surface = null;
        _surface = new RenderSurface(_direct2DFactory, _imagingFactory, surfaceSize);
        if (!_surface.TryDraw(layout, originX, originY, foregroundArgb))
        {
            throw new COMException("Direct2D lost the render target twice in a row.", Direct2D.RecreateTarget);
        }
    }

    /// <summary>
    /// Records that the current Direct2D factory is about to draw <paramref name="emoji"/> at
    /// <paramref name="pixelSize"/>. When that would be one emoji and size more than
    /// <see cref="EmojiPerDirect2DFactory"/>, the factory and the surface are replaced first, which releases
    /// everything Direct2D cached while drawing with them.
    /// </summary>
    private void NoteDrawing(string emoji, int pixelSize)
    {
        if (_drawnWithFactory.Contains((emoji, pixelSize)))
        {
            return;
        }

        if (_drawnWithFactory.Count == EmojiPerDirect2DFactory)
        {
            // The new factory comes first, so a failure leaves the renderer as it was.
            nint freshFactory = Direct2D.CreateFactory();
            _surface?.Dispose();
            _surface = null;
            Com.Release(ref _direct2DFactory);
            _direct2DFactory = freshFactory;
            _drawnWithFactory.Clear();
        }

        _drawnWithFactory.Add((emoji, pixelSize));
    }

    private void ReleaseNativeObjects()
    {
        _surface?.Dispose();
        _surface = null;
        Com.Release(ref _textFormat);
        Com.Release(ref _imagingFactory);
        Com.Release(ref _direct2DFactory);
        Com.Release(ref _directWriteFactory);
    }

    /// <summary>
    /// The box around the glyph outlines of a text layout, in pixels relative to the layout origin, as
    /// DirectWrite computes it from the font without drawing anything.
    /// </summary>
    private readonly record struct OutlineBox(float Left, float Top, float Width, float Height)
    {
        /// <summary>The layout has no outlines, as for white space.</summary>
        public bool IsEmpty => Width <= 0f || Height <= 0f;

        /// <summary>The larger of width and height.</summary>
        public float LongestSide => Math.Max(Width, Height);

        /// <summary>Measures a layout that was created with a layout box of size zero.</summary>
        public static OutlineBox Of(nint layout)
        {
            // With a zero-sized layout box the overhangs are distances from the layout origin: the ink
            // spans from -Left to Right horizontally and from -Top to Bottom vertically.
            DirectWrite.OverhangMetrics overhangs = DirectWrite.GetOverhangMetrics(layout);
            OutlineBox box = new(-overhangs.Left, -overhangs.Top, overhangs.Left + overhangs.Right, overhangs.Top + overhangs.Bottom);
            return box.IsEmpty ? default : box;
        }
    }
}
