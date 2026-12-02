using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using GreenGlow.Server.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace GreenGlow.Server.Tests;

/// <summary>Sessions a user saves by name: the connection, how it looks and a saved login.</summary>
public sealed class SavedSessionTests
{
    private const string Admin = "boss@example.com";

    private static RelayFactory Factory() => new(new Dictionary<string, string?>
    {
        ["Server:PublicUrl"] = T.Origin,
        ["Entra:InitialAdminUpn"] = Admin,
        ["Seed:ConnectionsJson"] = RelayFactory.SeedJson("test=tcp://127.0.0.1:2323,other=tcp://127.0.0.1:2324",
            "test=Test system,other=Other system"),
    });

    private static async Task<List<JsonElement>> SavedAsync(HttpClient client) =>
        JsonDocument.Parse(await client.GetStringAsync("/api/saved-sessions")).RootElement
            .GetProperty("saved").EnumerateArray().ToList();

    private static async Task<JsonElement> BodyAsync(HttpResponseMessage response) =>
        JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement;

    /// <summary>A saved login for the user on the connection, as the Files panel would keep one.</summary>
    private static async Task<Guid> LoginAsync(RelayFactory factory, HttpClient client, string connection, string ibmUser)
    {
        var userId = JsonDocument.Parse(await client.GetStringAsync("/api/me")).RootElement.GetProperty("id").GetString()!;
        await using var db = await factory.Services.GetRequiredService<IDbContextFactory<GreenGlowDb>>().CreateDbContextAsync();
        var login = new IbmLogin
        {
            UserId = userId,
            ConnectionId = await db.Connections.Where(c => c.Name == connection).Select(c => c.Id).SingleAsync(),
            IbmUser = ibmUser,
        };
        db.IbmLogins.Add(login);
        await db.SaveChangesAsync();
        return login.Id;
    }

