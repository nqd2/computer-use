using ComputerUse.Core.Models;
using ComputerUse.Core.Safety;
using ComputerUse.Core.Services;
using Xunit;

namespace WinComputerUse.Tests;

public sealed class CoreCrossPlatformTests
{
    [Theory]
    [InlineData("kitty")]
    [InlineData("alacritty")]
    [InlineData("wezterm")]
    [InlineData("foot")]
    [InlineData("ghostty")]
    [InlineData("gnome-terminal")]
    [InlineData("konsole")]
    [InlineData("hyprlock")]
    [InlineData("swaylock")]
    [InlineData("i3lock")]
    [InlineData("polkit")]
    [InlineData("gcr-prompter")]
    [InlineData("pinentry")]
    [InlineData("LinuxComputerUse.McpServer")]
    public void SafetyRulesBlocksLinuxSensitiveProcesses(string proc)
    {
        Assert.True(SafetyRules.IsProcessBlocked(proc));
    }

    [Theory]
    [InlineData("Ctrl+Alt+F1")]
    [InlineData("Control_L+Alt_L+F7")]
    [InlineData("Ctrl+Alt+F12")]
    [InlineData("Super_L+Return")]
    public void SafetyRulesBlocksLinuxVtSwitchesAndSuper(string chord)
    {
        Assert.Throws<SafetyViolationException>(() => SafetyRules.ValidateKeyChord(chord));
    }

    [Fact]
    public void SafetyRulesBlocksShellScripts()
    {
        Assert.Throws<SafetyViolationException>(() => SafetyRules.ValidateLaunchTarget("/tmp/evil.sh"));
    }

    [Fact]
    public void BezierMotionGeneratesSmoothGlideAndDragPaths()
    {
        var glide = BezierMotion.GenerateGlidePath(0, 0, 500, 300);
        Assert.InRange(glide.Count, 12, 33);
        Assert.Equal(500, glide[^1].X);
        Assert.Equal(300, glide[^1].Y);
        Assert.Equal(0, glide[^1].DelayMs);

        var shortGlide = BezierMotion.GenerateGlidePath(10, 10, 11, 11);
        Assert.Single(shortGlide);
        Assert.Equal(11, shortGlide[0].X);
        Assert.Equal(11, shortGlide[0].Y);

        var drag = BezierMotion.GenerateDragPath(100, 100, 300, 200);
        Assert.Equal(22, drag.Count);
        Assert.Equal(300, drag[^1].X);
        Assert.Equal(200, drag[^1].Y);
    }

    [Fact]
    public void KeyMapMapsX11AndEvdevCorrectly()
    {
        Assert.Equal("Control_L+Shift_L+period", KeyMap.ToX11Chord("ctrl+shift+period"));
        Assert.Equal("Return", KeyMap.ToX11Chord("Enter"));

        var evdev = KeyMap.ToEvdevCodes("Control_L+a");
        Assert.Equal([29, 30], evdev);
    }
}
