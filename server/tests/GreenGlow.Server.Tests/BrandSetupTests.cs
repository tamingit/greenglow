using System.Buffers.Binary;
using System.IO.Compression;
using System.Text.Json;
using GreenGlow.Server.Branding;
using GreenGlow.Server.Configuration;

namespace GreenGlow.Server.Tests;

/// <summary>The brand from Setup__Brand__* (a compose file), and the PNG reading and drawing it needs.</summary>
public sealed class BrandSetupTests : IDisposable
{
    private const string Boss = "boss@example.com";

    private readonly string _dir = Directory.CreateTempSubdirectory("greenglow-brand-setup-").FullName;

    public void Dispose()
    {
        T.ClearPool(Path.Combine(_dir, "greenglow.db"));
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
    }

    private RelayFactory Factory(params (string Key, string? Value)[] extra)
    {
        var settings = new Dictionary<string, string?>
        {
            ["Server:PublicUrl"] = T.Origin,
            ["Entra:InitialAdminUpn"] = Boss,
            ["Data:DbPath"] = Path.Combine(_dir, "greenglow.db"),
            ["Seed:ConnectionsJson"] = RelayFactory.SeedJson("test=tcp://127.0.0.1:1"),
        };
        foreach (var (key, value) in extra) settings[key] = value;
        return new RelayFactory(settings);
    }

    private static async Task<JsonElement> Branding(RelayFactory factory)
    {
        var boss = await factory.SignedInClientAsync(Boss);
        var text = await boss.GetStringAsync("/api/admin/branding");
        return JsonDocument.Parse(text).RootElement.Clone();
    }

    /// <summary>A size by size opaque red square in the middle of a transparent canvas twice as big.</summary>
    private static Rgba RedSquare(int size)
    {
        var side = size * 2;
        var pixels = new byte[side * side * 4];
        for (var y = size / 2; y < size / 2 + size; y++)
            for (var x = size / 2; x < size / 2 + size; x++)
            {
                var i = (y * side + x) * 4;
                pixels[i] = 255;
                pixels[i + 3] = 255;
            }
        return new Rgba(side, side, pixels);
    }

    private string IconFile(Rgba image)
    {
        var path = Path.Combine(_dir, "icon.png");
        File.WriteAllBytes(path, Png.Encode(image));
        return path;
    }

    private static byte[] Pixel(Rgba image, int x, int y) => image.Pixels.AsSpan((y * image.Width + x) * 4, 4).ToArray();

    [Fact]
    public async Task TheEnvironmentBrandsAServerThatHasNoBrandYet()
    {
        using var factory = Factory(("Setup:Brand:Name", "Acme Terminal"), ("Setup:Brand:ShortName", "Acme"),
            ("Setup:Brand:Color", "#AA2233"), ("Setup:Brand:IconFile", IconFile(RedSquare(300))));

        var brand = await Branding(factory);
        Assert.Equal("Acme Terminal", brand.GetProperty("name").GetString());
        Assert.Equal("Acme", brand.GetProperty("shortName").GetString());
        Assert.Equal("#aa2233", brand.GetProperty("color").GetString());
        Assert.True(brand.GetProperty("icon").GetBoolean());

        var anyone = factory.CreateClient();
        foreach (var (file, size) in BrandIcons.Sizes)
        {
            var icon = Png.Decode(await anyone.GetByteArrayAsync("/branding/" + file));
            Assert.Equal((size, size), (icon.Width, icon.Height));
            // The artwork, trimmed of its transparent edges, fills the middle.
            Assert.Equal([255, 0, 0, 255], Pixel(icon, size / 2, size / 2));
        }
        // Transparent round the artwork; the brand colour where a platform wants no transparency.
        var plain = Png.Decode(await anyone.GetByteArrayAsync("/branding/icon-512.png"));
        Assert.Equal(0, Pixel(plain, 2, 2)[3]);
        var maskable = Png.Decode(await anyone.GetByteArrayAsync("/branding/icon-maskable-512.png"));
        Assert.Equal([0xaa, 0x22, 0x33, 255], Pixel(maskable, 2, 2));
        // The artwork's edge: 72% of 512 is about 369 pixels across, so it starts near 72.
        Assert.Equal([255, 0, 0, 255], Pixel(maskable, 80, 256));
        Assert.Equal([0xaa, 0x22, 0x33, 255], Pixel(maskable, 64, 256));
    }

    [Theory]
    [InlineData("")]
    [InlineData("data:image/png;base64,")]
    public async Task TheIconCanBeGivenAsBase64BrokenOverLines(string prefix)
    {
        var base64 = Convert.ToBase64String(Png.Encode(RedSquare(64)));
        // As a YAML block keeps it: broken over lines.
        var wrapped = prefix + string.Join("\n", base64.Chunk(76).Select(line => new string(line))) + "\n";
        using var factory = Factory(("Setup:Brand:Icon", wrapped));

        Assert.True((await Branding(factory)).GetProperty("icon").GetBoolean());
        var icon = Png.Decode(await factory.CreateClient().GetByteArrayAsync("/branding/icon-192.png"));
        Assert.Equal([255, 0, 0, 255], Pixel(icon, 96, 96));
    }