    [Fact]
    public async Task AUserSavesChangesAndRemovesASessionTheirsAlone()
    {
        using var factory = Factory();
        var pat = await factory.SignedInClientAsync("pat@example.com");
        var sam = await factory.SignedInClientAsync("sam@example.com");

        var created = await pat.PostAsJsonAsync("/api/saved-sessions", new
        {
            name = "Orders – night",
            connection = "test",
            theme = "orange",
            ruleLine = "crosshair",
            screenSize = "fixed",
            fontSize = 18,
        });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var saved = await BodyAsync(created);
        var id = saved.GetProperty("id").GetGuid();
        Assert.Equal(("test", "orange", "crosshair", "fixed", 18),
            (saved.GetProperty("connection").GetString(), saved.GetProperty("theme").GetString(), saved.GetProperty("ruleLine").GetString(),
                saved.GetProperty("screenSize").GetString(), saved.GetProperty("fontSize").GetInt32()));
        Assert.Equal(JsonValueKind.Null, saved.GetProperty("login").ValueKind);
        Assert.Single(await SavedAsync(pat));
        Assert.Empty(await SavedAsync(sam));

        // Names are unique per user, ignoring case; another user may use the same one.
        Assert.Equal(HttpStatusCode.Conflict,
            (await pat.PostAsJsonAsync("/api/saved-sessions", new { name = "ORDERS – NIGHT", connection = "test" })).StatusCode);
        Assert.Equal(HttpStatusCode.Created,
            (await sam.PostAsJsonAsync("/api/saved-sessions", new { name = "Orders – night", connection = "test" })).StatusCode);

        // Someone else's can't be changed or removed.
        Assert.Equal(HttpStatusCode.NotFound, (await sam.PutAsJsonAsync($"/api/saved-sessions/{id}", new { theme = "blue" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await sam.DeleteAsync($"/api/saved-sessions/{id}")).StatusCode);

        var changed = await BodyAsync(await pat.PutAsJsonAsync($"/api/saved-sessions/{id}", new { theme = "", ruleLine = "off" }));
        Assert.Equal(JsonValueKind.Null, changed.GetProperty("theme").ValueKind);
        Assert.Equal(("off", "fixed"), (changed.GetProperty("ruleLine").GetString(), changed.GetProperty("screenSize").GetString()));

        Assert.Equal(HttpStatusCode.NoContent, (await pat.DeleteAsync($"/api/saved-sessions/{id}")).StatusCode);
        Assert.Empty(await SavedAsync(pat));
    }

    [Theory]
    [InlineData("""{"name":"","connection":"test"}""", "name")]
    [InlineData("""{"name":"A","connection":"test","theme":"plaid"}""", "theme")]
    [InlineData("""{"name":"A","connection":"test","ruleLine":"diagonal"}""", "ruleLine")]
    [InlineData("""{"name":"A","connection":"test","screenSize":"huge"}""", "screenSize")]
    [InlineData("""{"name":"A","connection":"test","fontSize":200}""", "fontSize")]
    [InlineData("""{"name":"A","connection":"test","login":"not-a-login"}""", "login")]
    public async Task WhatIsntValidIsRefused(string body, string error)
    {
        using var factory = Factory();
        var pat = await factory.SignedInClientAsync("pat@example.com");
        var response = await pat.PostAsync("/api/saved-sessions", new StringContent(body, System.Text.Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(error, (await BodyAsync(response)).GetProperty("error").GetString());
    }

    [Fact]
    public async Task OnlyASystemTheUserMayUse()
    {
        using var factory = Factory();
        var pat = await factory.SignedInClientAsync("pat@example.com");
        Assert.Equal(HttpStatusCode.NotFound,
            (await pat.PostAsJsonAsync("/api/saved-sessions", new { name = "A", connection = "elsewhere" })).StatusCode);
    }

    [Fact]
    public async Task ASavedLoginMustBeTheUsersOwnForThatSystem()
    {
        using var factory = Factory();
        var pat = await factory.SignedInClientAsync("pat@example.com");
        var sam = await factory.SignedInClientAsync("sam@example.com");
        var patsLogin = await LoginAsync(factory, pat, "test", "SHARED01");
        var patsOther = await LoginAsync(factory, pat, "other", "SHARED02");
        var samsLogin = await LoginAsync(factory, sam, "test", "SAMUSER");

        var saved = await BodyAsync(await pat.PostAsJsonAsync("/api/saved-sessions",
            new { name = "Shared", connection = "test", login = patsLogin.ToString() }));
        Assert.Equal((patsLogin, "SHARED01"), (saved.GetProperty("login").GetGuid(), saved.GetProperty("ibmUser").GetString()));
        var id = saved.GetProperty("id").GetGuid();

        Assert.Equal(HttpStatusCode.BadRequest,
            (await pat.PutAsJsonAsync($"/api/saved-sessions/{id}", new { login = samsLogin.ToString() })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await pat.PutAsJsonAsync($"/api/saved-sessions/{id}", new { login = patsOther.ToString() })).StatusCode);

        // Moving it to another system drops the login, which was for the first one.
        var moved = await BodyAsync(await pat.PutAsJsonAsync($"/api/saved-sessions/{id}", new { connection = "other" }));
        Assert.Equal(JsonValueKind.Null, moved.GetProperty("login").ValueKind);
        moved = await BodyAsync(await pat.PutAsJsonAsync($"/api/saved-sessions/{id}", new { login = patsOther.ToString() }));
        Assert.Equal("SHARED02", moved.GetProperty("ibmUser").GetString());

        // A login removed later leaves the saved session without one.
        await using (var db = await factory.Services.GetRequiredService<IDbContextFactory<GreenGlowDb>>().CreateDbContextAsync())
        {
            db.IbmLogins.Remove(await db.IbmLogins.SingleAsync(l => l.Id == patsOther));
            await db.SaveChangesAsync();
        }
        Assert.Equal(JsonValueKind.Null, (await SavedAsync(pat)).Single().GetProperty("login").ValueKind);
    }

    private static async Task<Guid> MacroAsync(HttpClient client, string name)
    {
        var response = await client.PostAsJsonAsync("/api/macros", new { name });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await BodyAsync(response)).GetProperty("macro").GetProperty("id").GetGuid();
    }

    [Fact]
    public async Task AMacroToPlayAfterSignOnMustBeOneTheUserMayPlay()
    {
        using var factory = Factory();
        var pat = await factory.SignedInClientAsync("pat@example.com");
        var sam = await factory.SignedInClientAsync("sam@example.com");
        var mine = await MacroAsync(pat, "Start of day");
        var samsOwn = await MacroAsync(sam, "Sam only");
        var shared = await MacroAsync(sam, "For Pat");
        Assert.Equal(HttpStatusCode.Created,
            (await sam.PostAsJsonAsync($"/api/macros/{shared}/shares", new { type = "user", upn = "pat@example.com" })).StatusCode);

        var saved = await BodyAsync(await pat.PostAsJsonAsync("/api/saved-sessions",
            new { name = "Morning", connection = "test", macro = mine.ToString() }));
        Assert.Equal((mine, "Start of day"), (saved.GetProperty("macro").GetGuid(), saved.GetProperty("macroName").GetString()));
        var id = saved.GetProperty("id").GetGuid();

        // Someone else's macro only once it is shared with the user.
        var refused = await pat.PutAsJsonAsync($"/api/saved-sessions/{id}", new { macro = samsOwn.ToString() });
        Assert.Equal("macro", (await BodyAsync(refused)).GetProperty("error").GetString());
        var changed = await BodyAsync(await pat.PutAsJsonAsync($"/api/saved-sessions/{id}", new { macro = shared.ToString() }));
        Assert.Equal("For Pat", changed.GetProperty("macroName").GetString());

        // No longer shared: the saved session plays nothing.
        var shareId = JsonDocument.Parse(await sam.GetStringAsync($"/api/macros/{shared}/shares")).RootElement
            .GetProperty("shares")[0].GetProperty("id").GetGuid();
        await sam.DeleteAsync($"/api/macros/{shared}/shares/{shareId}");
        Assert.Equal(JsonValueKind.Null, (await SavedAsync(pat)).Single().GetProperty("macro").ValueKind);

        var cleared = await BodyAsync(await pat.PutAsJsonAsync($"/api/saved-sessions/{id}", new { macro = "" }));
        Assert.Equal(JsonValueKind.Null, cleared.GetProperty("macroName").ValueKind);
    }

    [Fact]
    public async Task RemovingAConnectionOrAUserRemovesTheirSavedSessions()
    {
        using var factory = Factory();
        var admin = await factory.SignedInClientAsync(Admin);
        var pat = await factory.SignedInClientAsync("pat@example.com");
        await pat.PostAsJsonAsync("/api/saved-sessions", new { name = "One", connection = "test" });
        await pat.PostAsJsonAsync("/api/saved-sessions", new { name = "Two", connection = "other" });

        var other = JsonDocument.Parse(await admin.GetStringAsync("/api/admin/connections")).RootElement.GetProperty("connections")
            .EnumerateArray().Single(c => c.GetProperty("name").GetString() == "other").GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.NoContent, (await admin.DeleteAsync($"/api/admin/connections/{other}")).StatusCode);
        Assert.Equal(["One"], (await SavedAsync(pat)).Select(s => s.GetProperty("name").GetString()));

        var patId = JsonDocument.Parse(await pat.GetStringAsync("/api/me")).RootElement.GetProperty("id").GetString();
        Assert.Equal(HttpStatusCode.NoContent, (await admin.DeleteAsync($"/api/admin/users/{patId}")).StatusCode);
        await using var db = await factory.Services.GetRequiredService<IDbContextFactory<GreenGlowDb>>().CreateDbContextAsync();
        Assert.Empty(await db.SavedSessions.ToListAsync());
    }
}
