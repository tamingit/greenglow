using GreenGlow.Extensions;
using GreenGlow.Server.Extensions;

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

    private static AvailableExtension Loaded(string root) =>
        ExtensionCatalog.Load(ExtensionCatalog.ReadFolder(Path.Combine(root, "sample")), "test");

    [Fact]
    public void TheSampleLoadsWithItsManifestAndAFingerprint()
    {
        var root = SampleFolder();
        var sample = Loaded(root);
        Assert.True(sample.Loaded, string.Join("; ", sample.Problems));
        Assert.Equal(("sample", "Sample extension"), (sample.Manifest!.Id, sample.Manifest.Name));
        Assert.Equal(["Enter"], sample.Manifest.Changes.Single().Keys);
        Assert.Equal(["/placeholder"], sample.Manifest.Ifs!.Read);
        Assert.Matches("^[0-9a-f]{64}$", sample.Fingerprint);

        // As a .ggx it is the same package; any change to a file is another one.
        var files = ExtensionCatalog.ReadFolder(Path.Combine(root, "sample"));
        Assert.Equal(sample.Fingerprint, ExtensionCatalog.Read(files.Zip()).Fingerprint);
        Assert.True(ExtensionCatalog.Load(ExtensionCatalog.Read(files.Zip()), "zip").Loaded);
        File.AppendAllText(Path.Combine(root, "sample", "manifest.json"), " ");
        Assert.NotEqual(sample.Fingerprint, Loaded(root).Fingerprint);
    }

    [Fact]
    public void AManifestWithProblemsNeverLoads()
    {
        var sample = Loaded(SampleFolder(m => m.Replace("\"keys\": [\"Enter\"]", "\"keys\": [\"Attention\"]")));
        Assert.False(sample.Loaded);
        Assert.Contains("changes.main-menu: Attention isn't a key that may be declared", sample.Problems);
    }

    [Fact]
    public void AMissingClassOrAPackageThatIsntOneIsSaid()
    {
        var sample = Loaded(SampleFolder(m => m.Replace("GreenGlow.SampleExtension.SampleExtension", "GreenGlow.SampleExtension.Missing")));
        Assert.False(sample.Loaded);
        Assert.StartsWith("GreenGlow.SampleExtension.dll:", Assert.Single(sample.Problems));
        Assert.Equal(["it isn't a .ggx package (a zip)"], ExtensionCatalog.Read("not a zip"u8.ToArray()).Problems);
    }

    [Fact]
    public void APackageCantReachOutOfItself()
    {
        using var output = new MemoryStream();
        using (var zip = new System.IO.Compression.ZipArchive(output, System.IO.Compression.ZipArchiveMode.Create, leaveOpen: true))
            zip.CreateEntry("../escape.dll").Open().Dispose();
        Assert.Equal(["a file in it has an unsafe path"], ExtensionCatalog.Read(output.ToArray()).Problems);
    }

    [Theory]
    [InlineData("1.10.0", "1.9.0", 1)]
    [InlineData("1.0", "1.0.0", 0)]
    [InlineData("2.0.0-beta", "1.9.9", 1)]
    [InlineData("1.0.0", "1.0.1", -1)]
    public void VersionsCompareNumberByNumber(string a, string b, int expected) =>
        Assert.Equal(expected, Math.Sign(ExtensionCatalog.CompareVersions(a, b)));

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
