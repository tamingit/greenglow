using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using GreenGlow.Server.Auth;
using GreenGlow.Server.Extensions;
using Microsoft.Extensions.DependencyInjection;

namespace GreenGlow.Server.Tests;

/// <summary>Enabling an extension for a connection, for users and groups, and for one build.</summary>
public sealed class ExtensionEnableTests
{
    private const string Admin = "boss@example.com";

    /// <summary>A folder with the sample extension in it, as an image would have.</summary>
    internal static string SampleExtensions()
    {
        var root = Path.Combine(Path.GetTempPath(), "gg-ext-" + Guid.NewGuid().ToString("N"));
        var folder = Path.Combine(root, "sample");
        Directory.CreateDirectory(folder);
        foreach (var file in new[] { "GreenGlow.SampleExtension.dll", "manifest.json" })
            File.Copy(Path.Combine(AppContext.BaseDirectory, file), Path.Combine(folder, file));
        return root;
    }

    private static RelayFactory Factory(string extensions) => new(new Dictionary<string, string?>
    {
        ["Server:PublicUrl"] = T.Origin,
        ["Entra:InitialAdminUpn"] = Admin,
        ["Extensions:Directory"] = extensions,
        ["Seed:ConnectionsJson"] = RelayFactory.SeedJson("test=tcp://127.0.0.1:2323", "test=Test system"),
    });

    private static async Task<List<string>> ActiveAsync(RelayFactory factory, HttpClient client)
    {
        var me = JsonDocument.Parse(await client.GetStringAsync("/api/me")).RootElement;
        var user = new CurrentUser(me.GetProperty("id").GetString()!, me.GetProperty("upn").GetString()!, "");
        var active = await factory.Services.GetRequiredService<ExtensionAccess>().ActiveAsync(user, "test");
        return active.Select(e => e.Manifest!.Id).ToList();
    }

    [Fact]
    public async Task AnAdministratorReviewsAndEnablesItForAConnectionAndItsPeople()
    {
        var extensions = SampleExtensions();
        using var factory = Factory(extensions);
        var admin = await factory.SignedInClientAsync(Admin);
        var pat = await factory.SignedInClientAsync("pat@example.com");

        var listed = JsonDocument.Parse(await admin.GetStringAsync("/api/admin/extensions")).RootElement;
        var sample = listed.GetProperty("extensions")[0];
        Assert.True(sample.GetProperty("loaded").GetBoolean());
        Assert.Equal("Releases the screen", sample.GetProperty("manifest").GetProperty("changes")[0].GetProperty("reason").GetString());
        var connection = listed.GetProperty("connections")[0].GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.Forbidden, (await pat.GetAsync("/api/admin/extensions")).StatusCode);

        // Enabled with no one named: administrators only.
        Assert.Equal(HttpStatusCode.NoContent,
            (await admin.PutAsJsonAsync($"/api/admin/extensions/sample/connections/{connection}", new { grants = Array.Empty<object>() })).StatusCode);
        Assert.Equal(["sample"], await ActiveAsync(factory, admin));
        Assert.Empty(await ActiveAsync(factory, pat));

        var patId = JsonDocument.Parse(await pat.GetStringAsync("/api/me")).RootElement.GetProperty("id").GetString();
        await admin.PutAsJsonAsync($"/api/admin/extensions/sample/connections/{connection}",
            new { grants = new[] { new { type = "user", id = patId, name = "pat@example.com" } } });
        Assert.Equal(["sample"], await ActiveAsync(factory, pat));

