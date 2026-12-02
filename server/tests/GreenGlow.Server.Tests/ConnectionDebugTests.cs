using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using GreenGlow.Server.Sessions;
using Microsoft.Extensions.Configuration;

namespace GreenGlow.Server.Tests;

/// <summary>DEBUG_CONNECTION: what the engine skips reaches the session owner's browsers only.</summary>
public sealed class ConnectionDebugTests
{
    private const string Password = "Zxq7731!pw";
    private const string Sam = "sam@example.com";

    private static bool IsDebug(JsonElement message) =>
        BrowserClient.TypeOf(message) == "event" && message.GetProperty("event").GetProperty("type").GetString() == "debug";

    private static string Message(JsonElement message) => message.GetProperty("event").GetProperty("message").GetString() ?? "";

    private static async Task<BrowserClient> SharedWithAsync(Rig rig, Guid id, string upn)
    {
        var owner = await rig.Factory.SignedInClientAsync();
        var response = await owner.PostAsJsonAsync($"/api/sessions/{id}/shares",
            new { recipients = new[] { new { upn, access = "full" } } });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var url = JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement.GetProperty("url").GetString()!;
        return new BrowserClient(await rig.Factory.ConnectAsync(id, upn: upn, share: Uri.UnescapeDataString(url.Split("?share=")[1])));
    }

    [Fact]
    public async Task OnTheOwnerSeesWhatTheEngineSkippedAndNoOneElseDoes()
    {
        await using var rig = await Rig.StartAsync(more: new Dictionary<string, string?> { ["DEBUG_CONNECTION"] = "true" });
        var (opened, owner) = await rig.OpenAndAttachAsync();
        await using var ownerScope = owner;
        await owner.WaitForTextAsync("Sign On");
        await using var sam = await SharedWithAsync(rig, opened.Id, Sam);
        await sam.WaitForTextAsync("Sign On");

        await owner.SignOnAsync("pat", Password);
        await owner.WaitForTextAsync("IBM i Main Menu");
        // The sign-on screen's password field is named, never shown.
        Assert.Contains(owner.Messages, m => IsDebug(m) && Message(m).EndsWith("a hidden input field, 10 long (not shown)"));
        Assert.DoesNotContain(owner.Messages, m => IsDebug(m) && Message(m).Contains(Password));
        // The fake main menu carries a WEA order, which the engine skips.
        await owner.WaitForAsync(m => IsDebug(m) && Message(m) == "Skipped a WEA order (extended attribute): type 0x01 value 0x22", "WEA note");
        await sam.WaitForTextAsync("IBM i Main Menu");
        Assert.DoesNotContain(sam.Messages, IsDebug);
    }

    [Fact]
    public async Task OffNoOneSeesIt()
    {
        await using var rig = await Rig.StartAsync();
        var (_, owner) = await rig.OpenAndAttachAsync();
        await using var ownerScope = owner;
        await owner.WaitForTextAsync("Sign On");
        await owner.SignOnAsync("pat", Password);
        await owner.WaitForTextAsync("IBM i Main Menu");
        Assert.DoesNotContain(owner.Messages, IsDebug);
    }

    [Theory]
    [InlineData("true", true)]
    [InlineData("TRUE", true)]
    [InlineData("1", true)]
    [InlineData("false", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void TheSettingIsReadFromTheEnvironmentsName(string? value, bool on)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["DEBUG_CONNECTION"] = value }).Build();
        Assert.Equal(on, ConnectionDebug.From(configuration).Enabled);
    }
}
