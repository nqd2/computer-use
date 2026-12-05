using WinComputerUse.McpServer.Models;
using WinComputerUse.McpServer.Safety;
using Xunit;

namespace WinComputerUse.Tests;

public sealed class SafetyGuardTests
{
    private readonly SafetyGuard _guard = new();

    [Theory]
    [InlineData("WindowsTerminal")]
    [InlineData("cmd")]
    [InlineData("powershell")]
    [InlineData("pwsh")]
    [InlineData("1Password")]
    [InlineData("Bitwarden")]
    [InlineData("KeePassXC")]
    [InlineData("CredentialUIBroker")]
    [InlineData("LockApp")]
    [InlineData("SecHealthUI")]
    [InlineData("Antigravity")]
    public void BlocksProhibitedProcesses(string proc)
    {
        Assert.True(_guard.IsProcessBlocked(proc));
    }

    [Theory]
    [InlineData("notepad")]
    [InlineData("calc")]
    [InlineData("mspaint")]
    [InlineData("Code")]
    public void AllowsNormalApps(string proc)
    {
        Assert.False(_guard.IsProcessBlocked(proc));
    }

    [Fact]
    public void BlocksWindowsRunDialog()
    {
        Assert.True(_guard.IsWindowBlocked("explorer", "#32770", "Run", 99999));
        Assert.False(_guard.IsWindowBlocked("explorer", "CabinetWClass", "Downloads", 99999));
    }

    [Theory]
    [InlineData("Win+r")]
    [InlineData("Windows+e")]
    [InlineData("Meta+l")]
    [InlineData("Super_L+d")]
    [InlineData("Ctrl+Alt+Delete")]
    public void BlocksForbiddenKeyChords(string chord)
    {
        Assert.Throws<SafetyViolationException>(() => _guard.ValidateKeyChord(chord));
    }

    [Theory]
    [InlineData("Control_L+a")]
    [InlineData("Control_L+Shift_L+period")]
    [InlineData("Alt+Tab")]
    [InlineData("Return")]
    [InlineData("KP_0")]
    public void AllowsNormalKeyChords(string chord)
    {
        _guard.ValidateKeyChord(chord);
    }

    [Theory]
    [InlineData("powershell.exe")]
    [InlineData("C:\\Windows\\System32\\cmd.exe")]
    [InlineData("C:\\scripts\\run.ps1")]
    [InlineData("C:\\scripts\\test.bat")]
    public void BlocksLaunchingShellsAndScripts(string target)
    {
        Assert.Throws<SafetyViolationException>(() => _guard.ValidateLaunchTarget(target));
    }
}
