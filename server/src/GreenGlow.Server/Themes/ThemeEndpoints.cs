using System.Text.Json;
using GreenGlow.Server.Configuration;
using GreenGlow.Server.Data;
using Microsoft.EntityFrameworkCore;

namespace GreenGlow.Server.Themes;

/// <summary>
/// /api/themes: the themes users may pick. /api/admin/themes: administrators add, change and
/// remove themes, and hide or show the built-in ones.
/// </summary>
public static class ThemeEndpoints
{
    /// <param name="Hidden">For a built-in theme, the only thing that changes.</param>
    public sealed record ThemeRequest(
        string? Name,
        string? Color,
        Dictionary<string, string?>? Light,
        Dictionary<string, string?>? Dark,
        bool? Hidden = null);

    public static void MapThemeEndpoints(this RouteGroupBuilder api)
    {
        api.MapGet("/themes", async (ThemeCatalog catalog) =>
            Results.Json(new { themes = (await catalog.VisibleAsync()).Select(Json) }));
    }

    public static void MapThemeAdminEndpoints(this RouteGroupBuilder admin)
    {
        admin.MapGet("/themes", async (ThemeCatalog catalog) =>
            Results.Json(new { themes = (await catalog.AllAsync()).Select(Json) }));

        admin.MapPost("/themes", async (ThemeRequest request, IDbContextFactory<GreenGlowDb> dbs, ThemeCatalog catalog,
            TimeProvider clock) =>
        {
            await using var db = await dbs.CreateDbContextAsync();
            var theme = new ColorTheme { Name = "", Color = "", CreatedAt = clock.GetUtcNow() };
            if (await ApplyAsync(theme, request with { Name = request.Name ?? "", Color = request.Color ?? "" }, db) is { } problem)
                return problem;
            theme.UpdatedAt = clock.GetUtcNow();
            db.Themes.Add(theme);
            await db.SaveChangesAsync();
            return Results.Json(Json(ThemeCatalog.Describe(theme)), statusCode: StatusCodes.Status201Created);
        });

        admin.MapPut("/themes/{id}", async (string id, ThemeRequest request, IDbContextFactory<GreenGlowDb> dbs,
            ThemeCatalog catalog, SettingsStore settings, TimeProvider clock) =>
        {
            if (ThemeCatalog.BuiltIn.Any(b => b.Id == id))
            {
                if (request.Name is not null || request.Color is not null || request.Light is not null || request.Dark is not null)
                    return Problem("builtin", "A built-in theme can't be changed; add a theme of your own instead.");
                if (request.Hidden is not { } hide) return Problem("hidden", "Say whether to hide the theme.");
                if (hide && !ThemeCatalog.CanHide(id))
                    return Problem("hidden", "Classic and Green can't be hidden: they are what a session falls back to.");
                var hidden = catalog.HiddenBuiltIns().ToHashSet();
                if (hide) hidden.Add(id);
                else hidden.Remove(id);
                await settings.SetTextAsync(new Dictionary<string, string?>
                {
                    [ThemeCatalog.HiddenKey] = hidden.Count == 0
                        ? null
                        : string.Join(',', ThemeCatalog.BuiltIn.Select(b => b.Id).Where(hidden.Contains)),
                });
                return Results.Json(Json((await catalog.AllAsync()).First(t => t.Id == id)));
            }
            if (!Guid.TryParse(id, out var key)) return Results.NotFound();
            if (request.Hidden is not null) return Problem("hidden", "Remove a theme you added instead of hiding it.");
            await using var db = await dbs.CreateDbContextAsync();
            var theme = await db.Themes.FindAsync(key);
            if (theme is null) return Results.NotFound();
            if (await ApplyAsync(theme, request, db) is { } problem) return problem;
            theme.UpdatedAt = clock.GetUtcNow();
            await db.SaveChangesAsync();
            return Results.Json(Json(ThemeCatalog.Describe(theme)));
        });

        // Connections and saved sessions in it go back to their default, one row at a time so
        // each change reaches the other nodes.
        admin.MapDelete("/themes/{id}", async (string id, IDbContextFactory<GreenGlowDb> dbs) =>
        {
            if (ThemeCatalog.BuiltIn.Any(b => b.Id == id))
                return Problem("builtin", "A built-in theme can't be removed; hide it instead.");
            if (!Guid.TryParse(id, out var key)) return Results.NotFound();
            await using var db = await dbs.CreateDbContextAsync();
            var theme = await db.Themes.FindAsync(key);
            if (theme is null) return Results.NotFound();
            var name = key.ToString();
            foreach (var connection in await db.Connections.Where(c => c.Theme == name).ToListAsync()) connection.Theme = null;
            foreach (var saved in await db.SavedSessions.Where(s => s.Theme == name).ToListAsync()) saved.Theme = null;
            db.Themes.Remove(theme);
            await db.SaveChangesAsync();
            return Results.NoContent();
        });
    }

    /// <summary>Applies what the request gives to a theme an administrator added.</summary>
    private static async Task<IResult?> ApplyAsync(ColorTheme theme, ThemeRequest request, GreenGlowDb db)
    {
        if (request.Name is not null)
        {
            var name = request.Name.Trim();
            if (name.Length is 0 or > ThemeCatalog.MaxName || name.Any(char.IsControl))
                return Problem("name", $"A theme's name is 1 to {ThemeCatalog.MaxName} characters.");
            if (ThemeCatalog.BuiltIn.Any(b => string.Equals(b.Name, name, StringComparison.OrdinalIgnoreCase))
                || await db.Themes.AnyAsync(t => t.Id != theme.Id && t.Name == name))
                return Results.Conflict(new { error = "name-taken", message = $"There is already a theme called {name}." });
            theme.Name = name;
        }
        if (request.Color is not null)
            theme.Color = SystemColor.Parse(request.Color) ?? "";
        if (theme.Color.Length == 0) return Problem("color", "The base colour must be #rrggbb.");
        if (request.Light is not null)
        {
            if (ThemeCatalog.Valid(request.Light) is not { } light) return Problem("light", InvalidColors);
            theme.Light = JsonSerializer.Serialize(light);
        }
        if (request.Dark is not null)
        {
            if (ThemeCatalog.Valid(request.Dark) is not { } dark) return Problem("dark", InvalidColors);
            theme.Dark = JsonSerializer.Serialize(dark);
        }
        return null;
    }

    private const string InvalidColors = "Each fine-tuned colour must be one the theme can set, as #rrggbb.";

    private static IResult Problem(string field, string message) => Results.BadRequest(new { error = field, message });

    private static object Json(ThemeInfo theme) => new
    {
        id = theme.Id,
        name = theme.Name,
        color = theme.Color,
        light = theme.Light,
        dark = theme.Dark,
        builtIn = theme.BuiltIn,
        hidden = theme.Hidden,
    };
}
