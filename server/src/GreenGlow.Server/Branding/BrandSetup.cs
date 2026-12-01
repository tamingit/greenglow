using GreenGlow.Server.Configuration;
using GreenGlow.Server.Data;

namespace GreenGlow.Server.Branding;

/// <summary>
/// The brand from the environment (Setup__Brand__*), for a compose file: applied once, at a
/// start where no brand has ever been saved on this server or its cluster. After that the admin
/// page (Branding) is the source of truth, and these are ignored, as Setup__* is.
/// </summary>
public sealed class BrandSetupOptions
{
    public string? Name { get; set; }
    public string? ShortName { get; set; }

    /// <summary>#rrggbb.</summary>
    public string? Color { get; set; }

    /// <summary>A square PNG, best with a transparent background and 512 pixels or more across.</summary>
    public string? IconFile { get; set; }

    /// <summary>
    /// The same PNG as base64, for a compose file that carries everything: a data: URL prefix
    /// and white space (YAML's line breaks) are allowed. Not with IconFile.
    /// </summary>
    public string? Icon { get; set; }

    public bool IsEmpty =>
        string.IsNullOrWhiteSpace(Name) && string.IsNullOrWhiteSpace(ShortName)
        && string.IsNullOrWhiteSpace(Color) && string.IsNullOrWhiteSpace(IconFile) && string.IsNullOrWhiteSpace(Icon);
}

public sealed class BrandSetup(BrandStore brands, SettingsStore settings, ILogger<BrandSetup> log)
{
    /// <summary>
    /// Saves Setup__Brand__* when no brand has been saved yet. A value that is refused stops the
    /// start, naming the variable. True when it saved the brand.
    /// </summary>
    public async Task<bool> ApplyEnvironmentAsync(BrandSetupOptions options)
    {
        if (options.IsEmpty) return false;
        // Every save of the brand (here or on the admin page) sets its version.
        if (settings.Text(BrandKeys.Version) is not null)
        {
            log.LogInformation("Setup__Brand__* is ignored: a brand has been saved already; change it on the admin page (Branding)");
            return false;
        }

        var values = new Dictionary<string, string?>();
        if (!string.IsNullOrWhiteSpace(options.Name))
            values[BrandKeys.Name] = BrandKeys.ParseName(options.Name, BrandKeys.MaxName)
                ?? throw new ConfigException($"Setup__Brand__Name: a name is up to {BrandKeys.MaxName} characters.");
        if (!string.IsNullOrWhiteSpace(options.ShortName))
            values[BrandKeys.ShortName] = BrandKeys.ParseName(options.ShortName, BrandKeys.MaxShortName)
                ?? throw new ConfigException($"Setup__Brand__ShortName: a short name is up to {BrandKeys.MaxShortName} characters.");
        string? color = null;
        if (!string.IsNullOrWhiteSpace(options.Color))
            values[BrandKeys.Color] = color = BrandKeys.ParseColor(options.Color)
                ?? throw new ConfigException("Setup__Brand__Color: a colour is #rrggbb, such as #1d4d2c.");
        byte[]? source = null;
        string variable = "", described = "";
        if (!string.IsNullOrWhiteSpace(options.IconFile) && !string.IsNullOrWhiteSpace(options.Icon))
            throw new ConfigException("Setup__Brand__Icon: give the icon as Setup__Brand__Icon or Setup__Brand__IconFile, not both.");
        if (!string.IsNullOrWhiteSpace(options.IconFile))
        {
            (variable, described) = ("Setup__Brand__IconFile", options.IconFile);
            try
            {
                source = File.ReadAllBytes(options.IconFile);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                throw new ConfigException($"{variable}: {options.IconFile} can't be read ({error.Message}).");
            }
        }
        else if (!string.IsNullOrWhiteSpace(options.Icon))
        {
            (variable, described) = ("Setup__Brand__Icon", "the image");
            source = FromBase64(options.Icon)
                ?? throw new ConfigException($"{variable}: it isn't base64. Give a PNG as base64, such as the output of base64 -w0 icon.png.");
        }
        if (source is not null)
            foreach (var (file, png) in IconsFrom(source, variable, described, color ?? Brand.DefaultColor))
                values[BrandKeys.Icon(file)] = Convert.ToBase64String(png);

        // The defaults are kept as no value, as the admin page keeps them.
        if (values.GetValueOrDefault(BrandKeys.Name) == Brand.DefaultName) values[BrandKeys.Name] = null;
        if (values.GetValueOrDefault(BrandKeys.ShortName) == Brand.DefaultShortName) values[BrandKeys.ShortName] = null;
        if (values.GetValueOrDefault(BrandKeys.Color) == Brand.DefaultColor) values[BrandKeys.Color] = null;

        await brands.SaveAsync(values);
        log.LogWarning("branded from the environment (Setup__Brand__*): later changes are made on the admin page");
        return true;
    }

