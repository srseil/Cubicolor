using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Cubicolor.Render;

namespace Cubicolor.Platform.Linux;

// A font file opened through FreeType, at one pixel size: the metrics, advances and kerning Text lays text out by,
// and each glyph's grayscale coverage. FreeType reads only a font's old `kern` table, and Vollkorn keeps its
// kerning in GPOS, so a pair is measured by HarfBuzz's shaping of it, as Core Text's CTLine and DirectWrite's text
// layout measure one. Both libraries are on every desktop Linux and in the Steam Linux Runtime.
//
// Metrics and advances come from the font's tables in design units, scaled: the hhea table's vertical metrics, as
// Core Text uses, and unhinted advances, so a line sets the same as on macOS and Windows. Sizes are in pixels.
internal sealed unsafe partial class FreeTypeFont : IFontFace
{
    private static IntPtr _library;

    private IntPtr _face, _hbFont;
    private byte* _fontData;   // the file as HarfBuzz reads it, freed after its font
    private readonly float _scale;   // pixels per design unit

    public float Ascent { get; }
    public float Descent { get; }   // positive, below the baseline
    public float LineGap { get; }

    private readonly Dictionary<char, ushort> _glyphs = [];
    private readonly Dictionary<ushort, float> _advances = [];
    private readonly Dictionary<(char, char), float> _kerning = [];

    public FreeTypeFont(string path, float size)
    {
        IntPtr library = Library();
        IntPtr face;
        Check(FT_New_Face(library, path, 0, &face), $"Reading the font '{path}'");
        _face = face;
        // 26.6 fixed point at 72 dpi: one point a pixel, the size kept to a 64th of a pixel.
        Check(FT_Set_Char_Size(_face, 0, (nint) MathF.Round(size * 64), 72, 72), $"Sizing '{path}'");

        byte[] head = Table("head") ?? throw new InvalidOperationException($"No head table in '{path}'");
        byte[] hhea = Table("hhea") ?? throw new InvalidOperationException($"No hhea table in '{path}'");
        int unitsPerEm = BinaryPrimitives.ReadUInt16BigEndian(head.AsSpan(18));
        _scale = size / unitsPerEm;
        Ascent = BinaryPrimitives.ReadInt16BigEndian(hhea.AsSpan(4)) * _scale;
        Descent = -BinaryPrimitives.ReadInt16BigEndian(hhea.AsSpan(6)) * _scale;
        LineGap = BinaryPrimitives.ReadInt16BigEndian(hhea.AsSpan(8)) * _scale;

        // HarfBuzz reads the same file on its own, at design units, so pairs are measured unhinted. The bytes are read
        // here rather than by hb_blob_create_from_file, which an older HarfBuzz (the Steam runtime's) doesn't have.
        byte[] bytes = System.IO.File.ReadAllBytes(path);
        _fontData = (byte*) NativeMemory.Alloc((nuint) bytes.Length);
        bytes.CopyTo(new Span<byte>(_fontData, bytes.Length));
        IntPtr blob = hb_blob_create(_fontData, (uint) bytes.Length, 1 /* HB_MEMORY_MODE_READONLY */, null, null);
        IntPtr hbFace = hb_face_create(blob, 0);
        _hbFont = hb_font_create(hbFace);
        hb_face_destroy(hbFace);
        hb_blob_destroy(blob);
        hb_font_set_scale(_hbFont, unitsPerEm, unitsPerEm);
    }

    private static IntPtr Library()
    {
        if (_library != IntPtr.Zero) return _library;
        IntPtr library;
        Check(FT_Init_FreeType(&library), "FreeType");
        _library = library;
        return library;
    }

    // A whole sfnt table by its tag, or null when the font has none.
    private byte[]? Table(string tag)
    {
        uint code = (uint) tag[0] << 24 | (uint) tag[1] << 16 | (uint) tag[2] << 8 | tag[3];
        nuint length = 0;
        if (FT_Load_Sfnt_Table(_face, code, 0, null, &length) != 0 || length == 0) return null;
        var data = new byte[length];
        fixed (byte* p = data)
            if (FT_Load_Sfnt_Table(_face, code, 0, p, &length) != 0) return null;
        return data;
    }

