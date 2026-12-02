using System.Text.Json;
using GreenGlow.Engine;
using GreenGlow.Extensions;
using GreenGlow.Server.Configuration;
using GreenGlow.Server.HostServers;
using GreenGlow.Server.Logins;
using GreenGlow.Server.Relay;
using GreenGlow.Server.Sessions;

namespace GreenGlow.Server.Extensions;

/// <summary>
/// A screen as extensions see it: displayed text, and hidden text only outside input fields, so
/// what was typed into a hidden field (a password) is never readable.
/// </summary>
public sealed class ScreenView : IScreen
{
    private readonly string _visible;
    private readonly string _hidden;

    public ScreenView(ScreenSnapshot screen)
    {
        Rows = screen.Rows;
        Columns = screen.Columns;
        var size = screen.Buffer.Length;
        var inField = new bool[size];
        foreach (var f in screen.Fields)
            for (var i = Math.Max(0, (f.Row - 1) * screen.Columns + f.Column - 1); i < Math.Min(size, (f.Row - 1) * screen.Columns + f.Column - 1 + f.Length); i++)
                inField[i] = true;
        var visible = new char[size];
        var hidden = new char[size];
        for (var i = 0; i < size; i++)
        {
            var b = screen.Buffer[i];
            var c = b < 0x40 || Display.IsAttribute(b) ? ' ' : Ebcdic.ToChar(b);
            var nondisplay = Display.IsNondisplay(screen.Attributes[i]);
            visible[i] = nondisplay ? ' ' : c;
            hidden[i] = nondisplay && inField[i] ? ' ' : c;
        }
        _visible = new string(visible);
        _hidden = new string(hidden);
    }

    public int Rows { get; }
    public int Columns { get; }

    public string Text(int row, int column, int length) => Slice(_visible, row, column, length);

    public string Hidden(int row, int column, int length) => Slice(_hidden, row, column, length);

    private string Slice(string text, int row, int column, int length)
    {
        var start = (row - 1) * Columns + column - 1;
        if (row < 1 || column < 1 || length < 0 || start >= text.Length) return "";
        return text.Substring(start, Math.Min(length, text.Length - start));
    }

    /// <summary>Whether every condition of a screen filter holds.</summary>
    public bool Matches(ScreenFilter filter) => filter.Match.Count > 0 && filter.Match.All(Holds);

    private bool Holds(ScreenCondition c)
    {
        var text = c.Hidden ? _hidden : _visible;
        if (c.Row is { } row && c.Column is { } column)
        {
            if (string.IsNullOrEmpty(c.Text)) return Slice(text, row, column, c.Length).Trim().Length > 0;
            return Slice(text, row, column, c.Text.Length) == c.Text;
        }
        return !string.IsNullOrEmpty(c.Text) && text.Contains(c.Text, StringComparison.Ordinal);
    }
}

/// <summary>
/// The extensions acting in one session, for its owner: each trigger fires when its screen appears
/// (not on a repaint) while the owner holds the keyboard. One that needs the IBM i before the user
/// has signed on asks them, and fires again once they have, if its screen still shows.
/// </summary>
public sealed class SessionExtensions
{
    private readonly HostSession _session;
    private readonly IReadOnlyList<AvailableExtension> _active;
    private readonly Services _services;
    private readonly Dictionary<(string, string), bool> _showing = [];
    private readonly Lock _lock = new();
    private readonly List<(AvailableExtension Extension, TriggerDeclaration Trigger)> _waiting = [];

    /// <summary>What the runtime uses, given once by the session manager.</summary>
    public sealed record Services(IbmCredentials Credentials, IbmLogins Logins, Documents Documents, IQueryRunner Queries,
        HostConnector Connector, HostEndpoints Endpoints, FilesOptions Files, ILogger Log);

    public SessionExtensions(HostSession session, IReadOnlyList<AvailableExtension> active, Services services)
    {
        _session = session;
        _active = active;
        _services = services;
        session.ScreenShown += OnScreen;
        services.Logins.Ready += OnReady;
        session.Finished += _ => services.Logins.Ready -= OnReady;
    }

