using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using GreenGlow.Server.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace GreenGlow.Server.Tests;

/// <summary>Colour themes, a connection's default theme and a user's light or dark appearance.</summary>
public sealed class ThemeTests
{
    private const string Admin = "boss@example.com";

    private static RelayFactory Factory() => new(new Dictionary<string, string?>
    {
        ["Server:PublicUrl"] = T.Origin,
        ["Entra:InitialAdminUpn"] = Admin,
        ["Seed:ConnectionsJson"] = RelayFactory.SeedJson("test=tcp://127.0.0.1:2323", "test=Test system"),
    });

    private static async Task<JsonElement> JsonAsync(HttpClient client, string path) =>
        JsonDocument.Parse(await client.GetStringAsync(path)).RootElement;

    private static async Task<List<string>> ThemeIdsAsync(HttpClient client, string path = "/api/themes") =>
        (await JsonAsync(client, path)).GetProperty("themes").EnumerateArray().Select(t => t.GetProperty("id").GetString()!).ToList();

    private static async Task<string?> ErrorAsync(HttpResponseMessage response) =>
        JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement.GetProperty("error").GetString();

    [Fact]
    public async Task EveryoneSeesTheBuiltInThemesClassicAndGreenFirst()
    {
        using var factory = Factory();
        var user = await factory.SignedInClientAsync("pat@example.com");
        var themes = (await JsonAsync(user, "/api/themes")).GetProperty("themes").EnumerateArray().ToList();
        Assert.Equal(["classic", "green", "blue", "teal", "purple", "pink", "red", "orange", "gray"],
            themes.Select(t => t.GetProperty("id").GetString()));
        Assert.Equal(JsonValueKind.Null, themes[0].GetProperty("color").ValueKind);
        Assert.Equal("#1d4d2c", themes[1].GetProperty("color").GetString());
        Assert.All(themes, t => Assert.True(t.GetProperty("builtIn").GetBoolean()));
        // Users can't manage them.
        Assert.Equal(HttpStatusCode.Forbidden,
            (await user.PostAsJsonAsync("/api/admin/themes", new { name = "Mine", color = "#123456" })).StatusCode);
    }