    /// <summary>Base64, perhaps as a data: URL and broken over lines; null when it isn't base64.</summary>
    private static byte[]? FromBase64(string text)
    {
        var comma = text.IndexOf(',');
        if (text.TrimStart().StartsWith("data:", StringComparison.OrdinalIgnoreCase) && comma >= 0) text = text[(comma + 1)..];
        var bare = string.Concat(text.Where(c => !char.IsWhiteSpace(c)));
        try
        {
            return bare.Length > 0 ? Convert.FromBase64String(bare) : null;
        }
        catch (FormatException)
        {
            return null;
        }
    }

    private static Dictionary<string, byte[]> IconsFrom(byte[] bytes, string variable, string path, string color)
    {
        Rgba image;
        try
        {
            image = Png.Decode(bytes);
        }
        catch (Png.FormatException error)
        {
            throw new ConfigException($"{variable}: {path}: {error.Message} Give a PNG.");
        }
        Dictionary<string, byte[]> icons;
        try
        {
            icons = BrandIconArt.Render(image, color);
        }
        catch (ArgumentException error)
        {
            throw new ConfigException($"{variable}: {path}: {error.Message}");
        }
        foreach (var (file, png) in icons)
            if (BrandIcons.Problem(png, BrandIcons.Sizes[file]) is { } problem)
                throw new ConfigException($"{variable}: the {file} drawn from {path} {problem}");
        return icons;
    }
}

/// <summary>
/// Draws the icon files from one image, as the admin page does (src/admin/branding.ts): the
/// artwork trimmed of transparent edges, centred, and the brand colour behind it where a
/// platform wants no transparency.
/// </summary>
public static class BrandIconArt
{
    private readonly record struct Drawing(int Size, double Fill, bool Background);

    /// <summary>Keep in step with RENDERS in packages/web/src/admin/branding.ts.</summary>
    private static readonly Dictionary<string, Drawing> Renders = new()
    {
        ["favicon-32.png"] = new(32, 1, false),
        ["icon-192.png"] = new(192, 0.96, false),
        ["icon-512.png"] = new(512, 0.96, false),
        // Maskable: the platform crops to a circle or squircle; keep the artwork in the safe zone.
        ["icon-maskable-512.png"] = new(512, 0.72, true),
        // iOS draws its own rounded corners and shows transparency as black.
        ["apple-touch-icon.png"] = new(180, 0.86, true),
    };