    private void OnScreen(HostSession session, ScreenSnapshot snapshot, bool ownerAtKeyboard)
    {
        var view = new ScreenView(snapshot);
        foreach (var extension in _active)
            foreach (var trigger in extension.Manifest!.Triggers)
            {
                var key = (extension.Manifest.Id, trigger.Screen);
                var now = view.Matches(extension.Manifest.Screens[trigger.Screen]);
                var was = _showing.GetValueOrDefault(key);
                _showing[key] = now;
                if (now && !was && ownerAtKeyboard) Fire(extension, trigger);
            }
    }

    /// <summary>The user signed on: triggers that waited for it fire again, if their screens still show.</summary>
    private void OnReady(string userId, string connection)
    {
        if (userId != _session.Owner.Id || connection != _session.Target.Name) return;
        List<(AvailableExtension, TriggerDeclaration)> waiting;
        lock (_lock)
        {
            waiting = [.. _waiting];
            _waiting.Clear();
        }
        foreach (var (extension, trigger) in waiting)
            if (_session.Latest is { } screen && new ScreenView(screen).Matches(extension.Manifest!.Screens[trigger.Screen]))
                Fire(extension, trigger);
    }

    private void Fire(AvailableExtension extension, TriggerDeclaration trigger) => _ = Task.Run(async () =>
    {
        var manifest = extension.Manifest!;
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(5));
        await using var context = new TriggerContext(_session, manifest, trigger.Screen, _services);
        try
        {
            await extension.Instance!.OnTriggerAsync(context, timeout.Token);
            _services.Log.LogInformation("extension {Id} {Screen}: done", manifest.Id, trigger.Screen);
        }
        catch (SignOnNeededException)
        {
            lock (_lock) _waiting.Add((extension, trigger));
        }
        catch (ExtensionDeniedException e)
        {
            context.Log($"stopped: {e.Message}");
            _services.Log.LogWarning("extension {Id} {Screen}: denied", manifest.Id, trigger.Screen);
        }
        catch (Exception e)
        {
            // Never the message: it may carry business data.
            context.Log($"stopped: something went wrong ({e.GetType().Name})");
            _services.Log.LogWarning("extension {Id} {Screen}: {Error}", manifest.Id, trigger.Screen, e.GetType().Name);
        }
    });
}

