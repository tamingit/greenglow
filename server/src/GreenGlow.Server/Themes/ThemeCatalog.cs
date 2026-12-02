using System.Text.Json;
using GreenGlow.Server.Configuration;
using GreenGlow.Server.Data;
using Microsoft.EntityFrameworkCore;

namespace GreenGlow.Server.Themes;

/// <summary>A theme as the page gets it.</summary>
/// <param name="Id">A built-in's name ("green"), or a ColorTheme's ID.</param>
/// <param name="Color">The base colour (#rrggbb); null for Classic, which has none.</param>
/// <param name="Light">Fine-tuned colours for the light palette, token to #rrggbb.</param>
/// <param name="Dark">The same for the dark palette.</param>
public sealed record ThemeInfo(
    string Id,
    string Name,
    string? Color,
    IReadOnlyDictionary<string, string> Light,
    IReadOnlyDictionary<string, string> Dark,
    bool BuiltIn,
    bool Hidden);

/// <summary>
/// The colour themes: the built-in ones, which an administrator may hide, then the ones
/// administrators added (ColorTheme). The page derives each theme's light and dark palette from
/// its base colour (packages/web/src/palettes.ts); Classic is ACS's own colours and has none.
/// </summary>
public sealed class ThemeCatalog(IDbContextFactory<GreenGlowDb> dbs, SettingsStore settings)
{
    public const string Classic = "classic";
    public const string Green = "green";

    /// <summary>Built-in themes hidden by an administrator: their names, comma-separated.</summary>
    public const string HiddenKey = "Themes.Hidden";

    public const int MaxName = 40;

    /// <summary>The colours a theme may fine-tune. Keep in step with THEME_TOKENS in packages/web/src/themes.ts.</summary>
    public static readonly IReadOnlySet<string> Tokens = new HashSet<string>(StringComparer.Ordinal)
    {
        "--term-bg", "--term-green", "--term-white", "--term-red", "--term-turquoise", "--term-yellow",
        "--term-pink", "--term-blue", "--term-cursor", "--term-rule-line", "--term-status",
        "--gh-field", "--gh-field-ink", "--gh-focus",
    };

    /// <summary>
    /// The built-in themes, in the order the page lists them. Green is GreenGlow (light) and
    /// Night Shift (dark). Keep the colours in step with BUILT_IN in packages/web/src/palettes.ts.
    /// </summary>
    public static readonly IReadOnlyList<(string Id, string Name, string? Color)> BuiltIn =
    [
        (Classic, "Classic", null),
        (Green, "Green", "#1d4d2c"),
        ("blue", "Blue", "#1f5fae"),
        ("teal", "Teal", "#0f766e"),
        ("purple", "Purple", "#6b3fa0"),
        ("pink", "Pink", "#b83280"),
        ("red", "Red", "#b3261e"),
        ("orange", "Orange", "#c2561a"),
        ("gray", "Gray", "#4b5563"),
    ];

    /// <summary>Classic and Green are the fallbacks and can't be hidden.</summary>
    public static bool CanHide(string id) => id is not (Classic or Green);

    public IReadOnlySet<string> HiddenBuiltIns() =>
        (settings.Text(HiddenKey) ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(id => BuiltIn.Any(b => b.Id == id) && CanHide(id)).ToHashSet(StringComparer.Ordinal);

    /// <summary>Every theme, hidden built-ins included (marked), built-ins first.</summary>
    public async Task<List<ThemeInfo>> AllAsync()
    {
        var hidden = HiddenBuiltIns();
        var themes = BuiltIn.Select(b => new ThemeInfo(b.Id, b.Name, b.Color, Empty, Empty, true, hidden.Contains(b.Id))).ToList();
        await using var db = await dbs.CreateDbContextAsync();
        var added = await db.Themes.AsNoTracking().ToListAsync();
        themes.AddRange(added.OrderBy(t => t.Name, StringComparer.OrdinalIgnoreCase).Select(Describe));
        return themes;
    }

    /// <summary>The themes users may pick.</summary>
    public async Task<List<ThemeInfo>> VisibleAsync() => (await AllAsync()).Where(t => !t.Hidden).ToList();

    /// <summary>Whether a theme of this ID exists and isn't hidden.</summary>
    public async Task<bool> IsVisibleAsync(string id) => (await VisibleAsync()).Any(t => t.Id == id);

    public static ThemeInfo Describe(ColorTheme theme) =>
        new(theme.Id.ToString(), theme.Name, theme.Color, Colors(theme.Light), Colors(theme.Dark), false, false);

    private static readonly IReadOnlyDictionary<string, string> Empty = new Dictionary<string, string>();

    /// <summary>A stored palette's colours; anything that isn't a known token and #rrggbb is dropped.</summary>
    public static IReadOnlyDictionary<string, string> Colors(string json)
    {
        try
        {
            var parsed = JsonSerializer.Deserialize<Dictionary<string, string>>(json) ?? [];
            return Valid(parsed.ToDictionary(c => c.Key, c => (string?)c.Value)) ?? Empty;
        }
        catch (JsonException)
        {
            return Empty;
        }
    }

    /// <summary>The colours if every one is a known token and #rrggbb, lowercased; else null.</summary>
    public static Dictionary<string, string>? Valid(IReadOnlyDictionary<string, string?>? colors)
    {
        var valid = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (token, value) in colors ?? new Dictionary<string, string?>())
        {
            if (!Tokens.Contains(token) || SystemColor.Parse(value) is not { } color) return null;
            valid[token] = color;
        }
        return valid;
    }
}
