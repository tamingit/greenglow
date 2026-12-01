using System.Buffers.Binary;
using System.IO.Compression;

namespace GreenGlow.Server.Branding;

/// <summary>An image as 8-bit RGBA, straight (not premultiplied) alpha, row by row.</summary>
public sealed record Rgba(int Width, int Height, byte[] Pixels);

/// <summary>
/// Just enough PNG for the brand icon given at setup (Setup__Brand__IconFile): reads every
/// standard PNG (all colour types and bit depths, palettes, tRNS, interlacing) into RGBA, and
/// writes RGBA. The server has no image library, and the admin page draws icons in the browser.
/// </summary>
public static class Png
{
    /// <summary>The widest or tallest image read: an icon doesn't need more, and it bounds memory.</summary>
    public const int MaxSide = 2048;

    private static readonly byte[] Signature = [0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a];

    public sealed class FormatException(string message) : Exception(message);

    public static Rgba Decode(byte[] png)
    {
        if (png.Length < 8 || !png.AsSpan(0, 8).SequenceEqual(Signature)) throw new FormatException("It isn't a PNG.");
        int width = 0, height = 0, depth = 0, type = -1, interlace = 0;
        byte[]? palette = null, alphas = null;
        ushort[]? key = null; // tRNS for grey or RGB: the sample values that are transparent
        using var data = new MemoryStream();
        var at = 8;
        while (true)
        {
            if (at + 8 > png.Length) throw new FormatException("It ends too soon.");
            var length = (int)BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(at));
            var name = System.Text.Encoding.ASCII.GetString(png, at + 4, 4);
            if (length < 0 || at + 12 + (long)length > png.Length) throw new FormatException("It ends too soon.");
            var body = png.AsSpan(at + 8, length);
            at += 12 + length;
            switch (name)
            {
                case "IHDR":
                    if (length < 13) throw new FormatException("Its header is damaged.");
                    width = (int)BinaryPrimitives.ReadUInt32BigEndian(body);
                    height = (int)BinaryPrimitives.ReadUInt32BigEndian(body[4..]);
                    depth = body[8];
                    type = body[9];
                    interlace = body[12];
                    if (width <= 0 || height <= 0 || width > MaxSide || height > MaxSide)
                        throw new FormatException($"It is {width}×{height}; the most is {MaxSide}×{MaxSide}.");
                    if (!ValidDepth(type, depth) || body[10] != 0 || body[11] != 0 || interlace > 1)
                        throw new FormatException("It uses a PNG format this server doesn't read.");
                    break;
                case "PLTE":
                    palette = body.ToArray();
                    break;
                case "tRNS":
                    if (type == 3) alphas = body.ToArray();
                    else if (type == 0 && length >= 2) key = [BinaryPrimitives.ReadUInt16BigEndian(body)];
                    else if (type == 2 && length >= 6)
                        key = [BinaryPrimitives.ReadUInt16BigEndian(body), BinaryPrimitives.ReadUInt16BigEndian(body[2..]),
                            BinaryPrimitives.ReadUInt16BigEndian(body[4..])];
                    break;
                case "IDAT":
                    data.Write(body);
                    break;
                case "IEND":
                    goto read;
            }
        }
        read:
        if (type < 0) throw new FormatException("It has no header.");
        if (type == 3 && palette is null) throw new FormatException("Its palette is missing.");

        var channels = type switch { 0 => 1, 2 => 3, 3 => 1, 4 => 2, _ => 4 };
        var bitsPerPixel = channels * depth;
        var bytesPerPixel = Math.Max(1, bitsPerPixel / 8);
        byte[] raw;
        try
        {
            data.Position = 0;
            using var inflate = new ZLibStream(data, CompressionMode.Decompress);
            using var output = new MemoryStream();
            inflate.CopyTo(output);
            raw = output.ToArray();
        }
        catch (InvalidDataException)
        {
            throw new FormatException("Its image data is damaged.");
        }