/// <summary>
/// One firing of a trigger: every call checked against what the extension declares (and the
/// administrator enabled), and the screen still showing. Keys go through the session's own loop,
/// as the owner's would, and each is written to the owner's session log.
/// </summary>
public sealed class TriggerContext(HostSession session, ExtensionManifest manifest, string screen, SessionExtensions.Services services)
    : ITrigger, IIfs, IDatabase, IAsyncDisposable
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private FileServerClient? _files;

    public string Screen => screen;
    public string Connection => session.Target.Name;
    public IScreen Current => new ScreenView(session.Latest ?? throw new ExtensionDeniedException("no screen yet"));
    public IIfs Ifs => this;
    public IDatabase Database => this;

    private ScreenChangeDeclaration[] Changes => manifest.Changes.Where(c => c.Screen == screen).ToArray();

    private bool StillShowing(ScreenSnapshot snapshot) => new ScreenView(snapshot).Matches(manifest.Screens[screen]);

    public async Task PressAsync(string key, CancellationToken cancel)
    {
        if (!Changes.Any(c => c.Keys.Contains(key, StringComparer.Ordinal)))
            throw new ExtensionDeniedException($"{key} isn't a key it may press on {screen}");
        if (!await session.ExtensionKeysAsync([new FunctionKey(key)], StillShowing))
            throw new ExtensionDeniedException($"{screen} no longer shows, or the owner doesn't have the keyboard");
        Log($"pressed {key} on {screen}");
    }

    public async Task FillAsync(int row, int column, string text, CancellationToken cancel)
    {
        if (!Changes.Any(c => c.Fields.Any(f => f.Row == row && f.Column == column)))
            throw new ExtensionDeniedException($"{row},{column} isn't a field it may fill on {screen}");
        var field = session.Latest?.Fields.FirstOrDefault(f => f.Row == row && f.Column == column)
                    ?? throw new ExtensionDeniedException($"there is no input field at {row},{column}");
        if (Display.IsNondisplay(field.Attribute)) throw new ExtensionDeniedException("a hidden field is never filled");
        if (text.Length > field.Length || text.Any(char.IsControl)) throw new ExtensionDeniedException($"the text doesn't fit the field at {row},{column}");
        List<Key> keys = [new CursorKey(row, column), .. text.Select(c => (Key)new CharacterKey(c.ToString()))];
        if (!await session.ExtensionKeysAsync(keys, StillShowing))
            throw new ExtensionDeniedException($"{screen} no longer shows, or the owner doesn't have the keyboard");
        // Where, never what: the value may be business data.
        Log($"filled the field at {row},{column} on {screen}");
    }

    /// <summary>The user's IBM i credential for this session; asks them for it when it isn't to hand.</summary>
    private async Task<IbmCredential> CredentialAsync(string purpose)
    {
        var (credential, wanted) = await services.Credentials.ForAsync(session.Owner.Id, session.Target, session.LoginId);
        if (credential is not null) return credential;
        session.NotifyOwner(Event(new
        {
            type = "sign-on-needed",
            connection = session.Target.Name,
            user = wanted,
            locked = session.LoginId is not null,
            reason = $"{manifest.Name} needs the IBM i to {purpose}.",
        }));
        throw new SignOnNeededException("the user's IBM i sign-on isn't to hand");
    }

    private async Task<FileServerClient> FilesAsync(CancellationToken cancel)
    {
        if (_files is not null) return _files;
        var credential = await CredentialAsync("read its files");
        try
        {
            return _files = await FileServerClient.ConnectAsync(services.Connector, services.Endpoints, session.Target,
                credential.User, credential.Password, cancel);
        }
        catch (SignOnException e) when (e.Failure is SignOnFailure.WrongPassword or SignOnFailure.PasswordExpired or SignOnFailure.WrongPasswordDisabled)
        {
            await services.Logins.RefusedAsync(session.Owner.Id, session.Target, credential.User);
            return await FilesAsync(cancel);
        }
    }

    private static bool Under(string path, IEnumerable<string> roots) =>
        ManifestCheck.IsFolder(path)
        && roots.Any(r => path.Equals(r.TrimEnd('/'), StringComparison.OrdinalIgnoreCase)
                          || path.StartsWith(r.TrimEnd('/') + "/", StringComparison.OrdinalIgnoreCase));

    async Task<byte[]> IIfs.ReadAsync(string path, CancellationToken cancel)
    {
        if (!Under(path, manifest.Ifs?.Read ?? [])) throw new ExtensionDeniedException("that path is outside the folders it may read");
        var files = await FilesAsync(cancel);
        var file = await files.OpenForReadAsync(path, cancel);
        if (file.Size > Documents.MaxBytes) throw new ExtensionDeniedException("the file is too big");
        using var data = new MemoryStream();
        await files.CopyToAsync(file, data, file.Size, cancel);
        return data.ToArray();
    }

    async Task IIfs.WriteAsync(string path, byte[] data, CancellationToken cancel)
    {
        if (!Under(path, manifest.Ifs?.Write ?? [])) throw new ExtensionDeniedException("that path is outside the folders it may write");
        var files = await FilesAsync(cancel);
        using var source = new MemoryStream(data);
        await files.UploadAsync(path, source, replace: true, (ushort)Math.Clamp(services.Files.UploadCcsid, 1, 65535), cancel);
    }

    async Task<IReadOnlyList<IReadOnlyDictionary<string, object?>>> IDatabase.QueryAsync(string query, IReadOnlyList<object?> parameters,
        CancellationToken cancel)
    {
        if (!manifest.Queries.TryGetValue(query, out var declared)) throw new ExtensionDeniedException($"{query} isn't a query it declares");
        var credential = await CredentialAsync("look something up");
        return await services.Queries.RunAsync(session.Target, credential, declared.Sql, parameters, cancel);
    }

    public Task GiveAsync(string name, string contentType, byte[] data, CancellationToken cancel)
    {
        var document = services.Documents.Keep(session.Owner.Id, name, contentType, data);
        session.NotifyOwner(Event(new
        {
            type = "documents",
            documents = new[] { new { id = document.Id, name = document.Name, show = document.Show } },
            problem = (string?)null,
        }));
        Log($"gave {name}");
        return Task.CompletedTask;
    }

    public void Log(string message) =>
        session.NotifyOwner(Event(new { type = "extension", extension = manifest.Name, message }));

    private static string Event(object e) => JsonSerializer.Serialize(new { type = "event", @event = e }, Json);

    public async ValueTask DisposeAsync()
    {
        if (_files is not null) await _files.DisposeAsync();
    }
}
