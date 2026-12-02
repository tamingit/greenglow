using GreenGlow.Extensions;
using GreenGlow.Server.Extensions;
using Microsoft.Extensions.Logging.Abstractions;

namespace GreenGlow.Server.Tests;

/// <summary>Extensions: their manifests, and loading them from the image's folder.</summary>
public sealed class ExtensionCatalogTests
{
    /// <summary>A folder holding the sample extension as an image would: its assembly and manifest, the manifest changed by `edit`.</summary>
    private static string SampleFolder(Func<string, string>? edit = null)
    {
        var root = Path.Combine(Path.GetTempPath(), "gg-ext-" + Guid.NewGuid().ToString("N"));
        var folder = Path.Combine(root, "sample");
        Directory.CreateDirectory(folder);
        File.Copy(Path.Combine(AppContext.BaseDirectory, "GreenGlow.SampleExtension.dll"), Path.Combine(folder, "GreenGlow.SampleExtension.dll"));
        var manifest = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "manifest.json"));
        File.WriteAllText(Path.Combine(folder, "manifest.json"), edit is null ? manifest : edit(manifest));
        return root;
    }

    private static ExtensionCatalog Catalog(string root) =>
        new(new ExtensionOptions { Directory = root }, NullLogger<ExtensionCatalog>.Instance);

    [Fact]
    public void TheSampleLoadsWithItsManifestAndAFingerprint()
    {
        var root = SampleFolder();
        var sample = Assert.Single(Catalog(root).All);
        Assert.True(sample.Loaded, string.Join("; ", sample.Problems));
        Assert.Equal(("sample", "Sample extension"), (sample.Manifest!.Id, sample.Manifest.Name));
        Assert.Equal(["Enter"], sample.Manifest.Changes.Single().Keys);
        Assert.Equal(["/placeholder"], sample.Manifest.Ifs!.Read);
        Assert.Matches("^[0-9a-f]{64}$", sample.Fingerprint);

        // A change to anything in the folder is another build.
        File.AppendAllText(Path.Combine(root, "sample", "manifest.json"), " ");
        Assert.NotEqual(sample.Fingerprint, Assert.Single(Catalog(root).All).Fingerprint);
    }

    [Fact]
    public void AManifestWithProblemsNeverLoads()
    {
        var root = SampleFolder(m => m.Replace("\"keys\": [\"Enter\"]", "\"keys\": [\"Attention\"]"));
        var sample = Assert.Single(Catalog(root).All);
        Assert.False(sample.Loaded);
        Assert.Contains("changes.pc-program: Attention isn't a key that may be declared", sample.Problems);
        Assert.Null(Catalog(root).Find("sample"));
    }

    [Fact]
    public void AMissingAssemblyOrClassIsSaid()
    {
        var root = SampleFolder(m => m.Replace("GreenGlow.SampleExtension.SampleExtension", "GreenGlow.SampleExtension.Missing"));
        var sample = Assert.Single(Catalog(root).All);
        Assert.False(sample.Loaded);
        Assert.StartsWith("GreenGlow.SampleExtension.dll:", Assert.Single(sample.Problems));
    }

    [Fact]
    public void NoFolderMeansNoExtensions() =>
        Assert.Empty(new ExtensionCatalog(new ExtensionOptions(), NullLogger<ExtensionCatalog>.Instance).All);

    private static ExtensionManifest Manifest(string json) => Manifests.Parse(json)!;

    [Theory]
    [InlineData("DELETE FROM PLACEHLD.ITEMS", "its SQL must be a SELECT")]
    [InlineData("SELECT * FROM PLACEHLD.ITEMS; DELETE FROM PLACEHLD.ITEMS", "its SQL must be one statement")]
    [InlineData("SELECT * FROM PLACEHLD.ITEMS -- note", "its SQL must have no comments")]
    public void AQueryIsOneSelect(string sql, string problem)
    {
        var manifest = Manifest(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "manifest.json")));
        manifest.Queries["items"] = manifest.Queries["items"] with { Sql = sql };
        Assert.Contains($"queries.items: {problem}", ManifestCheck.Problems(manifest));
    }

    [Fact]
    public void ScreensTriggersFoldersAndTablesAreChecked()
    {
        var manifest = Manifest(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "manifest.json"))) with
        {
            Triggers = [new TriggerDeclaration { Screen = "nowhere", Description = "x" }],
            Ifs = new IfsDeclaration { Read = ["/IMAGE/../QSYS.LIB"] },
        };
        manifest.Queries["items"] = manifest.Queries["items"] with { Tables = ["ITEMS"] };
        var problems = ManifestCheck.Problems(manifest);
        Assert.Contains("triggers: no screen called nowhere", problems);
        Assert.Contains("ifs: /IMAGE/../QSYS.LIB isn't an absolute folder (no .., no backslashes)", problems);
        Assert.Contains("queries.items: ITEMS isn't LIBRARY.TABLE", problems);
        Assert.Empty(ManifestCheck.Problems(Manifest(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "manifest.json")))));
    }
}
