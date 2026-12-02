using GreenGlow.Server.Auth;
using GreenGlow.Server.Data;
using GreenGlow.Server.People;
using Microsoft.EntityFrameworkCore;

namespace GreenGlow.Server.Extensions;

/// <summary>
/// Which extensions act for a user on a connection: those enabled for it in their present build
/// (an enabling is for the build reviewed), for the user or a group of theirs; with no grants,
/// for administrators only. Administrators get every enabled one.
/// </summary>
public sealed class ExtensionAccess(IDbContextFactory<GreenGlowDb> dbs, ExtensionCatalog catalog, Access access, UserStore users)
{
    public async Task<IReadOnlyList<AvailableExtension>> ActiveAsync(CurrentUser user, string connection, CancellationToken cancel = default)
    {
        // What another node stored since the last look counts already.
        await catalog.RefreshAsync(cancel);
        if (!catalog.All.Any(e => e.Loaded)) return [];
        await using var db = await dbs.CreateDbContextAsync(cancel);
        var enabled = await db.ExtensionEnablements.AsNoTracking().Include(e => e.Grants)
            .Where(e => e.Connection!.Name == connection).ToListAsync(cancel);
        if (enabled.Count == 0) return [];
        var admin = (await users.FindAsync(user.Id))?.IsAdmin == true;
        var groups = enabled.Any(e => e.Grants.Any(g => g.PrincipalType == PrincipalType.Group))
            ? await access.GroupsAsync(user.Id, cancel)
            : new HashSet<string>();
        return enabled
            .Where(e => admin || e.Grants.Any(g => g.PrincipalType == PrincipalType.User ? g.PrincipalId == user.Id : groups.Contains(g.PrincipalId)))
            .Select(e => catalog.Find(e.Extension) is { } found && found.Fingerprint == e.Fingerprint ? found : null)
            .OfType<AvailableExtension>()
            .ToList();
    }
}

/// <summary>
/// /api/admin/extensions: the extensions in this server's image, what each declares, and where
/// each is enabled and for whom. An administrator reviews the declarations (they can't be edited:
/// they are the extension's) and enables it per connection, for users and groups.
/// </summary>
public static class ExtensionEndpoints
{
    public sealed record Grant(string? Type, string? Id, string? Name);

    public sealed record EnableRequest(List<Grant>? Grants);