        Assert.Equal(HttpStatusCode.NoContent, (await admin.DeleteAsync($"/api/admin/extensions/sample/connections/{connection}")).StatusCode);
        Assert.Empty(await ActiveAsync(factory, pat));
    }

    [Fact]
    public async Task ANewBuildWaitsUntilItIsEnabledAgain()
    {
        using var factory = Factory(SampleExtensions());
        var admin = await factory.SignedInClientAsync(Admin);
        var connection = JsonDocument.Parse(await admin.GetStringAsync("/api/admin/extensions")).RootElement
            .GetProperty("connections")[0].GetProperty("id").GetString();
        await admin.PutAsJsonAsync($"/api/admin/extensions/sample/connections/{connection}", new { grants = Array.Empty<object>() });
        Assert.Equal(["sample"], await ActiveAsync(factory, admin));

        // As if the image now held another build: the enabling was for the one reviewed.
        await using (var db = await factory.Services.GetRequiredService<Microsoft.EntityFrameworkCore.IDbContextFactory<Data.GreenGlowDb>>()
                         .CreateDbContextAsync())
        {
            var row = db.ExtensionEnablements.Single();
            row.Fingerprint = "an-older-build";
            await db.SaveChangesAsync();
        }
        Assert.Empty(await ActiveAsync(factory, admin));
        var listed = JsonDocument.Parse(await admin.GetStringAsync("/api/admin/extensions")).RootElement;
        Assert.False(listed.GetProperty("extensions")[0].GetProperty("enabled")[0].GetProperty("current").GetBoolean());
    }

    /// <summary>The sample as a .ggx package, its manifest changed as given.</summary>
    internal static byte[] SamplePackage(Func<string, string>? change = null)
    {
        var folder = Path.Combine(SampleExtensions(), "sample");
        var manifest = Path.Combine(folder, "manifest.json");
        if (change is not null) File.WriteAllText(manifest, change(File.ReadAllText(manifest)));
        return ExtensionCatalog.ReadFolder(folder).Zip();
    }

    private static ByteArrayContent Body(byte[] package) =>
        new(package) { Headers = { ContentType = new("application/octet-stream") } };

    [Fact]
    public async Task APackageUploadedOnTheAdminPageIsKeptAndCanBeRemoved()
    {
        var empty = Path.Combine(Path.GetTempPath(), "gg-ext-" + Guid.NewGuid().ToString("N"));
        using var factory = Factory(empty);
        var admin = await factory.SignedInClientAsync(Admin);
        var pat = await factory.SignedInClientAsync("pat@example.com");
        Assert.Equal(0, JsonDocument.Parse(await admin.GetStringAsync("/api/admin/extensions")).RootElement.GetProperty("extensions").GetArrayLength());

        Assert.Equal(HttpStatusCode.Forbidden, (await pat.PostAsync("/api/admin/extensions", Body(SamplePackage()))).StatusCode);
        var bad = await admin.PostAsync("/api/admin/extensions", Body("not a zip"u8.ToArray()));
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
        Assert.Contains("isn't a .ggx package", await bad.Content.ReadAsStringAsync());

        var stored = await admin.PostAsync("/api/admin/extensions", Body(SamplePackage()));
        Assert.True(stored.IsSuccessStatusCode, await stored.Content.ReadAsStringAsync());
        var sample = JsonDocument.Parse(await admin.GetStringAsync("/api/admin/extensions")).RootElement.GetProperty("extensions")[0];
        Assert.True(sample.GetProperty("loaded").GetBoolean());
        Assert.Contains(Admin, sample.GetProperty("source").GetString());

        Assert.Equal(HttpStatusCode.NoContent, (await admin.DeleteAsync("/api/admin/extensions/sample")).StatusCode);
        Assert.Equal(0, JsonDocument.Parse(await admin.GetStringAsync("/api/admin/extensions")).RootElement.GetProperty("extensions").GetArrayLength());
    }

    [Fact]
    public async Task TheFolderAddsOnlyANewerVersionThanTheOneKept()
    {
        var folder = SampleExtensions();
        using var factory = Factory(folder);
        var admin = await factory.SignedInClientAsync(Admin);
        string Kept(JsonElement listed) => listed.GetProperty("extensions")[0].GetProperty("version").GetString()!;
        var first = JsonDocument.Parse(await admin.GetStringAsync("/api/admin/extensions")).RootElement;
        Assert.Equal("1.0.0", Kept(first));
        Assert.Contains("folder", first.GetProperty("extensions")[0].GetProperty("source").GetString());

        // An upload of a newer one wins over the folder's older one, as at the next start's look at the folder.
        var newer = await admin.PostAsync("/api/admin/extensions", Body(SamplePackage(m => m.Replace("1.0.0", "1.10.0"))));
        Assert.True(newer.IsSuccessStatusCode, await newer.Content.ReadAsStringAsync());
        var catalog = factory.Services.GetRequiredService<ExtensionCatalog>();
        Assert.Equal("version 1.10.0 is stored, which isn't older",
            await catalog.StoreAsync(ExtensionCatalog.ReadFolder(Path.Combine(folder, "sample")), "the folder", onlyIfNewer: true));
        Assert.Equal("version 1.11.0 stored",
            await catalog.StoreAsync(ExtensionCatalog.Read(SamplePackage(m => m.Replace("1.0.0", "1.11.0"))), "the folder", onlyIfNewer: true));
        var kept = JsonDocument.Parse(await admin.GetStringAsync("/api/admin/extensions")).RootElement;
        Assert.Equal("1.11.0", Kept(kept));
        Assert.Single(kept.GetProperty("extensions").EnumerateArray());
    }
}
