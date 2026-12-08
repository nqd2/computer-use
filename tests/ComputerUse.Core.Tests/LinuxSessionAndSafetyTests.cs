using ComputerUse.Core.Models;
using ComputerUse.Core.Safety;
using LinuxComputerUse.McpServer.Linux;
using Xunit;

namespace ComputerUse.Core.Tests;

public class LinuxSessionAndSafetyTests
{
    [Fact]
    public void LinuxSessionDetector_DetectsHyprlandOverX11WhenSignatureSet()
    {
        var env = new Dictionary<string, string?>
        {
            ["HYPRLAND_INSTANCE_SIGNATURE"] = "abc123_1700000000",
            ["DISPLAY"] = ":0"
        };

        var session = LinuxSessionDetector.Detect(k => env.GetValueOrDefault(k));
        Assert.Equal(LinuxSessionType.Hyprland, session);
    }

    [Fact]
    public void LinuxSessionDetector_DetectsX11WhenDisplaySetWithoutHyprland()
    {
        var env = new Dictionary<string, string?>
        {
            ["DISPLAY"] = ":0"
        };

        var session = LinuxSessionDetector.Detect(k => env.GetValueOrDefault(k));
        Assert.Equal(LinuxSessionType.X11, session);
    }

    [Fact]
    public void LinuxSessionDetector_ReturnsUnknownWhenHeadless()
    {
        var session = LinuxSessionDetector.Detect(_ => null);
        Assert.Equal(LinuxSessionType.Unknown, session);
    }

    [Theory]
    [InlineData("kitty")]
    [InlineData("alacritty")]
    [InlineData("wezterm-gui")]
    [InlineData("foot")]
    [InlineData("ghostty")]
    [InlineData("gnome-terminal")]
    [InlineData("konsole")]
    [InlineData("hyprlock")]
    [InlineData("swaylock")]
    [InlineData("i3lock")]
    [InlineData("gnome-screensaver")]
    [InlineData("polkit-gnome-authentication-agent-1")]
    [InlineData("hyprpolkitagent")]
    [InlineData("KeePassXC")]
    public void LinuxSafetyGuard_BlocksTerminalsLockscreensPolkitAndPasswordManagers(string procName)
    {
        var guard = new LinuxSafetyGuard(
            currentPid: 5000,
            runningProcessNamesProvider: () => [],
            processNameByPidProvider: _ => null,
            ancestorPids: []);

        Assert.True(guard.IsProcessBlocked(procName));
    }

    [Theory]
    [InlineData("hyprlock")]
    [InlineData("swaylock")]
    [InlineData("i3lock")]
    [InlineData("xscreensaver")]
    [InlineData("gnome-screensaver")]
    public void LinuxSafetyGuard_DetectsLockedDesktopFromRunningProcesses(string lockProc)
    {
        var guard = new LinuxSafetyGuard(
            currentPid: 5000,
            runningProcessNamesProvider: () => ["firefox", lockProc, "systemd"],
            processNameByPidProvider: _ => null,
            ancestorPids: []);

        Assert.True(guard.IsDesktopLocked());

        var normalWin = new WindowDetails(1, "firefox", "firefox", null, "Docs", "firefox", 1001, 0, 0, 800, 600, 96);
        Assert.Throws<SafetyViolationException>(() => guard.ValidateTargetWindow(normalWin));
    }

    [Fact]
    public void LinuxSafetyGuard_BlocksAncestorSelfLoopPids()
    {
        var guard = new LinuxSafetyGuard(
            currentPid: 5000,
            runningProcessNamesProvider: () => [],
            processNameByPidProvider: _ => "code",
            ancestorPids: [4999, 4500]);

        Assert.True(guard.IsWindowBlocked("code", "code", "My Workspace", processId: 4999));
        Assert.True(guard.IsWindowBlocked("code", "code", "My Workspace", processId: 5000));
        Assert.False(guard.IsWindowBlocked("code", "code", "My Workspace", processId: 7777));
    }

    [Theory]
    [InlineData("Ctrl+Alt+F2")]
    [InlineData("Control_L+Alt_L+F1")]
    [InlineData("Super_L")]
    [InlineData("Super_L+l")]
    [InlineData("Ctrl+Alt+Delete")]
    public void LinuxSafetyGuard_BlocksDangerousKeyChords(string chord)
    {
        var guard = new LinuxSafetyGuard(
            currentPid: 5000,
            runningProcessNamesProvider: () => [],
            processNameByPidProvider: _ => null,
            ancestorPids: []);

        Assert.Throws<SafetyViolationException>(() => guard.ValidateKeyChord(chord));
    }

    [Fact]
    public void SafetyRules_AllowsNormalKeyChords()
    {
        var ex = Record.Exception(() =>
        {
            SafetyRules.ValidateKeyChord("Ctrl+c");
            SafetyRules.ValidateKeyChord("Control_L+Shift_L+p");
            SafetyRules.ValidateKeyChord("Return");
        });

        Assert.Null(ex);
    }

    [Fact]
    public void LinuxDesktopApps_ParsesStandardDesktopEntry()
    {
        const string desktopContent = """
        [Desktop Entry]
        Type=Application
        Name=Firefox Web Browser
        Exec=/usr/lib/firefox/firefox %u
        StartupWMClass=firefox
        Terminal=false
        NoDisplay=false
        """;

        var entry = LinuxDesktopApps.ParseDesktopEntry(desktopContent, "firefox");
        Assert.NotNull(entry);
        Assert.Equal("firefox", entry!.DesktopId);
        Assert.Equal("Firefox Web Browser", entry.Name);
        Assert.Equal("firefox", entry.StartupWmClass);
        Assert.Equal("firefox", LinuxDesktopApps.ExtractExecBinary(entry.Exec));
        Assert.Equal("/usr/lib/firefox/firefox", LinuxDesktopApps.StripDesktopFieldCodes(entry.Exec));
    }

    [Fact]
    public void AtSpiAccessibilityService_ParsesCaptureJsonIntoIndexedElements()
    {
        const string sampleAtSpi = """
        {
          "focused": "push button \"Save\"",
          "elements": [
            {
              "index": 0,
              "role": "push button",
              "name": "Save",
              "x": 100, "y": 200, "w": 80, "h": 30,
              "depth": 2,
              "enabled": true,
              "focused": true,
              "actions": ["click"],
              "path": [0, 1, 3]
            }
          ]
        }
        """;

        var (state, elements) = AtSpiAccessibilityService.ParseAtSpiCaptureJson(sampleAtSpi, 4210, "Editor");
        Assert.Single(elements);
        Assert.Equal("push button \"Save\"", state.FocusedElement);
        Assert.Contains("[0] push button \"Save\" (140,215 80x30) [focused]", state.Tree);
        Assert.Equal(140, elements[0].ScreenX);
        Assert.Equal(215, elements[0].ScreenY);
        Assert.IsType<AtSpiElementHandle>(elements[0].NativeElement);
    }
}