    public static void MapExtensionEndpoints(this RouteGroupBuilder admin)
    {
        admin.MapGet("/extensions", async (ExtensionCatalog catalog, IDbContextFactory<GreenGlowDb> dbs) =>
        {
            await catalog.RefreshAsync();
            await using var db = await dbs.CreateDbContextAsync();
            var enablements = await db.ExtensionEnablements.AsNoTracking().Include(e => e.Grants).Include(e => e.Connection).ToListAsync();
            var connections = await db.Connections.AsNoTracking().OrderBy(c => c.SortOrder).ThenBy(c => c.Name)
                .Select(c => new { id = c.Id, name = c.Name, label = c.Label }).ToListAsync();
            return Results.Json(new
            {
                connections,
                extensions = catalog.All.Select(e => new
                {
                    id = e.Manifest?.Id,
                    version = e.Manifest?.Version,
                    // Who or what stored this package: an administrator, or a node's folder.
                    source = e.Source,
                    loaded = e.Loaded,
                    problems = e.Problems,
                    fingerprint = e.Fingerprint,
                    manifest = e.Manifest,
                    enabled = enablements.Where(x => x.Extension == e.Manifest?.Id).Select(x => new
                    {
                        connectionId = x.ConnectionId,
                        connection = x.Connection!.Label,
                        // Enabled for another build: it doesn't run until enabled again.
                        current = x.Fingerprint == e.Fingerprint,
                        enabledBy = x.EnabledBy,
                        enabledAt = x.EnabledAt,
                        grants = x.Grants.OrderBy(g => g.PrincipalType).ThenBy(g => g.DisplayName).Select(g => new
                        {
                            type = g.PrincipalType == PrincipalType.Group ? "group" : "user",
                            id = g.PrincipalId,
                            name = g.DisplayName,
                        }),
                    }),
                }),
            });
        });

        // A .ggx package, as the request's body: checked, loaded once to be sure it runs, then stored for
        // every node, replacing the extension's package if it has one (an older version too: a rollback).
        admin.MapPost("/extensions", async (HttpContext context, ExtensionCatalog catalog, ExtensionOptions options) =>
        {
            var most = options.MaxPackageMegabytes * 1024L * 1024;
            if (context.Request.ContentLength > most)
                return Results.BadRequest(new { error = "package", message = $"A package is at most {options.MaxPackageMegabytes} MB." });
            using var body = new MemoryStream();
            await context.Request.Body.CopyToAsync(body);
            if (body.Length > most)
                return Results.BadRequest(new { error = "package", message = $"A package is at most {options.MaxPackageMegabytes} MB." });
            var files = ExtensionCatalog.Read(body.ToArray());
            var loaded = ExtensionCatalog.Load(files, "upload");
            if (!loaded.Loaded)
                return Results.BadRequest(new { error = "package", message = "The package can't be used: " + string.Join("; ", loaded.Problems) });
            var who = CurrentUser.From(context.User)!.Upn;
            var outcome = await catalog.StoreAsync(files, who, onlyIfNewer: false);
            await catalog.RefreshAsync();
            return Results.Json(new { id = files.Manifest!.Id, version = files.Manifest.Version, outcome });
        }).DisableAntiforgery().WithMetadata(new Microsoft.AspNetCore.Mvc.RequestSizeLimitAttribute(100L * 1024 * 1024));

        admin.MapDelete("/extensions/{id}", async (string id, ExtensionCatalog catalog) =>
        {
            if (!await catalog.RemoveAsync(id)) return Results.NotFound();
            await catalog.RefreshAsync();
            return Results.NoContent();
        });

        // Enables the present build for a connection, for these users and groups (none: administrators only).
        admin.MapPut("/extensions/{id}/connections/{connectionId:guid}", async (string id, Guid connectionId, EnableRequest request,
            HttpContext context, ExtensionCatalog catalog, IDbContextFactory<GreenGlowDb> dbs, TimeProvider clock) =>
        {
            if (catalog.Find(id) is not { } extension) return Results.NotFound(new { error = "extension", message = "No such extension is loaded." });
            var grants = new List<ExtensionGrant>();
            foreach (var g in request.Grants ?? [])
            {
                var type = g.Type?.Trim().ToLowerInvariant() switch { "user" => PrincipalType.User, "group" => PrincipalType.Group, _ => (PrincipalType?)null };
                if (type is null || !Guid.TryParse(g.Id, out var principal))
                    return Results.BadRequest(new { error = "grants", message = "Pick each user or group from the directory." });
                if (grants.Any(x => x.PrincipalType == type && x.PrincipalId == principal.ToString())) continue;
                grants.Add(new ExtensionGrant
                {
                    PrincipalType = type.Value,
                    PrincipalId = principal.ToString(),
                    DisplayName = (g.Name ?? "").Trim() is { Length: > 0 and <= 256 } name ? name : principal.ToString(),
                });
            }
            await using var db = await dbs.CreateDbContextAsync();
            if (!await db.Connections.AnyAsync(c => c.Id == connectionId)) return Results.NotFound();
            var row = await db.ExtensionEnablements.Include(e => e.Grants)
                .FirstOrDefaultAsync(e => e.Extension == id && e.ConnectionId == connectionId);
            if (row is null)
            {
                row = new ExtensionEnablement { Extension = id, ConnectionId = connectionId, Fingerprint = "" };
                db.ExtensionEnablements.Add(row);
            }
            // One row at a time, so each change reaches the other nodes.
            db.ExtensionGrants.RemoveRange(row.Grants);
            row.Grants = grants;
            row.Fingerprint = extension.Fingerprint;
            row.EnabledBy = CurrentUser.From(context.User)!.Upn;
            row.EnabledAt = clock.GetUtcNow();
            await db.SaveChangesAsync();
            return Results.NoContent();
        });

        admin.MapDelete("/extensions/{id}/connections/{connectionId:guid}", async (string id, Guid connectionId, IDbContextFactory<GreenGlowDb> dbs) =>
        {
            await using var db = await dbs.CreateDbContextAsync();
            var row = await db.ExtensionEnablements.Include(e => e.Grants).FirstOrDefaultAsync(e => e.Extension == id && e.ConnectionId == connectionId);
            if (row is null) return Results.NotFound();
            db.ExtensionEnablements.Remove(row);
            await db.SaveChangesAsync();
            return Results.NoContent();
        });
    }
}
