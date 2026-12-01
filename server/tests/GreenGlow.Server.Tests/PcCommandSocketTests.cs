using GreenGlow.FakeHost;

namespace GreenGlow.Server.Tests;

/// <summary>STRPCCMD through the server: the fake IBM i's main menu options 5 and 6.</summary>
public sealed class PcCommandSocketTests
{
    private const string Password = "Zxq7731!pw";

    [Fact]
    public async Task OnlyTheBrowserAtTheKeyboardGetsThePcCommandAndTheEngineAnswersEnter()
    {
        await using var rig = await Rig.StartAsync();
        var (opened, first) = await rig.OpenAndAttachAsync();
        await using var firstScope = first;
        await first.WaitForTextAsync("Sign On");
        await using var second = await BrowserClient.AttachAsync(rig.Factory, opened.Id);
        await second.WaitForAsync(m => BrowserClient.TypeOf(m) == "control", "control");

        await first.SignOnAsync("pat", Password);
        await first.WaitForTextAsync("IBM i Main Menu");
        var mark1 = first.Mark;
        var mark2 = second.Mark;
        await first.ClickAsync(20, 7);
        await first.TypeAsync("5");
        await first.PressAsync("Enter");

        var message = await first.WaitForAsync(
            m => BrowserClient.TypeOf(m) == "event" && m.GetProperty("event").GetProperty("type").GetString() == "pc-command",
            "pc-command",
            mark1);
        var e = message.GetProperty("event");
        Assert.Equal($"rundll32 url.dll,FileProtocolHandler {FakeIbmI.PcWebPageUrl}", e.GetProperty("command").GetString());
        Assert.False(e.GetProperty("wait").GetBoolean());

        // The fake IBM i got Enter for the STRPCCMD screen and went back to its menu.
        await first.WaitForTextAsync("PC command started", mark1);
        await second.WaitForTextAsync("PC command started", mark2);
        Assert.Equal(0xf1, rig.Host.Inputs[^1].Aid);
        Assert.DoesNotContain(
            second.Messages.Skip(mark2),
            m => BrowserClient.TypeOf(m) == "event" && m.GetProperty("event").GetProperty("type").GetString() == "pc-command");
        // The STRPCCMD screen itself is never sent to a browser.
        Assert.DoesNotContain(first.Messages.Skip(mark1), m => BrowserClient.TypeOf(m) == "screen" && new ScreenView(m.GetProperty("snapshot")).Text.Contains("PCO"));
    }
}
