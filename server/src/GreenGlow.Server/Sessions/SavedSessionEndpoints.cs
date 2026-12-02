using GreenGlow.Server.Auth;
using GreenGlow.Server.Data;
using GreenGlow.Server.People;
using GreenGlow.Server.Themes;
using Microsoft.EntityFrameworkCore;

namespace GreenGlow.Server.Sessions;

/// <summary>
/// /api/saved-sessions: the sessions a user saved by name, each on a connection they may use,
/// with how it looks and, optionally, one of their saved logins for it and a macro to play once
/// it is signed on. Only the user sees
/// their own. A saved session on a connection they may no longer use isn't listed.
/// </summary>
public static class SavedSessionEndpoints
{
    public const int MaxName = 60;
    public const int MaxPerUser = 100;

    public static readonly string[] RuleLines = ["off", "crosshair", "horizontal", "vertical"];
    public static readonly string[] ScreenSizes = ["scale", "stretch", "fixed"];
    public const int MinFontSize = 8;
    public const int MaxFontSize = 48;

    /// <param name="Login">A saved login's ID; an empty string takes it away.</param>
    /// <param name="Macro">A macro's ID, to play after sign-on; an empty string takes it away.</param>
    public sealed record SavedRequest(
        string? Name,
        string? Connection,
        string? Theme,
        string? RuleLine,
        string? ScreenSize,
        int? FontSize,
        string? Login,
        string? Macro = null);

    public static void MapSavedSessionEndpoints(this RouteGroupBuilder api, bool logins)
    {
        var group = api.MapGroup("/saved-sessions");

        group.MapGet("", async (HttpContext context, Access access, IDbContextFactory<GreenGlowDb> dbs) =>
        {
            var user = CurrentUser.From(context.User)!;
            var allowed = (await access.AllowedAsync(user)).Select(t => t.Name).ToHashSet(StringComparer.Ordinal);
            await using var db = await dbs.CreateDbContextAsync();
            var rows = await db.SavedSessions.AsNoTracking().Include(s => s.Connection)
                .Where(s => s.UserId == user.Id).ToListAsync();
            var users = await LoginUsersAsync(db, user.Id, rows);
            var macros = await MacroNamesAsync(db, user, access, rows);
            return Results.Json(new
            {
                saved = rows.Where(s => allowed.Contains(s.Connection!.Name))
                    .OrderBy(s => s.Name, StringComparer.OrdinalIgnoreCase)
                    .Select(s => Describe(s, users, macros, logins)),
            });
        });

        group.MapPost("", async (SavedRequest request, HttpContext context, Access access, ThemeCatalog themes,
            IDbContextFactory<GreenGlowDb> dbs, TimeProvider clock) =>
        {
            var user = CurrentUser.From(context.User)!;
            await using var db = await dbs.CreateDbContextAsync();
            if (await db.SavedSessions.CountAsync(s => s.UserId == user.Id) >= MaxPerUser)
                return Results.Conflict(new { error = "too-many", message = $"You can keep up to {MaxPerUser} saved sessions." });
            var saved = new SavedSession { UserId = user.Id, Name = "", CreatedAt = clock.GetUtcNow() };
            if (await ApplyAsync(saved, request with { Name = request.Name ?? "", Connection = request.Connection ?? "" },
                    user, access, themes, db, logins) is { } problem)
                return problem;
            saved.UpdatedAt = clock.GetUtcNow();
            db.SavedSessions.Add(saved);
            await db.SaveChangesAsync();
            return Results.Json(await DescribeAsync(db, saved, user, access, logins), statusCode: StatusCodes.Status201Created);
        });

        group.MapPut("/{id:guid}", async (Guid id, SavedRequest request, HttpContext context, Access access,
            ThemeCatalog themes, IDbContextFactory<GreenGlowDb> dbs, TimeProvider clock) =>
        {
            var user = CurrentUser.From(context.User)!;
            await using var db = await dbs.CreateDbContextAsync();
            var saved = await db.SavedSessions.Include(s => s.Connection).FirstOrDefaultAsync(s => s.Id == id && s.UserId == user.Id);
            if (saved is null) return Results.NotFound();
            if (await ApplyAsync(saved, request, user, access, themes, db, logins) is { } problem) return problem;
            saved.UpdatedAt = clock.GetUtcNow();
            await db.SaveChangesAsync();
            return Results.Json(await DescribeAsync(db, saved, user, access, logins));
        });

        group.MapDelete("/{id:guid}", async (Guid id, HttpContext context, IDbContextFactory<GreenGlowDb> dbs) =>
        {
            var user = CurrentUser.From(context.User)!;
            await using var db = await dbs.CreateDbContextAsync();
            var saved = await db.SavedSessions.FirstOrDefaultAsync(s => s.Id == id && s.UserId == user.Id);
            if (saved is null) return Results.NotFound();
            db.SavedSessions.Remove(saved);
            await db.SaveChangesAsync();
            return Results.NoContent();
        });
    }