        var image = new byte[width * height * 4];
        var offset = 0;
        // Adam7's seven passes, or the whole image as one pass.
        (int X, int Y, int Dx, int Dy)[] passes = interlace == 1
            ? [(0, 0, 8, 8), (4, 0, 8, 8), (0, 4, 4, 8), (2, 0, 4, 4), (0, 2, 2, 4), (1, 0, 2, 2), (0, 1, 1, 2)]
            : [(0, 0, 1, 1)];
        foreach (var (px, py, dx, dy) in passes)
        {
            var columns = (width - px + dx - 1) / dx;
            var rows = (height - py + dy - 1) / dy;
            if (columns <= 0 || rows <= 0) continue;
            var stride = (columns * bitsPerPixel + 7) / 8;
            var previous = new byte[stride];
            var line = new byte[stride];
            for (var row = 0; row < rows; row++)
            {
                if (offset + 1 + stride > raw.Length) throw new FormatException("Its image data is cut short.");
                var filter = raw[offset];
                raw.AsSpan(offset + 1, stride).CopyTo(line);
                offset += 1 + stride;
                Unfilter(filter, line, previous, bytesPerPixel);
                for (var column = 0; column < columns; column++)
                {
                    var target = ((py + row * dy) * width + px + column * dx) * 4;
                    Pixel(line, column, type, depth, palette, alphas, key, image.AsSpan(target, 4));
                }
                (previous, line) = (line, previous);
            }
        }
        return new Rgba(width, height, image);
    }

    private static bool ValidDepth(int type, int depth) => type switch
    {
        0 => depth is 1 or 2 or 4 or 8 or 16,
        3 => depth is 1 or 2 or 4 or 8,
        2 or 4 or 6 => depth is 8 or 16,
        _ => false,
    };

    private static void Unfilter(byte filter, byte[] line, byte[] previous, int bpp)
    {
        for (var i = 0; i < line.Length; i++)
        {
            int left = i >= bpp ? line[i - bpp] : 0, up = previous[i], corner = i >= bpp ? previous[i - bpp] : 0;
            line[i] = filter switch
            {
                0 => line[i],
                1 => (byte)(line[i] + left),
                2 => (byte)(line[i] + up),
                3 => (byte)(line[i] + (left + up) / 2),
                4 => (byte)(line[i] + Paeth(left, up, corner)),
                _ => throw new FormatException("Its image data is damaged."),
            };
        }
    }

    private static int Paeth(int a, int b, int c)
    {
        int p = a + b - c, pa = Math.Abs(p - a), pb = Math.Abs(p - b), pc = Math.Abs(p - c);
        return pa <= pb && pa <= pc ? a : pb <= pc ? b : c;
    }

    /// <summary>Sample number index of a line, at the PNG's depth (8 or 16 bits as the full value).</summary>
    private static int Sample(byte[] line, int index, int depth) => depth switch
    {
        16 => line[index * 2] << 8 | line[index * 2 + 1],
        8 => line[index],
        _ => line[index * depth / 8] >> (8 - depth - index * depth % 8) & ((1 << depth) - 1),
    };

    private static byte To8(int sample, int depth) => depth switch
    {
        16 => (byte)(sample >> 8),
        8 => (byte)sample,
        _ => (byte)(sample * 255 / ((1 << depth) - 1)),
    };

    private static void Pixel(byte[] line, int column, int type, int depth, byte[]? palette, byte[]? alphas, ushort[]? key, Span<byte> rgba)
    {
        switch (type)
        {
            case 0:
                {
                    var grey = Sample(line, column, depth);
                    rgba[0] = rgba[1] = rgba[2] = To8(grey, depth);
                    rgba[3] = key is not null && grey == key[0] ? (byte)0 : (byte)255;
                    break;
                }
            case 2:
                {
                    int r = Sample(line, column * 3, depth), g = Sample(line, column * 3 + 1, depth), b = Sample(line, column * 3 + 2, depth);
                    (rgba[0], rgba[1], rgba[2]) = (To8(r, depth), To8(g, depth), To8(b, depth));
                    rgba[3] = key is not null && r == key[0] && g == key[1] && b == key[2] ? (byte)0 : (byte)255;
                    break;
                }
            case 3:
                {
                    var index = Sample(line, column, depth);
                    if (index * 3 + 2 >= palette!.Length) throw new FormatException("Its palette is too short.");
                    (rgba[0], rgba[1], rgba[2]) = (palette[index * 3], palette[index * 3 + 1], palette[index * 3 + 2]);
                    rgba[3] = alphas is not null && index < alphas.Length ? alphas[index] : (byte)255;
                    break;
                }
            case 4:
                rgba[0] = rgba[1] = rgba[2] = To8(Sample(line, column * 2, depth), depth);
                rgba[3] = To8(Sample(line, column * 2 + 1, depth), depth);
                break;
            default:
                for (var c = 0; c < 4; c++) rgba[c] = To8(Sample(line, column * 4 + c, depth), depth);
                break;
        }
    }

    /// <summary>An RGBA image as a PNG, each row with the filter that suits it best.</summary>
    public static byte[] Encode(Rgba image)
    {
        var stride = image.Width * 4;
        using var filtered = new MemoryStream();
        using (var deflate = new ZLibStream(filtered, CompressionLevel.SmallestSize, leaveOpen: true))
        {
            var previous = new byte[stride];
            var candidate = new byte[stride];
            var best = new byte[stride];
            for (var y = 0; y < image.Height; y++)
            {
                var line = image.Pixels.AsSpan(y * stride, stride);
                long bestScore = long.MaxValue;
                byte bestFilter = 0;
                for (byte filter = 0; filter <= 4; filter++)
                {
                    long score = 0;
                    for (var i = 0; i < stride; i++)
                    {
                        int left = i >= 4 ? line[i - 4] : 0, up = previous[i], corner = i >= 4 ? previous[i - 4] : 0;
                        var value = (byte)(line[i] - filter switch
                        {
                            1 => left,
                            2 => up,
                            3 => (left + up) / 2,
                            4 => Paeth(left, up, corner),
                            _ => 0,
                        });
                        candidate[i] = value;
                        score += Math.Abs((int)(sbyte)value);
                    }
                    if (score < bestScore)
                    {
                        (bestScore, bestFilter) = (score, filter);
                        candidate.AsSpan().CopyTo(best);
                    }
                }
                deflate.WriteByte(bestFilter);
                deflate.Write(best);
                line.CopyTo(previous);
            }
        }

        using var png = new MemoryStream();
        png.Write(Signature);
        var header = new byte[13];
        BinaryPrimitives.WriteUInt32BigEndian(header, (uint)image.Width);
        BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(4), (uint)image.Height);
        header[8] = 8; // bit depth
        header[9] = 6; // RGBA
        Chunk(png, "IHDR", header);
        Chunk(png, "IDAT", filtered.ToArray());
        Chunk(png, "IEND", []);
        return png.ToArray();
    }

    private static void Chunk(Stream png, string name, ReadOnlySpan<byte> body)
    {
        Span<byte> number = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(number, (uint)body.Length);
        png.Write(number);
        var typed = new byte[4 + body.Length];
        System.Text.Encoding.ASCII.GetBytes(name, typed);
        body.CopyTo(typed.AsSpan(4));
        png.Write(typed);
        BinaryPrimitives.WriteUInt32BigEndian(number, Crc(typed));
        png.Write(number);
    }

    private static readonly uint[] CrcTable = Enumerable.Range(0, 256).Select(n =>
    {
        var c = (uint)n;
        for (var k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xedb88320 ^ (c >> 1) : c >> 1;
        return c;
    }).ToArray();

    private static uint Crc(ReadOnlySpan<byte> bytes)
    {
        var c = 0xffffffff;
        foreach (var b in bytes) c = CrcTable[(c ^ b) & 0xff] ^ (c >> 8);
        return c ^ 0xffffffff;
    }
}
