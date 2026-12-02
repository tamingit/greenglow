using System.Net.Http.Json;
using System.Text.Json;

namespace GreenGlow.Server.Tests;

/// <summary>Extensions acting in a session: a trigger on a screen, a declared key, the owner's log.</summary>
public sealed class SessionExtensionsTests
{
    private const string Password = "Zxq7731!pw";

    private static bool IsExtension(JsonElement m) =>
        BrowserClient.TypeOf(m) == "event" && m.GetProperty("event").GetProperty("type").GetString() == "extension";

    private static string Message(JsonElement m) => m.GetProperty("event").GetProperty("message").GetString() ?? "";

    [Fact]
    public async Task TheSampleSeesTheMenuReadsItAndPressesEnterForTheOwner()
    {
        await using var rig = await Rig.StartAsync(more: new Dictionary<string, string?>
        {
            ["Extensions:Directory"] = ExtensionEnableTests.SampleExtensions(),
            ["Entra:InitialAdminUpn"] = RelayFactory.DefaultUpn,
        });
        var admin = await rig.Factory.SignedInClientAsync(RelayFactory.DefaultUpn);
        var connection = JsonDocument.Parse(await admin.GetStringAsync("/api/admin/extensions")).RootElement
            .GetProperty("connections")[0].GetProperty("id").GetString();
        await admin.PutAsJsonAsync($"/api/admin/extensions/sample/connections/{connection}", new { grants = Array.Empty<object>() });

        var (_, owner) = await rig.OpenAndAttachAsync();
        await using var scope = owner;
        await owner.WaitForTextAsync("Sign On");
        await owner.SignOnAsync("pat", Password);
        await owner.WaitForTextAsync("IBM i Main Menu");

        var saw = await owner.WaitForAsync(m => IsExtension(m) && Message(m).StartsWith("Sample saw"), "sample's note");
        Assert.Equal("Sample saw main-menu: IBM i Main Menu", Message(saw));
        await owner.WaitForAsync(m => IsExtension(m) && Message(m) == "pressed Enter on main-menu", "the key, logged");
        // The IBM i got Enter on its menu, with nothing typed: the sample's, not the user's.
        await Wait.UntilAsync(() => rig.Host.Inputs.Count(i => i.Aid == 0xf1) >= 2, "the sample's Enter");
        Assert.Equal(0xf1, rig.Host.Inputs[^1].Aid);
    }
}
