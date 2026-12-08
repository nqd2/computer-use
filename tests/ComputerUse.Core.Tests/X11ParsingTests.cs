using LinuxComputerUse.McpServer.Linux;
using LinuxComputerUse.McpServer.X11;
using Xunit;

namespace ComputerUse.Core.Tests;

public class X11ParsingTests
{
    private const string SampleWmctrlOutput = """
    0x01200003 -1 1001   0    0 1920   32 polybar.Polybar        archbox polybar-top
    0x04000007  0 2345 100  150 1280  720 Navigator.firefox      archbox Mozilla Firefox — GitHub
    0x04200012  0 2456  50   50  900  600 Alacritty.Alacritty    archbox user@archbox:~
    0x04400021  1 3100 200  100 1024  768 libreoffice-calc.Soffice archbox Budget 2026.ods - LibreOffice Calc
    """;

    [Fact]
    public void ParseWmctrlOutput_ParsesNormalWindowsAndSkipsStickyDesktopPanels()
    {
        var windows = X11WindowManager.ParseWmctrlOutput(SampleWmctrlOutput);

        Assert.Equal(3, windows.Count);

        var ff = windows[0];
        Assert.Equal(0x04000007, ff.Id);
        Assert.Equal(2345, ff.ProcessId);
        Assert.Equal(100, ff.Left);
        Assert.Equal(150, ff.Top);
        Assert.Equal(1280, ff.Width);
        Assert.Equal(720, ff.Height);
        Assert.Equal("firefox", ff.ClassName);
        Assert.Equal("Mozilla Firefox — GitHub", ff.Title);

        var calc = windows[2];
        Assert.Equal(0x04400021, calc.Id);
        Assert.Equal("Soffice", calc.ClassName);
        Assert.Equal("Budget 2026.ods - LibreOffice Calc", calc.Title);
    }

    [Fact]
    public void ParseWmctrlOutput_FiltersBlockedTerminalsWhenSafetyGuardProvided()
    {
        var safety = new LinuxSafetyGuard(
            currentPid: 99999,
            runningProcessNamesProvider: () => [],
            processNameByPidProvider: pid => pid == 2456 ? "alacritty" : "firefox",
            ancestorPids: []);

        var windows = X11WindowManager.ParseWmctrlOutput(SampleWmctrlOutput, safety);

        Assert.Equal(2, windows.Count);
        Assert.DoesNotContain(windows, w => w.ClassName.Equals("Alacritty", StringComparison.OrdinalIgnoreCase));
    }
}