    [Fact]
    public async Task OnceABrandIsSavedTheEnvironmentIsIgnored()
    {
        using (var first = Factory(("Setup:Brand:Name", "Acme Terminal")))
            Assert.Equal("Acme Terminal", (await Branding(first)).GetProperty("name").GetString());

        // An administrator's change, and a later compose file, don't undo each other at the next start.
        using (var second = Factory(("Setup:Brand:Name", "Other Name"), ("Setup:Brand:Color", "#123456")))
        {
            var brand = await Branding(second);
            Assert.Equal("Acme Terminal", brand.GetProperty("name").GetString());
            Assert.Equal(Brand.DefaultColor, brand.GetProperty("color").GetString());
        }
    }

    [Fact]
    public async Task OnlyTheGivenValuesChange()
    {
        using var factory = Factory(("Setup:Brand:Color", "#123456"));
        var brand = await Branding(factory);
        Assert.Equal(Brand.DefaultName, brand.GetProperty("name").GetString());
        Assert.Equal("#123456", brand.GetProperty("color").GetString());
        Assert.False(brand.GetProperty("icon").GetBoolean());
    }

    [Theory]
    [InlineData("Setup:Brand:Color", "red", "Setup__Brand__Color")]
    [InlineData("Setup:Brand:ShortName", "A short name far too long to fit", "Setup__Brand__ShortName")]
    [InlineData("Setup:Brand:Name", "Line\nbreak", "Setup__Brand__Name")]
    [InlineData("Setup:Brand:IconFile", "/nowhere/icon.png", "Setup__Brand__IconFile")]
    [InlineData("Setup:Brand:IconFile", "text", "Setup__Brand__IconFile")]
    [InlineData("Setup:Brand:IconFile", "empty", "Setup__Brand__IconFile")]
    [InlineData("Setup:Brand:Icon", "not base64!", "Setup__Brand__Icon")]
    [InlineData("Setup:Brand:Icon", "bm90IGEgcG5n", "Setup__Brand__Icon")]
    [InlineData("Setup:Brand:Icon", "both", "Setup__Brand__Icon")]
    public void ARefusedValueStopsTheStartNamingTheVariable(string key, string value, string variable)
    {
        if (value == "both")
        {
            using var both = Factory(("Setup:Brand:IconFile", IconFile(RedSquare(8))),
                (key, Convert.ToBase64String(Png.Encode(RedSquare(8)))));
            var refused = Assert.ThrowsAny<Exception>(() => both.Server);
            Assert.StartsWith(variable + ":", (refused as ConfigException ?? refused.InnerException as ConfigException)?.Message ?? refused.Message);
            return;
        }
        if (value == "text")
            File.WriteAllText(value = Path.Combine(_dir, "icon.png"), "not a png at all");
        else if (value == "empty")
            value = IconFile(new Rgba(8, 8, new byte[8 * 8 * 4]));
        using var factory = Factory((key, value));
        var error = Assert.ThrowsAny<Exception>(() => factory.Server);
        var message = (error as ConfigException ?? error.InnerException as ConfigException)?.Message ?? error.Message;
        Assert.StartsWith(variable + ":", message);
    }

    [Fact]
    public void AnEncodedImageReadsBackTheSame()
    {
        var random = new Random(5250);
        var pixels = new byte[37 * 23 * 4];
        random.NextBytes(pixels);
        var image = new Rgba(37, 23, pixels);
        var back = Png.Decode(Png.Encode(image));
        Assert.Equal((37, 23), (back.Width, back.Height));
        Assert.Equal(pixels, back.Pixels);
    }

