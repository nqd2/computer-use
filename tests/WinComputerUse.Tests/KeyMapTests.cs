using WinComputerUse.McpServer.Services;
using Xunit;

namespace WinComputerUse.Tests;

public sealed class KeyMapTests
{
    [Fact]
    public void ParsesMultiModifierChord()
    {
        var keys = KeyMap.ParseChord("Control_L+Shift_L+period");
        Assert.Equal(3, keys.Count);
        Assert.Equal(0xA2, keys[0].Vk); // LControl
        Assert.Equal(0xA0, keys[1].Vk); // LShift
        Assert.Equal(0xBE, keys[2].Vk); // OEM_PERIOD
    }

    [Theory]
    [InlineData("Return", 0x0D)]
    [InlineData("Tab", 0x09)]
    [InlineData("KP_0", 0x60)]
    [InlineData("Numpad_Add", 0x6B)]
    [InlineData("F12", 0x7B)]
    [InlineData("a", 0x41)]
    public void ResolvesStandardAndX11Keysyms(string token, ushort expectedVk)
    {
        var (vk, _) = KeyMap.ResolveSingleKey(token);
        Assert.Equal(expectedVk, vk);
    }

    [Fact]
    public void ThrowsOnUnknownKey()
    {
        Assert.Throws<ArgumentException>(() => KeyMap.ResolveSingleKey("DefinitelyNotAKey"));
    }
}
