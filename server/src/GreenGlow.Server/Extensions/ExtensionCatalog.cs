using System.IO.Compression;
using System.Reflection;
using System.Runtime.Loader;
using System.Security.Cryptography;
using System.Text;
using GreenGlow.Extensions;
using GreenGlow.Server.Cluster;
using GreenGlow.Server.Data;
using Microsoft.EntityFrameworkCore;

namespace GreenGlow.Server.Extensions;

/// <summary>Extensions__*: a folder of packages to import, and how often to look for new ones.</summary>
public sealed class ExtensionOptions
{
    /// <summary>A folder of .ggx packages (or unpacked folders, each with manifest.json) a node imports at start.</summary>
    public string? Directory { get; set; }

    /// <summary>How often each node checks the database for a package another node stored.</summary>
    public int RefreshSeconds { get; set; } = 15;

    /// <summary>The largest package an administrator may upload, in megabytes.</summary>
    public int MaxPackageMegabytes { get; set; } = 50;
}

/// <summary>An extension's files, read from a .ggx or a folder, with its manifest and fingerprint.</summary>
public sealed record ExtensionFiles(ExtensionManifest? Manifest, IReadOnlyDictionary<string, byte[]> Files, string Fingerprint,
    IReadOnlyList<string> Problems)
{
    /// <summary>The files as a .ggx: what is stored and synced.</summary>
    public byte[] Zip()
    {
        using var output = new MemoryStream();
        using (var zip = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true))
            foreach (var (path, data) in Files.OrderBy(f => f.Key, StringComparer.Ordinal))
            {
                using var entry = zip.CreateEntry(path, CompressionLevel.Optimal).Open();
                entry.Write(data);
            }
        return output.ToArray();
    }
}

/// <summary>
/// An extension the server has: its manifest, the fingerprint an enabling is for, and the
/// extension itself, or why it wasn't loaded.
/// </summary>
public sealed record AvailableExtension(ExtensionManifest? Manifest, string Source, string Fingerprint, IExtension? Instance,
    IReadOnlyList<string> Problems)
{
    public bool Loaded => Instance is not null && Manifest is not null;
}

