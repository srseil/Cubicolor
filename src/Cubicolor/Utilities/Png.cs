using System;
using System.IO;
using System.IO.Compression;

namespace Cubicolor.Utilities;

// A minimal PNG encoder: 8-bit RGBA truecolour, one IDAT chunk, filter type 0 (None) on every scanline,
// zlib compression via the runtime's ZLibStream. Just enough to save screenshots without pulling in
// SDL_image — deliberately not a general-purpose PNG library (no palettes, no interlacing, no other
// colour types). See the spec: https://www.w3.org/TR/png/.
public static class Png
{
    // PNG file signature (fixed 8 bytes).
    private static readonly byte[] Signature = { 137, 80, 78, 71, 13, 10, 26, 10 };

    // CRC-32 (IEEE) lookup table, built once; PNG checksums each chunk's type + data with it.
    private static readonly uint[] CrcTable = BuildCrcTable();

    // Encode `pixels` (a tightly packed width*height*4 byte buffer, row 0 = top) to `path` as an RGBA PNG.
    // `bgra` swaps R and B per pixel, for sources whose bytes are B,G,R,A (SDL ARGB8888) rather than the
    // R,G,B,A (SDL ABGR8888) that PNG wants. `opaque` writes every alpha as 255, whatever the source holds.
    public static void Write(string path, ReadOnlySpan<byte> pixels, int width, int height, bool bgra, bool opaque = false)
    {
        int stride = width * 4;

        // Raw image data as PNG expects it before compression: each scanline is a filter-type byte (0 =
        // None) followed by its pixels, already reordered to R,G,B,A.
        var raw = new byte[height * (1 + stride)];
        int o = 0;
        for (int y = 0; y < height; y++)
        {
            raw[o++] = 0;   // filter: None
            int row = y * stride;
            for (int x = 0; x < width; x++)
            {
                int p = row + x * 4;
                byte c0 = pixels[p], c1 = pixels[p + 1], c2 = pixels[p + 2], c3 = opaque ? (byte) 255 : pixels[p + 3];
                if (bgra) { raw[o++] = c2; raw[o++] = c1; raw[o++] = c0; raw[o++] = c3; }
                else      { raw[o++] = c0; raw[o++] = c1; raw[o++] = c2; raw[o++] = c3; }
            }
        }

        // Deflate the whole thing into a single zlib stream (ZLibStream writes the header + Adler-32).
        byte[] idat;
        using (var compressed = new MemoryStream())
        {
            using (var zlib = new ZLibStream(compressed, CompressionLevel.Optimal, leaveOpen: true))
                zlib.Write(raw, 0, raw.Length);
            idat = compressed.ToArray();
        }

        using var file = new FileStream(path, FileMode.Create, FileAccess.Write);
        file.Write(Signature, 0, Signature.Length);

        Span<byte> ihdr = stackalloc byte[13];
        WriteBigEndian(ihdr, (uint) width);
        WriteBigEndian(ihdr[4..], (uint) height);
        ihdr[8] = 8;    // bit depth per channel
        ihdr[9] = 6;    // colour type: truecolour with alpha (RGBA)
        ihdr[10] = 0;   // compression method: deflate
        ihdr[11] = 0;   // filter method: adaptive (only type 0 used here)
        ihdr[12] = 0;   // interlace method: none
        WriteChunk(file, "IHDR", ihdr);
        WriteChunk(file, "IDAT", idat);
        WriteChunk(file, "IEND", ReadOnlySpan<byte>.Empty);
    }

