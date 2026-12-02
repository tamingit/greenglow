using GreenGlow.Server.Configuration;

namespace GreenGlow.Server.Tests;

/// <summary>Colours (#rrggbb) as themes take them; systems themselves have none any more.</summary>
public sealed class SystemColorTests
{
    [Theory]
    [InlineData("#a1B2c3", "#a1b2c3")]
    [InlineData(" #000000 ", "#000000")]
    [InlineData("a1b2c3", null)]
    [InlineData("#abc", null)]
    [InlineData("#gggggg", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void ColoursAreSixDigitHex(string? text, string? expected) => Assert.Equal(expected, SystemColor.Parse(text));

    [Fact]
    public void AnOlderSeedWithAColourStillStarts()
    {
        var seeded = ConnectionSeed.Parse("seed", """{"connections":[{"name":"t","url":"tcp://h","color":"amber"}]}""");
        Assert.Equal("t", seeded.Single().Name);
    }
}