    public static Dictionary<string, byte[]> Render(Rgba image, string color)
    {
        var (left, top, width, height) = Artwork(image);
        var background = (
            R: Convert.ToInt32(color[1..3], 16) / 255.0,
            G: Convert.ToInt32(color[3..5], 16) / 255.0,
            B: Convert.ToInt32(color[5..7], 16) / 255.0);
        // The artwork in premultiplied floating point, which resampling needs (Png.MaxSide bounds it).
        var art = new float[width * height * 4];
        for (var y = 0; y < height; y++)
            for (var x = 0; x < width; x++)
            {
                var from = ((top + y) * image.Width + left + x) * 4;
                var a = image.Pixels[from + 3] / 255f;
                var to = (y * width + x) * 4;
                art[to] = image.Pixels[from] / 255f * a;
                art[to + 1] = image.Pixels[from + 1] / 255f * a;
                art[to + 2] = image.Pixels[from + 2] / 255f * a;
                art[to + 3] = a;
            }

        var icons = new Dictionary<string, byte[]>();
        foreach (var (file, render) in Renders)
        {
            var scale = render.Size * render.Fill / Math.Max(width, height);
            var drawn = Resample(art, width, height, render.Size, scale,
                (render.Size - width * scale) / 2, (render.Size - height * scale) / 2);
            var pixels = new byte[render.Size * render.Size * 4];
            for (var i = 0; i < pixels.Length; i += 4)
            {
                double r = drawn[i], g = drawn[i + 1], b = drawn[i + 2], a = Math.Clamp(drawn[i + 3], 0, 1);
                if (render.Background)
                {
                    (r, g, b) = (r + background.R * (1 - a), g + background.G * (1 - a), b + background.B * (1 - a));
                    a = 1;
                }
                if (a <= 0) continue;
                pixels[i] = Byte(r / a);
                pixels[i + 1] = Byte(g / a);
                pixels[i + 2] = Byte(b / a);
                pixels[i + 3] = Byte(a);
            }
            icons[file] = Png.Encode(new Rgba(render.Size, render.Size, pixels));
        }
        return icons;
    }

    private static byte Byte(double value) => (byte)Math.Round(Math.Clamp(value, 0, 1) * 255);

    /// <summary>The box around every pixel that isn't (nearly) transparent.</summary>
    private static (int Left, int Top, int Width, int Height) Artwork(Rgba image)
    {
        int left = image.Width, top = image.Height, right = -1, bottom = -1;
        for (var y = 0; y < image.Height; y++)
            for (var x = 0; x < image.Width; x++)
                if (image.Pixels[(y * image.Width + x) * 4 + 3] > 8)
                {
                    left = Math.Min(left, x);
                    right = Math.Max(right, x);
                    top = Math.Min(top, y);
                    bottom = Math.Max(bottom, y);
                }
        if (right < 0) throw new ArgumentException("The image is empty: every pixel is transparent.");
        return (left, top, right - left + 1, bottom - top + 1);
    }

    /// <summary>
    /// The artwork drawn at scale, its corner at (offsetX, offsetY), on a square canvas of size:
    /// a tent filter as wide as a source pixel when enlarging and as a target pixel when
    /// shrinking, so every source pixel counts. Outside the artwork is transparent.
    /// </summary>
    private static float[] Resample(float[] art, int width, int height, int size, double scale, double offsetX, double offsetY)
    {
        var across = new float[height * size * 4];
        var columns = Weights(width, size, scale, offsetX);
        for (var y = 0; y < height; y++)
            for (var x = 0; x < size; x++)
                foreach (var (from, weight) in columns[x])
                    for (var c = 0; c < 4; c++)
                        across[(y * size + x) * 4 + c] += art[(y * width + from) * 4 + c] * (float)weight;

        var result = new float[size * size * 4];
        var rows = Weights(height, size, scale, offsetY);
        for (var y = 0; y < size; y++)
            foreach (var (from, weight) in rows[y])
                for (var x = 0; x < size; x++)
                    for (var c = 0; c < 4; c++)
                        result[(y * size + x) * 4 + c] += across[(from * size + x) * 4 + c] * (float)weight;
        return result;
    }

    /// <summary>For each target pixel along one axis: the source pixels that reach it, and how much.</summary>
    private static List<(int From, double Weight)>[] Weights(int length, int size, double scale, double offset)
    {
        var radius = Math.Max(1, 1 / scale);
        var weights = new List<(int, double)>[size];
        for (var t = 0; t < size; t++)
        {
            weights[t] = [];
            var centre = (t + 0.5 - offset) / scale;
            double total = 0;
            for (var s = (int)Math.Floor(centre - radius); s <= (int)Math.Ceiling(centre + radius); s++)
            {
                var weight = Math.Max(0, 1 - Math.Abs(s + 0.5 - centre) / radius);
                // Outside the artwork counts towards the total, as transparency.
                total += weight;
                if (weight > 0 && s >= 0 && s < length) weights[t].Add((s, weight));
            }
            if (total > 0)
                for (var i = 0; i < weights[t].Count; i++)
                    weights[t][i] = (weights[t][i].Item1, weights[t][i].Item2 / total);
        }
        return weights;
    }
}