    // The glyph for a character, or 0 (the font's .notdef) when the font has none. Glyphs, advances and kerning
    // never change for a font: each is worked out once.
    public ushort GlyphFor(char c)
    {
        if (_glyphs.TryGetValue(c, out ushort cached)) return cached;
        ushort glyph = (ushort) FT_Get_Char_Index(_face, c);
        _glyphs[c] = glyph;
        return glyph;
    }

    public float Advance(ushort glyph)
    {
        if (_advances.TryGetValue(glyph, out float cached)) return cached;
        nint units;
        Check(FT_Get_Advance(_face, glyph, LoadNoScale, &units), "FT_Get_Advance");
        float advance = units * _scale;
        _advances[glyph] = advance;
        return advance;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct HbGlyphPosition
    {
        public int XAdvance, YAdvance, XOffset, YOffset;
        public uint Var;
    }

    // How much the font's layout moves `right` when it follows `left`, beyond their own advances: HarfBuzz's
    // shaping of the pair, which applies the font's kerning, against the two advances alone.
    public float Kerning(char left, char right)
    {
        if (_kerning.TryGetValue((left, right), out float cached)) return cached;
        IntPtr buffer = hb_buffer_create();
        char* pair = stackalloc char[2] { left, right };
        hb_buffer_add_utf16(buffer, pair, 2, 0, 2);
        hb_buffer_guess_segment_properties(buffer);
        hb_shape(_hbFont, buffer, IntPtr.Zero, 0);
        uint count;
        HbGlyphPosition* positions = hb_buffer_get_glyph_positions(buffer, &count);
        long width = 0;
        for (int i = 0; i < count; i++) width += positions[i].XAdvance;
        hb_buffer_destroy(buffer);
        float kerning = width * _scale - Advance(GlyphFor(left)) - Advance(GlyphFor(right));
        _kerning[(left, right)] = kerning;
        return kerning;
    }

    // A glyph's coverage, cropped to its ink; null for a glyph with none (space). Grayscale and unhinted, which
    // gives the outline's true coverage as Core Graphics and DirectWrite draw it here.
    public GlyphInk? Rasterize(ushort glyph)
    {
        Check(FT_Load_Glyph(_face, glyph, LoadNoHinting | LoadRender | LoadNoBitmap), "FT_Load_Glyph");
        GlyphSlot* slot = ((FaceRec*) _face)->Glyph;
        Bitmap bitmap = slot->Bitmap;
        int width = (int) bitmap.Width, height = (int) bitmap.Rows;
        if (width <= 0 || height <= 0) return null;
        if (bitmap.PixelMode != PixelModeGray) throw new InvalidOperationException($"FreeType drew pixel mode {bitmap.PixelMode}, not grayscale");
        var pixels = new byte[width * height];
        for (int y = 0; y < height; y++)
            new ReadOnlySpan<byte>((byte*) bitmap.Buffer + y * bitmap.Pitch, width).CopyTo(pixels.AsSpan(y * width));
        return Crop(pixels, width, height, slot->BitmapLeft, slot->BitmapTop);
    }

    // Coverage in a `width` by `height` canvas whose top-left sits `left` right of the pen and `top` above the
    // baseline, cropped to its ink; null when nothing was drawn.
    private static GlyphInk? Crop(byte[] pixels, int width, int height, int left, int top)
    {
        int x0 = width, y0 = height, x1 = -1, y1 = -1;
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
                if (pixels[y * width + x] != 0)
                {
                    x0 = Math.Min(x0, x); x1 = Math.Max(x1, x);
                    y0 = Math.Min(y0, y); y1 = Math.Max(y1, y);
                }
        if (x1 < 0) return null;

        int iw = x1 - x0 + 1, ih = y1 - y0 + 1;
        var coverage = new byte[iw * ih];
        for (int y = 0; y < ih; y++)
            pixels.AsSpan((y0 + y) * width + x0, iw).CopyTo(coverage.AsSpan(y * iw));
        return new GlyphInk(iw, ih, coverage, left + x0, top - y0);
    }

    public void Dispose()
    {
        if (_hbFont != IntPtr.Zero) hb_font_destroy(_hbFont);
        if (_fontData != null) NativeMemory.Free(_fontData);
        if (_face != IntPtr.Zero) FT_Done_Face(_face);
        (_hbFont, _face) = (IntPtr.Zero, IntPtr.Zero);
        _fontData = null;
    }

    private static void Check(int error, string what)
    {
        if (error != 0) throw new InvalidOperationException($"{what} failed: FreeType error {error}");
    }

    private const int LoadNoScale = 0x1, LoadNoHinting = 0x2, LoadRender = 0x4, LoadNoBitmap = 0x8;
    private const byte PixelModeGray = 2;

    // The parts of FreeType's records read here, at their offsets on 64-bit Linux (FT_Long and FT_Pos are 8 bytes;
    // LinuxPlatformTests checks a glyph's bitmap comes out where these say).
    [StructLayout(LayoutKind.Explicit)]
    private struct FaceRec
    {
        [FieldOffset(152)] public GlyphSlot* Glyph;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Bitmap
    {
        public uint Rows, Width;
        public int Pitch;
        public IntPtr Buffer;
        public ushort NumGrays;
        public byte PixelMode, PaletteMode;
        public IntPtr Palette;
    }

    [StructLayout(LayoutKind.Explicit)]
    private struct GlyphSlot
    {
        [FieldOffset(152)] public Bitmap Bitmap;
        [FieldOffset(192)] public int BitmapLeft;
        [FieldOffset(196)] public int BitmapTop;
    }

    private const string FreeType = "libfreetype.so.6";
    private const string HarfBuzz = "libharfbuzz.so.0";

    [LibraryImport(FreeType)] private static partial int FT_Init_FreeType(IntPtr* library);
    [LibraryImport(FreeType, StringMarshalling = StringMarshalling.Utf8)] private static partial int FT_New_Face(IntPtr library, string path, nint index, IntPtr* face);
    [LibraryImport(FreeType)] private static partial int FT_Done_Face(IntPtr face);
    [LibraryImport(FreeType)] private static partial int FT_Set_Char_Size(IntPtr face, nint width, nint height, uint horizontalDpi, uint verticalDpi);
    [LibraryImport(FreeType)] private static partial int FT_Load_Sfnt_Table(IntPtr face, nuint tag, nint offset, byte* buffer, nuint* length);
    [LibraryImport(FreeType)] private static partial uint FT_Get_Char_Index(IntPtr face, nuint charCode);
    [LibraryImport(FreeType)] private static partial int FT_Get_Advance(IntPtr face, uint glyph, int flags, nint* advance);
    [LibraryImport(FreeType)] private static partial int FT_Load_Glyph(IntPtr face, uint glyph, int flags);

    [LibraryImport(HarfBuzz)] private static partial IntPtr hb_blob_create(byte* data, uint length, int mode, void* user, void* destroy);
    [LibraryImport(HarfBuzz)] private static partial void hb_blob_destroy(IntPtr blob);
    [LibraryImport(HarfBuzz)] private static partial IntPtr hb_face_create(IntPtr blob, uint index);
    [LibraryImport(HarfBuzz)] private static partial void hb_face_destroy(IntPtr face);
    [LibraryImport(HarfBuzz)] private static partial IntPtr hb_font_create(IntPtr face);
    [LibraryImport(HarfBuzz)] private static partial void hb_font_set_scale(IntPtr font, int xScale, int yScale);
    [LibraryImport(HarfBuzz)] private static partial void hb_font_destroy(IntPtr font);
    [LibraryImport(HarfBuzz)] private static partial IntPtr hb_buffer_create();
    [LibraryImport(HarfBuzz)] private static partial void hb_buffer_destroy(IntPtr buffer);
    [LibraryImport(HarfBuzz)] private static partial void hb_buffer_add_utf16(IntPtr buffer, char* text, int length, uint offset, int itemLength);
    [LibraryImport(HarfBuzz)] private static partial void hb_buffer_guess_segment_properties(IntPtr buffer);
    [LibraryImport(HarfBuzz)] private static partial void hb_shape(IntPtr font, IntPtr buffer, IntPtr features, uint featureCount);
    [LibraryImport(HarfBuzz)] private static partial HbGlyphPosition* hb_buffer_get_glyph_positions(IntPtr buffer, uint* length);
}

internal sealed class FreeTypeFontLoader : IFontLoader
{
    public IFontFace Open(string path, float pixelSize) => new FreeTypeFont(path, pixelSize);
}