    [Fact]
    public async Task AnAdministratorAddsChangesAndRemovesATheme()
    {
        using var factory = Factory();
        var admin = await factory.SignedInClientAsync(Admin);
        var user = await factory.SignedInClientAsync("pat@example.com");

        var added = await admin.PostAsJsonAsync("/api/admin/themes", new
        {
            name = "Harbour",
            color = "#1F6F8B",
            light = new Dictionary<string, string> { ["--term-bg"] = "#F0F7FA" },
        });
        Assert.Equal(HttpStatusCode.Created, added.StatusCode);
        var theme = JsonDocument.Parse(await added.Content.ReadAsStringAsync()).RootElement;
        var id = theme.GetProperty("id").GetString()!;
        Assert.Equal(("#1f6f8b", "#f0f7fa"),
            (theme.GetProperty("color").GetString(), theme.GetProperty("light").GetProperty("--term-bg").GetString()));
        Assert.Contains(id, await ThemeIdsAsync(user));

        // Names are unique, built-in ones included, ignoring case.
        Assert.Equal(HttpStatusCode.Conflict,
            (await admin.PostAsJsonAsync("/api/admin/themes", new { name = "harbour", color = "#000000" })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict,
            (await admin.PostAsJsonAsync("/api/admin/themes", new { name = "BLUE", color = "#000000" })).StatusCode);
        // Only known colours, and only #rrggbb.
        var bad = await admin.PutAsJsonAsync($"/api/admin/themes/{id}",
            new { dark = new Dictionary<string, string> { ["--page-bg"] = "#000000" } });
        Assert.Equal("dark", await ErrorAsync(bad));
        Assert.Equal("color", await ErrorAsync(await admin.PutAsJsonAsync($"/api/admin/themes/{id}", new { color = "teal" })));

        var changed = await admin.PutAsJsonAsync($"/api/admin/themes/{id}",
            new { name = "Harbor", dark = new Dictionary<string, string> { ["--gh-focus"] = "#7FD4F0" } });
        Assert.Equal(HttpStatusCode.OK, changed.StatusCode);
        var now = (await JsonAsync(user, "/api/themes")).GetProperty("themes").EnumerateArray().Single(t => t.GetProperty("id").GetString() == id);
        Assert.Equal("Harbor", now.GetProperty("name").GetString());
        Assert.Equal("#f0f7fa", now.GetProperty("light").GetProperty("--term-bg").GetString());
        Assert.Equal("#7fd4f0", now.GetProperty("dark").GetProperty("--gh-focus").GetString());

        Assert.Equal(HttpStatusCode.NoContent, (await admin.DeleteAsync($"/api/admin/themes/{id}")).StatusCode);
        Assert.DoesNotContain(id, await ThemeIdsAsync(user));
    }

    [Fact]
    public async Task ABuiltInThemeIsHiddenNotChangedAndClassicAndGreenStay()
    {
        using var factory = Factory();
        var admin = await factory.SignedInClientAsync(Admin);
        var user = await factory.SignedInClientAsync("pat@example.com");

        Assert.Equal(HttpStatusCode.OK, (await admin.PutAsJsonAsync("/api/admin/themes/pink", new { hidden = true })).StatusCode);
        Assert.DoesNotContain("pink", await ThemeIdsAsync(user));
        Assert.Contains("pink", await ThemeIdsAsync(admin, "/api/admin/themes"));

        Assert.Equal("builtin", await ErrorAsync(await admin.PutAsJsonAsync("/api/admin/themes/red", new { color = "#000000" })));
        Assert.Equal("builtin", await ErrorAsync(await admin.DeleteAsync("/api/admin/themes/red")));
        Assert.Equal("hidden", await ErrorAsync(await admin.PutAsJsonAsync("/api/admin/themes/green", new { hidden = true })));
        Assert.Equal("hidden", await ErrorAsync(await admin.PutAsJsonAsync("/api/admin/themes/classic", new { hidden = true })));

        await admin.PutAsJsonAsync("/api/admin/themes/pink", new { hidden = false });
        Assert.Contains("pink", await ThemeIdsAsync(user));
    }

    [Fact]
    public async Task AConnectionsDefaultThemeReachesItsUsersAndGoesWithItsTheme()
    {
        using var factory = Factory();
        var admin = await factory.SignedInClientAsync(Admin);
        var user = await factory.SignedInClientAsync("pat@example.com");
        var connection = (await JsonAsync(admin, "/api/admin/connections")).GetProperty("connections")[0].GetProperty("id").GetGuid();
        async Task<string?> Default() => (await JsonAsync(user, "/api/targets")).GetProperty("targets")[0].GetProperty("theme").GetString();
        Assert.Null(await Default());

        Assert.Equal(HttpStatusCode.OK, (await admin.PutAsJsonAsync($"/api/admin/connections/{connection}", new { theme = "orange" })).StatusCode);
        Assert.Equal("orange", await Default());
        Assert.Equal("theme", await ErrorAsync(await admin.PutAsJsonAsync($"/api/admin/connections/{connection}", new { theme = "plaid" })));
        // A hidden theme can't be given.
        await admin.PutAsJsonAsync("/api/admin/themes/gray", new { hidden = true });
        Assert.Equal("theme", await ErrorAsync(await admin.PutAsJsonAsync($"/api/admin/connections/{connection}", new { theme = "gray" })));

        // A theme an administrator added, then removed: the connection goes back to the default.
        var added = JsonDocument.Parse(await (await admin.PostAsJsonAsync("/api/admin/themes", new { name = "Moss", color = "#4a6b2f" }))
            .Content.ReadAsStringAsync()).RootElement.GetProperty("id").GetString()!;
        await admin.PutAsJsonAsync($"/api/admin/connections/{connection}", new { theme = added });
        Assert.Equal(added, await Default());
        await admin.DeleteAsync($"/api/admin/themes/{added}");
        Assert.Null(await Default());

        await admin.PutAsJsonAsync($"/api/admin/connections/{connection}", new { theme = "blue" });
        await admin.PutAsJsonAsync($"/api/admin/connections/{connection}", new { theme = "" });
        Assert.Null(await Default());
    }

    [Fact]
    public async Task AUsersAppearanceIsKeptForThem()
    {
        using var factory = Factory();
        var pat = await factory.SignedInClientAsync("pat@example.com");
        var sam = await factory.SignedInClientAsync("sam@example.com");
        Assert.Equal(JsonValueKind.Null, (await JsonAsync(pat, "/api/me")).GetProperty("appearance").ValueKind);

        Assert.Equal(HttpStatusCode.NoContent, (await pat.PutAsJsonAsync("/api/me/appearance", new { appearance = "dark" })).StatusCode);
        Assert.Equal("dark", (await JsonAsync(pat, "/api/me")).GetProperty("appearance").GetString());
        Assert.Equal(JsonValueKind.Null, (await JsonAsync(sam, "/api/me")).GetProperty("appearance").ValueKind);

        Assert.Equal(HttpStatusCode.BadRequest, (await pat.PutAsJsonAsync("/api/me/appearance", new { appearance = "dim" })).StatusCode);
        await pat.PutAsJsonAsync("/api/me/appearance", new { appearance = (string?)null });
        Assert.Equal(JsonValueKind.Null, (await JsonAsync(pat, "/api/me")).GetProperty("appearance").ValueKind);

        await using var db = await factory.Services.GetRequiredService<IDbContextFactory<GreenGlowDb>>().CreateDbContextAsync();
        Assert.Null((await db.Users.SingleAsync(u => u.Upn == "pat@example.com")).Appearance);
    }
}