    // Decode an 8-bit RGBA, non-interlaced PNG (what Write and the art tools make, such as assets/icon.png) into
    // tightly packed RGBA rows, row 0 at the top. Anything else is refused.
    public static (byte[] Pixels, int Width, int Height) Read(string path)
    {
        byte[] file = File.ReadAllBytes(path);
        if (file.Length < 8 || !file.AsSpan(0, 8).SequenceEqual(Signature)) throw new InvalidDataException($"{path} is not a PNG");
        int width = 0, height = 0;
        using var idat = new MemoryStream();
        for (int at = 8; at + 8 <= file.Length;)
        {
            int length = (int) ReadBigEndian(file.AsSpan(at));
            string type = System.Text.Encoding.ASCII.GetString(file, at + 4, 4);
            ReadOnlySpan<byte> data = file.AsSpan(at + 8, length);
            if (type == "IHDR")
            {
                (width, height) = ((int) ReadBigEndian(data), (int) ReadBigEndian(data[4..]));
                if (data[8] != 8 || data[9] != 6 || data[12] != 0)
                    throw new InvalidDataException($"{path}: only 8-bit RGBA without interlacing is read");
            }
            else if (type == "IDAT") idat.Write(data);
            else if (type == "IEND") break;
            at += 12 + length;
        }
        int stride = width * 4;
        var raw = new byte[height * (stride + 1)];
        idat.Position = 0;
        using (var zlib = new ZLibStream(idat, CompressionMode.Decompress)) zlib.ReadExactly(raw);

        var pixels = new byte[height * stride];
        for (int y = 0; y < height; y++)
        {
            byte filter = raw[y * (stride + 1)];
            ReadOnlySpan<byte> line = raw.AsSpan(y * (stride + 1) + 1, stride);
            Span<byte> row = pixels.AsSpan(y * stride, stride);
            ReadOnlySpan<byte> up = y > 0 ? pixels.AsSpan((y - 1) * stride, stride) : new byte[stride];
            for (int i = 0; i < stride; i++)
            {
                int a = i >= 4 ? row[i - 4] : 0, b = up[i], c = i >= 4 ? up[i - 4] : 0;
                row[i] = (byte) (line[i] + filter switch
                {
                    0 => 0,
                    1 => a,
                    2 => b,
                    3 => (a + b) / 2,
                    4 => Paeth(a, b, c),
                    _ => throw new InvalidDataException($"{path}: filter {filter}"),
                });
            }
        }
        return (pixels, width, height);

        static int Paeth(int a, int b, int c)
        {
            int p = a + b - c, pa = Math.Abs(p - a), pb = Math.Abs(p - b), pc = Math.Abs(p - c);
            return pa <= pb && pa <= pc ? a : pb <= pc ? b : c;
        }
    }

    private static uint ReadBigEndian(ReadOnlySpan<byte> source) =>
        (uint) source[0] << 24 | (uint) source[1] << 16 | (uint) source[2] << 8 | source[3];

    // Write one PNG chunk: length, 4-char type, data, then a CRC-32 over type + data (all big-endian).
    private static void WriteChunk(Stream stream, string type, ReadOnlySpan<byte> data)
    {
        Span<byte> header = stackalloc byte[8];
        WriteBigEndian(header, (uint) data.Length);
        for (int i = 0; i < 4; i++) header[4 + i] = (byte) type[i];
        stream.Write(header);
        stream.Write(data);

        uint crc = Crc32(header.Slice(4, 4), data);
        Span<byte> crcBytes = stackalloc byte[4];
        WriteBigEndian(crcBytes, crc);
        stream.Write(crcBytes);
    }

    private static void WriteBigEndian(Span<byte> destination, uint value)
    {
        destination[0] = (byte) (value >> 24);
        destination[1] = (byte) (value >> 16);
        destination[2] = (byte) (value >> 8);
        destination[3] = (byte) value;
    }

    private static uint Crc32(ReadOnlySpan<byte> a, ReadOnlySpan<byte> b)
    {
        uint c = 0xFFFFFFFFu;
        foreach (byte x in a) c = CrcTable[(c ^ x) & 0xFF] ^ (c >> 8);
        foreach (byte x in b) c = CrcTable[(c ^ x) & 0xFF] ^ (c >> 8);
        return c ^ 0xFFFFFFFFu;
    }

    private static uint[] BuildCrcTable()
    {
        var table = new uint[256];
        for (uint n = 0; n < 256; n++)
        {
            uint c = n;
            for (int k = 0; k < 8; k++)
                c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
            table[n] = c;
        }
        return table;
    }
}