/// <summary>
/// The extensions this server runs: the packages in its database, one per extension, which every
/// node of a cluster gets through the database's sync. An administrator uploads one on the admin
/// page; a node also imports those in Extensions__Directory at start, each only when its version
/// is higher than the one stored, so nodes converge on the highest and a restart with an older
/// folder rolls nothing back. Each loads, from memory, in a load context of its own that shares
/// the SDK with the server; a new package replaces the old one without a restart.
/// </summary>
public sealed class ExtensionCatalog(ExtensionOptions options, IDbContextFactory<GreenGlowDb> dbs, ClusterNode node,
    TimeProvider clock, ILogger<ExtensionCatalog> log) : BackgroundService
{
    private readonly SemaphoreSlim _one = new(1, 1);
    private bool _imported;
    private volatile IReadOnlyList<AvailableExtension> _all = [];

    public IReadOnlyList<AvailableExtension> All => _all;

    /// <summary>A loaded extension by its id.</summary>
    public AvailableExtension? Find(string id) => _all.FirstOrDefault(e => e.Loaded && e.Manifest!.Id == id);

    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            try
            {
                await RefreshAsync(stop);
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                log.LogWarning("extensions: refresh failed ({Error})", e.GetType().Name);
            }
            await Task.Delay(TimeSpan.FromSeconds(Math.Max(1, options.RefreshSeconds)), clock, stop).ContinueWith(_ => { });
        }
    }

    /// <summary>
    /// Imports the folder once, then loads what the database holds, where it changed. Cheap when
    /// nothing did: it reads only each package's id and fingerprint.
    /// </summary>
    public async Task RefreshAsync(CancellationToken cancel = default)
    {
        await _one.WaitAsync(cancel);
        try
        {
            if (!_imported)
            {
                await ImportFolderAsync(cancel);
                _imported = true;
            }
            await using var db = await dbs.CreateDbContextAsync(cancel);
            var stored = await db.ExtensionPackages.AsNoTracking().Select(p => new { p.Id, p.Fingerprint, p.AddedBy }).ToListAsync(cancel);
            var keep = _all.Where(e => stored.Any(s => s.Fingerprint == e.Fingerprint)).ToList();
            foreach (var row in stored.Where(s => keep.All(e => e.Fingerprint != s.Fingerprint)))
            {
                var content = await db.ExtensionPackages.AsNoTracking().Where(p => p.Id == row.Id).Select(p => p.Content).FirstAsync(cancel);
                var loaded = Load(Read(content), row.AddedBy);
                keep.Add(loaded);
                if (loaded.Loaded) log.LogInformation("extension {Id} {Version} loaded", loaded.Manifest!.Id, loaded.Manifest.Version);
                else log.LogWarning("extension package not loaded: {Problems}", string.Join("; ", loaded.Problems));
            }
            _all = keep.OrderBy(e => e.Manifest?.Id, StringComparer.Ordinal).ToList();
        }
        finally
        {
            _one.Release();
        }
    }

    /// <summary>The folder's packages, each stored when the database has none for it or an older version.</summary>
    private async Task ImportFolderAsync(CancellationToken cancel)
    {
        if (string.IsNullOrEmpty(options.Directory) || !Directory.Exists(options.Directory)) return;
        var found = Directory.GetFiles(options.Directory, "*.ggx").Select(f => (Path.GetFileName(f), Read(File.ReadAllBytes(f))))
            .Concat(Directory.GetDirectories(options.Directory).Select(d => (Path.GetFileName(d), ReadFolder(d))));
        foreach (var (name, files) in found)
        {
            if (files.Manifest is null || files.Problems.Count > 0)
            {
                log.LogWarning("extensions folder: {Name} not imported: {Problems}", name, string.Join("; ", files.Problems));
                continue;
            }
            var outcome = await StoreAsync(files, $"the folder on node {node.Id}", onlyIfNewer: true, cancel);
            log.LogInformation("extensions folder: {Name}: {Outcome}", name, outcome);
        }
    }

    /// <summary>
    /// Stores a package, replacing the one for its extension. `onlyIfNewer` (a folder's): only
    /// when none is stored or its version is lower. Says what it did.
    /// </summary>
    public async Task<string> StoreAsync(ExtensionFiles files, string addedBy, bool onlyIfNewer, CancellationToken cancel = default)
    {
        var manifest = files.Manifest!;
        await using var db = await dbs.CreateDbContextAsync(cancel);
        var row = await db.ExtensionPackages.FirstOrDefaultAsync(p => p.Extension == manifest.Id, cancel);
        if (row?.Fingerprint == files.Fingerprint) return "already stored";
        if (row is not null && onlyIfNewer && CompareVersions(manifest.Version, row.Version) <= 0)
            return $"version {row.Version} is stored, which isn't older";
        if (row is null)
        {
            row = new ExtensionPackage { Extension = manifest.Id, Version = "", Fingerprint = "", Content = [] };
            db.ExtensionPackages.Add(row);
        }
        row.Version = manifest.Version;
        row.Fingerprint = files.Fingerprint;
        row.Content = files.Zip();
        row.AddedBy = addedBy;
        row.AddedAt = clock.GetUtcNow();
        await db.SaveChangesAsync(cancel);
        return $"version {manifest.Version} stored";
    }

    /// <summary>Removes an extension's package and its enablings, one row at a time so each reaches the other nodes.</summary>
    public async Task<bool> RemoveAsync(string id, CancellationToken cancel = default)
    {
        await using var db = await dbs.CreateDbContextAsync(cancel);
        var row = await db.ExtensionPackages.FirstOrDefaultAsync(p => p.Extension == id, cancel);
        if (row is null) return false;
        db.ExtensionEnablements.RemoveRange(await db.ExtensionEnablements.Include(e => e.Grants).Where(e => e.Extension == id).ToListAsync(cancel));
        db.ExtensionPackages.Remove(row);
        await db.SaveChangesAsync(cancel);
        return true;
    }

    /// <summary>Dotted versions compared number by number (1.10 after 1.9); anything after - or + ignored.</summary>
    public static int CompareVersions(string a, string b)
    {
        static int[] Parts(string v) =>
            v.Split('-', '+')[0].Split('.').Select(p => int.TryParse(p, out var n) ? n : 0).ToArray();
        var (x, y) = (Parts(a), Parts(b));
        for (var i = 0; i < Math.Max(x.Length, y.Length); i++)
        {
            var c = (i < x.Length ? x[i] : 0).CompareTo(i < y.Length ? y[i] : 0);
            if (c != 0) return c;
        }
        return 0;
    }

    /// <summary>A .ggx's files, checked. A package that isn't a zip, or has no manifest, says so.</summary>
    public static ExtensionFiles Read(byte[] package)
    {
        var files = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        try
        {
            using var zip = new ZipArchive(new MemoryStream(package), ZipArchiveMode.Read);
            foreach (var entry in zip.Entries.Where(e => !e.FullName.EndsWith('/')))
            {
                var path = entry.FullName.Replace('\\', '/');
                if (path.StartsWith('/') || path.Split('/').Contains("..")) return Refused("a file in it has an unsafe path");
                using var data = new MemoryStream();
                entry.Open().CopyTo(data);
                files[path] = data.ToArray();
            }
        }
        catch (InvalidDataException)
        {
            return Refused("it isn't a .ggx package (a zip)");
        }
        return Checked(files);
    }

    /// <summary>An unpacked folder's files, as a package.</summary>
    public static ExtensionFiles ReadFolder(string folder) =>
        Checked(Directory.GetFiles(folder, "*", SearchOption.AllDirectories)
            .ToDictionary(f => Path.GetRelativePath(folder, f).Replace('\\', '/'), File.ReadAllBytes, StringComparer.Ordinal));

    private static ExtensionFiles Refused(string problem) => new(null, new Dictionary<string, byte[]>(), "", [problem]);

    private static ExtensionFiles Checked(Dictionary<string, byte[]> files)
    {
        var fingerprint = Fingerprint(files);
        if (!files.TryGetValue("manifest.json", out var json)) return new(null, files, fingerprint, ["it has no manifest.json"]);
        ExtensionManifest? manifest;
        try
        {
            manifest = Manifests.Parse(Encoding.UTF8.GetString(json));
        }
        catch (System.Text.Json.JsonException e)
        {
            return new(null, files, fingerprint, [$"manifest.json: {e.Message}"]);
        }
        if (manifest is null) return new(null, files, fingerprint, ["manifest.json is empty"]);
        var problems = ManifestCheck.Problems(manifest);
        if (problems.Count == 0 && !files.ContainsKey(manifest.Assembly)) problems.Add($"it has no {manifest.Assembly}");
        return new(manifest, files, fingerprint, problems);
    }

    /// <summary>SHA-256 over every file's path and contents, in a fixed order: the same for a folder and its .ggx.</summary>
    public static string Fingerprint(IReadOnlyDictionary<string, byte[]> files)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (var (path, data) in files.OrderBy(f => f.Key, StringComparer.Ordinal))
        {
            hash.AppendData(Encoding.UTF8.GetBytes(path + "\n"));
            hash.AppendData(data);
        }
        return Convert.ToHexStringLower(hash.GetHashAndReset());
    }

    /// <summary>Loads checked files: the extension's class, in a context of its own; or why it can't.</summary>
    public static AvailableExtension Load(ExtensionFiles files, string source)
    {
        if (files.Manifest is not { } manifest || files.Problems.Count > 0)
            return new(files.Manifest, source, files.Fingerprint, null, files.Problems);
        try
        {
            var context = new PackageLoadContext(files.Files);
            var assembly = context.LoadFromStream(new MemoryStream(files.Files[manifest.Assembly]));
            var type = assembly.GetType(manifest.Type, throwOnError: true)!;
            if (Activator.CreateInstance(type) is not IExtension instance)
                return new(manifest, source, files.Fingerprint, null, [$"{manifest.Type} doesn't implement IExtension"]);
            return new(manifest, source, files.Fingerprint, instance, []);
        }
        catch (Exception e) when (e is IOException or BadImageFormatException or TypeLoadException or MissingMethodException
                                      or TargetInvocationException or FileLoadException)
        {
            return new(manifest, source, files.Fingerprint, null, [$"{manifest.Assembly}: {e.Message}"]);
        }
    }

    /// <summary>
    /// An extension's own assemblies, from its package; the SDK and the framework from the server.
    /// Collectible, so a replaced version can be unloaded once nothing uses it.
    /// </summary>
    private sealed class PackageLoadContext(IReadOnlyDictionary<string, byte[]> files) : AssemblyLoadContext(isCollectible: true)
    {
        protected override Assembly? Load(AssemblyName name)
        {
            if (name.Name == typeof(IExtension).Assembly.GetName().Name) return typeof(IExtension).Assembly;
            return files.TryGetValue($"{name.Name}.dll", out var dll) ? LoadFromStream(new MemoryStream(dll)) : null;
        }
    }
}
