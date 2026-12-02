using System.Reflection;
using System.Runtime.Loader;
using System.Security.Cryptography;
using System.Text.Json;
using GreenGlow.Extensions;

namespace GreenGlow.Server.Extensions;

/// <summary>Extensions__Directory: where the extensions built into this server's image are.</summary>
public sealed class ExtensionOptions
{
    /// <summary>One folder per extension, each with manifest.json and its assembly. None when empty.</summary>
    public string? Directory { get; set; }
}

/// <summary>
/// An extension found in the folder: its manifest, a fingerprint of everything in its folder (an
/// enabling is for this exact build), and the extension itself, or why it wasn't loaded.
/// </summary>
public sealed record AvailableExtension(ExtensionManifest? Manifest, string Folder, string Fingerprint, IExtension? Instance,
    IReadOnlyList<string> Problems)
{
    public bool Loaded => Instance is not null && Manifest is not null;
}

/// <summary>
/// The extensions in Extensions__Directory, loaded once at start. Each loads in a load context of
/// its own that shares the SDK (GreenGlow.Extensions) with the server, so its classes implement
/// the server's interfaces. A manifest with problems, or an assembly that doesn't load, is listed
/// with the reason and never runs.
/// </summary>
public sealed class ExtensionCatalog
{
    public IReadOnlyList<AvailableExtension> All { get; }

    public ExtensionCatalog(ExtensionOptions options, ILogger<ExtensionCatalog> log)
    {
        var found = new List<AvailableExtension>();
        if (!string.IsNullOrEmpty(options.Directory) && System.IO.Directory.Exists(options.Directory))
            foreach (var folder in System.IO.Directory.GetDirectories(options.Directory).Order(StringComparer.Ordinal))
            {
                var extension = Load(folder);
                found.Add(extension);
                if (extension.Loaded)
                    log.LogInformation("extension {Id} {Version} loaded", extension.Manifest!.Id, extension.Manifest.Version);
                else
                    log.LogWarning("extension in {Folder} not loaded: {Problems}", Path.GetFileName(folder), string.Join("; ", extension.Problems));
            }
        // Two folders with one id: neither runs, so which one an enabling meant is never a guess.
        var twice = found.Where(e => e.Manifest is not null).GroupBy(e => e.Manifest!.Id).Where(g => g.Count() > 1).Select(g => g.Key).ToHashSet();
        All = found.Select(e => e.Manifest is { } m && twice.Contains(m.Id)
            ? e with { Instance = null, Problems = [.. e.Problems, $"another extension has the id {m.Id}"] }
            : e).ToList();
    }

    /// <summary>A loaded extension by its id.</summary>
    public AvailableExtension? Find(string id) => All.FirstOrDefault(e => e.Loaded && e.Manifest!.Id == id);

    public static AvailableExtension Load(string folder)
    {
        var fingerprint = Fingerprint(folder);
        ExtensionManifest? manifest;
        try
        {
            manifest = Manifests.Parse(File.ReadAllText(Path.Combine(folder, "manifest.json")));
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException)
        {
            return new(null, folder, fingerprint, null, [$"manifest.json: {e.Message}"]);
        }
        if (manifest is null) return new(null, folder, fingerprint, null, ["manifest.json is empty"]);
        var problems = ManifestCheck.Problems(manifest);
        if (problems.Count > 0) return new(manifest, folder, fingerprint, null, problems);
        try
        {
            var context = new ExtensionLoadContext(Path.Combine(folder, manifest.Assembly));
            var assembly = context.LoadFromAssemblyPath(Path.Combine(folder, manifest.Assembly));
            var type = assembly.GetType(manifest.Type, throwOnError: true)!;
            if (Activator.CreateInstance(type) is not IExtension instance)
                return new(manifest, folder, fingerprint, null, [$"{manifest.Type} doesn't implement IExtension"]);
            return new(manifest, folder, fingerprint, instance, []);
        }
        catch (Exception e) when (e is IOException or BadImageFormatException or TypeLoadException or MissingMethodException
                                      or TargetInvocationException or FileLoadException)
        {
            return new(manifest, folder, fingerprint, null, [$"{manifest.Assembly}: {e.Message}"]);
        }
    }

    /// <summary>SHA-256 over every file's relative path and contents, in a fixed order.</summary>
    public static string Fingerprint(string folder)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (var file in System.IO.Directory.GetFiles(folder, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
        {
            hash.AppendData(System.Text.Encoding.UTF8.GetBytes(Path.GetRelativePath(folder, file).Replace('\\', '/') + "\n"));
            hash.AppendData(File.ReadAllBytes(file));
        }
        return Convert.ToHexStringLower(hash.GetHashAndReset());
    }

    /// <summary>An extension's own assemblies from its folder; the SDK, and the framework, from the server.</summary>
    private sealed class ExtensionLoadContext(string main) : AssemblyLoadContext(isCollectible: false)
    {
        private readonly AssemblyDependencyResolver _resolver = new(main);

        protected override Assembly? Load(AssemblyName name)
        {
            if (name.Name == typeof(IExtension).Assembly.GetName().Name) return typeof(IExtension).Assembly;
            return _resolver.ResolveAssemblyToPath(name) is { } path ? LoadFromAssemblyPath(path) : null;
        }
    }
}