    private static async Task<IResult?> ApplyAsync(SavedSession saved, SavedRequest request, CurrentUser user, Access access,
        ThemeCatalog themes, GreenGlowDb db, bool logins)
    {
        if (request.Name is not null)
        {
            var name = request.Name.Trim();
            if (name.Length is 0 or > MaxName || name.Any(char.IsControl))
                return Problem("name", $"A saved session's name is 1 to {MaxName} characters.");
            if (await db.SavedSessions.AnyAsync(s => s.UserId == user.Id && s.Id != saved.Id && s.Name == name))
                return Results.Conflict(new { error = "name-taken", message = $"You already have a saved session called {name}." });
            saved.Name = name;
        }
        if (request.Connection is not null)
        {
            // A system this user may not use answers like one that doesn't exist.
            if (await access.FindAsync(user, request.Connection) is null)
                return Results.NotFound(new { error = "unknown-target", message = "No such system." });
            var connection = await db.Connections.FirstAsync(c => c.Name == request.Connection);
            if (connection.Id != saved.ConnectionId)
            {
                saved.ConnectionId = connection.Id;
                saved.Connection = connection;
                // A login belongs to one system.
                saved.LoginId = null;
            }
        }
        if (request.Theme is not null)
        {
            if (request.Theme.Length == 0) saved.Theme = null;
            else if (await themes.IsVisibleAsync(request.Theme)) saved.Theme = request.Theme;
            else return Problem("theme", "There is no such theme.");
        }
        if (request.RuleLine is not null)
        {
            if (!RuleLines.Contains(request.RuleLine)) return Problem("ruleLine", "The rule line is off, crosshair, horizontal or vertical.");
            saved.RuleLine = request.RuleLine;
        }
        if (request.ScreenSize is not null)
        {
            if (!ScreenSizes.Contains(request.ScreenSize)) return Problem("screenSize", "The screen size is scale, stretch or fixed.");
            saved.ScreenSize = request.ScreenSize;
        }
        if (request.FontSize is { } size)
        {
            if (size is < MinFontSize or > MaxFontSize)
                return Problem("fontSize", $"The font size is from {MinFontSize} to {MaxFontSize} pixels.");
            saved.FontSize = size;
        }
        if (request.Login is not null)
        {
            if (request.Login.Length == 0) saved.LoginId = null;
            else if (!logins) return Problem("login", "Saved logins aren't available here.");
            else if (Guid.TryParse(request.Login, out var loginId)
                     && await db.IbmLogins.AnyAsync(l => l.Id == loginId && l.UserId == user.Id && l.ConnectionId == saved.ConnectionId))
                saved.LoginId = loginId;
            else return Problem("login", "That login isn't saved for this system.");
        }
        if (request.Macro is not null)
        {
            if (request.Macro.Length == 0) saved.MacroId = null;
            else if (Guid.TryParse(request.Macro, out var macroId)
                     && await Macros.MacroEndpoints.Visible(db, user, await access.GroupsAsync(user.Id)).AnyAsync(m => m.Id == macroId))
                saved.MacroId = macroId;
            else return Problem("macro", "There is no such macro you may play.");
        }
        return null;
    }

    private static IResult Problem(string field, string message) => Results.BadRequest(new { error = field, message });

    /// <summary>The IBM i user of each saved login the saved sessions name, by login ID.</summary>
    private static async Task<Dictionary<Guid, string>> LoginUsersAsync(GreenGlowDb db, string userId, IEnumerable<SavedSession> rows)
    {
        var ids = rows.Select(s => s.LoginId).OfType<Guid>().Distinct().ToList();
        return ids.Count == 0
            ? []
            : await db.IbmLogins.AsNoTracking().Where(l => l.UserId == userId && ids.Contains(l.Id))
                .ToDictionaryAsync(l => l.Id, l => l.IbmUser);
    }

    /// <summary>The name of each macro the saved sessions play that the user may still play, by ID.</summary>
    private static async Task<Dictionary<Guid, string>> MacroNamesAsync(GreenGlowDb db, CurrentUser user, Access access,
        IEnumerable<SavedSession> rows)
    {
        var ids = rows.Select(s => s.MacroId).OfType<Guid>().Distinct().ToList();
        if (ids.Count == 0) return [];
        return await Macros.MacroEndpoints.Visible(db, user, await access.GroupsAsync(user.Id)).AsNoTracking()
            .Where(m => ids.Contains(m.Id)).ToDictionaryAsync(m => m.Id, m => m.Name);
    }

    private static async Task<object> DescribeAsync(GreenGlowDb db, SavedSession saved, CurrentUser user, Access access, bool logins)
    {
        saved.Connection ??= await db.Connections.FindAsync(saved.ConnectionId);
        return Describe(saved, await LoginUsersAsync(db, saved.UserId, [saved]), await MacroNamesAsync(db, user, access, [saved]), logins);
    }

    /// <summary>A saved login or macro that is gone (or no longer shared), or a login demo mode can't use, is left out.</summary>
    private static object Describe(SavedSession s, IReadOnlyDictionary<Guid, string> users, IReadOnlyDictionary<Guid, string> macros,
        bool logins)
    {
        var ibmUser = logins && s.LoginId is { } login ? users.GetValueOrDefault(login) : null;
        var macroName = s.MacroId is { } macro ? macros.GetValueOrDefault(macro) : null;
        return new
        {
            id = s.Id,
            name = s.Name,
            connection = s.Connection!.Name,
            theme = s.Theme,
            ruleLine = s.RuleLine,
            screenSize = s.ScreenSize,
            fontSize = s.FontSize,
            login = ibmUser is null ? null : s.LoginId,
            ibmUser,
            macro = macroName is null ? null : s.MacroId,
            macroName,
        };
    }
}
