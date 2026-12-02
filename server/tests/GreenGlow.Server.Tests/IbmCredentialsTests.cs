using System.Text.Json;
using GreenGlow.Server.Configuration;
using GreenGlow.Server.Logins;
using Microsoft.Extensions.DependencyInjection;

namespace GreenGlow.Server.Tests;

/// <summary>Which IBM i credential a session's extensions use: its own login, else the user's default.</summary>
public sealed class IbmCredentialsTests
{
    [Fact]
    public async Task TheSessionsOwnLoginWinsElseTheDefaultElseNothing()
    {
        using var factory = RelayFactory.For("test=tcp://127.0.0.1:2323");
        var client = await factory.SignedInClientAsync("pat@example.com");
        var userId = JsonDocument.Parse(await client.GetStringAsync("/api/me")).RootElement.GetProperty("id").GetString()!;
        var target = new Target("test", "Test", false, "127.0.0.1", 2323);
        var logins = factory.Services.GetRequiredService<IbmLogins>();
        var credentials = factory.Services.GetRequiredService<IbmCredentials>();

        // No login yet: nothing, and anyone may be asked for.
        Assert.Equal((null, null), await credentials.ForAsync(userId, target, null));

        var shared = await logins.SaveAsync(userId, target, "shared01", "Placeholder1", remember: false);
        var mine = await logins.SaveAsync(userId, target, "patuser", "Placeholder2", remember: false);
        // Not the default yet: a session with no login has none.
        Assert.Null((await credentials.ForAsync(userId, target, null)).Credential);

        await logins.SetDefaultAsync(userId, target, mine.Id);
        Assert.Equal("PATUSER", (await credentials.ForAsync(userId, target, null)).Credential!.User);
        // A session with its own login uses that one.
        Assert.Equal("SHARED01", (await credentials.ForAsync(userId, target, shared.Id)).Credential!.User);
        Assert.True((await logins.ListAsync(userId, target)).Single(l => l.IbmUser == "PATUSER").Default);

        // Its password no longer to hand: none, and the session's user is the one to ask for.
        await logins.RefusedAsync(userId, target, "SHARED01");
        Assert.Equal((null, "SHARED01"), await credentials.ForAsync(userId, target, shared.Id));
    }
}
