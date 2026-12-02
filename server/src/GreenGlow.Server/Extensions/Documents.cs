using System.Collections.Concurrent;
using GreenGlow.Server.Auth;

namespace GreenGlow.Server.Extensions;

/// <summary>A document an extension gave a user: a PDF to show in the browser, or a file to download.</summary>
public sealed record GivenDocument(Guid Id, string OwnerId, string Name, string ContentType, byte[] Data, DateTimeOffset Expires)
{
    /// <summary>Shown in the browser's own viewer; anything else downloads.</summary>
    public bool Show => ContentType == "application/pdf";
}

/// <summary>
/// "Give this to the user": documents extensions hand over, kept in memory for their owner for a
/// while and served at /api/documents/{id}. The owner's page opens a PDF in a new tab (a new
/// window in the installed app) and downloads anything else. Never logged.
/// </summary>
public sealed class Documents(TimeProvider clock)
{
    public static readonly TimeSpan KeepFor = TimeSpan.FromMinutes(15);

    /// <summary>The most a document may be.</summary>
    public const int MaxBytes = 200 * 1024 * 1024;

    private readonly ConcurrentDictionary<Guid, GivenDocument> _documents = new();

    public GivenDocument Keep(string ownerId, string name, string contentType, byte[] data)
    {
        if (data.Length > MaxBytes) throw new ArgumentException("The document is too big to give.");
        var now = clock.GetUtcNow();
        foreach (var (id, old) in _documents)
            if (old.Expires <= now) _documents.TryRemove(id, out _);
        var document = new GivenDocument(Guid.NewGuid(), ownerId, name, contentType, data, now + KeepFor);
        _documents[document.Id] = document;
        return document;
    }

    /// <summary>A document, for its owner only, while it is kept.</summary>
    public GivenDocument? Find(Guid id, string userId) =>
        _documents.TryGetValue(id, out var d) && d.OwnerId == userId && d.Expires > clock.GetUtcNow() ? d : null;

    public static void MapDocumentEndpoints(RouteGroupBuilder api) =>
        api.MapGet("/documents/{id:guid}", (Guid id, HttpContext context, Documents documents) =>
        {
            var user = CurrentUser.From(context.User)!;
            if (documents.Find(id, user.Id) is not { } document) return Results.NotFound();
            var safe = new string(document.Name.Where(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '_').ToArray());
            context.Response.Headers.ContentDisposition =
                $"{(document.Show ? "inline" : "attachment")}; filename=\"{(safe.Length > 0 ? safe : "document")}\"";
            return Results.Bytes(document.Data, document.Show ? "application/pdf" : "application/octet-stream");
        });
}