    /// <summary>A PNG of any colour type and depth, written plainly (no filters) for the reader to read.</summary>
    private static byte[] RawPng(int width, int height, int type, int depth, Func<int, int, int[]> samples,
        byte[]? palette = null, byte[]? transparency = null, bool interlaced = false)
    {
        using var raw = new MemoryStream();
        (int X, int Y, int Dx, int Dy)[] passes = interlaced
            ? [(0, 0, 8, 8), (4, 0, 8, 8), (0, 4, 4, 8), (2, 0, 4, 4), (0, 2, 2, 4), (1, 0, 2, 2), (0, 1, 1, 2)]
            : [(0, 0, 1, 1)];
        foreach (var (px, py, dx, dy) in passes)
            for (var y = py; y < height; y += dy)
            {
                if (px >= width) break;
                raw.WriteByte(0);
                var bits = new List<int>();
                for (var x = px; x < width; x += dx)
                    foreach (var sample in samples(x, y))
                        for (var bit = depth - 1; bit >= 0; bit--)
                            bits.Add(sample >> bit & 1);
                while (bits.Count % 8 != 0) bits.Add(0);
                for (var i = 0; i < bits.Count; i += 8)
                    raw.WriteByte((byte)Enumerable.Range(0, 8).Sum(b => bits[i + b] << (7 - b)));
            }
        using var compressed = new MemoryStream();
        using (var z = new ZLibStream(compressed, CompressionLevel.Fastest, leaveOpen: true)) z.Write(raw.ToArray());

        using var png = new MemoryStream();
        png.Write([0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a]);
        void Chunk(string name, byte[] body)
        {
            var length = new byte[4];
            BinaryPrimitives.WriteUInt32BigEndian(length, (uint)body.Length);
            png.Write(length);
            png.Write(System.Text.Encoding.ASCII.GetBytes(name));
            png.Write(body);
            png.Write(new byte[4]); // the reader doesn't check CRCs
        }
        var header = new byte[13];
        BinaryPrimitives.WriteUInt32BigEndian(header, (uint)width);
        BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(4), (uint)height);
        header[8] = (byte)depth;
        header[9] = (byte)type;
        header[12] = (byte)(interlaced ? 1 : 0);
        Chunk("IHDR", header);
        if (palette is not null) Chunk("PLTE", palette);
        if (transparency is not null) Chunk("tRNS", transparency);
        Chunk("IDAT", compressed.ToArray());
        Chunk("IEND", []);
        return png.ToArray();
    }

    [Fact]
    public void EveryColourTypeAndDepthReadsAsRgba()
    {
        // 1-bit grey: a checkerboard.
        var grey = Png.Decode(RawPng(5, 3, 0, 1, (x, y) => [(x + y) % 2]));
        Assert.Equal([0, 0, 0, 255], Pixel(grey, 0, 0));
        Assert.Equal([255, 255, 255, 255], Pixel(grey, 1, 0));

        // 16-bit grey with a transparent value.
        var deep = Png.Decode(RawPng(2, 1, 0, 16, (x, _) => [x == 0 ? 0x8000 : 0x1234], transparency: [0x12, 0x34]));
        Assert.Equal([0x80, 0x80, 0x80, 255], Pixel(deep, 0, 0));
        Assert.Equal(0, Pixel(deep, 1, 0)[3]);

        // 2-bit palette with alpha for its first entry.
        var indexed = Png.Decode(RawPng(4, 1, 3, 2, (x, _) => [x % 3],
            palette: [10, 20, 30, 40, 50, 60, 70, 80, 90], transparency: [128]));
        Assert.Equal([10, 20, 30, 128], Pixel(indexed, 0, 0));
        Assert.Equal([70, 80, 90, 255], Pixel(indexed, 2, 0));

        // 8-bit RGB with a transparent colour, grey with alpha, and 16-bit RGBA.
        var rgb = Png.Decode(RawPng(2, 1, 2, 8, (x, _) => x == 0 ? [1, 2, 3] : [4, 5, 6], transparency: [0, 4, 0, 5, 0, 6]));
        Assert.Equal([1, 2, 3, 255], Pixel(rgb, 0, 0));
        Assert.Equal(0, Pixel(rgb, 1, 0)[3]);
        Assert.Equal([9, 9, 9, 99], Pixel(Png.Decode(RawPng(1, 1, 4, 8, (_, _) => [9, 99])), 0, 0));
        Assert.Equal([0x11, 0x22, 0x33, 0x44],
            Pixel(Png.Decode(RawPng(1, 1, 6, 16, (_, _) => [0x1100, 0x2200, 0x3300, 0x4400])), 0, 0));
    }

    [Fact]
    public void AnInterlacedImageReadsAsItsPlainTwin()
    {
        Func<int, int, int[]> colours = (x, y) => [x * 20, y * 20, (x + y) * 10, 255 - x - y];
        var plain = Png.Decode(RawPng(11, 9, 6, 8, colours));
        var interlaced = Png.Decode(RawPng(11, 9, 6, 8, colours, interlaced: true));
        Assert.Equal(plain.Pixels, interlaced.Pixels);
        Assert.Equal([40, 60, 50, 250], Pixel(plain, 2, 3));
    }

    [Fact]
    public void AnImageTooBigOrDamagedIsRefused()
    {
        Assert.Throws<Png.FormatException>(() => Png.Decode(RawPng(Png.MaxSide + 1, 1, 0, 1, (_, _) => [0])));
        var png = RawPng(4, 4, 6, 8, (_, _) => [1, 2, 3, 4]);
        Assert.Throws<Png.FormatException>(() => Png.Decode(png[..^20]));
        Assert.Throws<Png.FormatException>(() => Png.Decode("not a png"u8.ToArray()));
    }
}
