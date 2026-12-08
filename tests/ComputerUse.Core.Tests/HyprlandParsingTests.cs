using System.Buffers.Binary;
using LinuxComputerUse.McpServer.Hyprland;
using LinuxComputerUse.McpServer.Linux;
using Xunit;

namespace ComputerUse.Core.Tests;

public class HyprlandParsingTests
{
    private const string SampleClientsJson = """
    [
      {
        "address": "0x55a8f1c2d000",
        "mapped": true,
        "hidden": false,
        "at": [100, 120],
        "size": [1280, 720],
        "workspace": { "id": 1, "name": "1" },
        "class": "firefox",
        "title": "Antigravity Docs - Mozilla Firefox",
        "pid": 4210
      },
      {
        "address": "0x55a8f1c2e111",
        "mapped": true,
        "hidden": false,
        "at": [0, 0],
        "size": [900, 600],
        "workspace": { "id": 1, "name": "1" },
        "class": "kitty",
        "title": "kitty",
        "pid": 4211
      },
      {
        "address": "0x55a8f1c2f222",
        "mapped": false,
        "hidden": false,
        "at": [10, 10],
        "size": [400, 300],
        "workspace": { "id": 2, "name": "2" },
        "class": "code",
        "title": "Unmapped Window",
        "pid": 4212
      },
      {
        "address": "0x55a8f1c2f333",
        "mapped": true,
        "hidden": true,
        "at": [10, 10],
        "size": [400, 300],
        "workspace": { "id": 2, "name": "2" },
        "class": "code",
        "title": "Hidden Window",
        "pid": 4213
      }
    ]
    """;

    private const string SampleMonitorsJson = """
    [
      {
        "id": 0,
        "name": "eDP-1",
        "x": 0,
        "y": 0,
        "width": 2560,
        "height": 1600,
        "scale": 1.25,
        "focused": true
      },
      {
        "id": 1,
        "name": "DP-1",
        "x": 2048,
        "y": 0,
        "width": 3840,
        "height": 2160,
        "scale": 1.5,
        "focused": false
      }
    ]
    """;

    [Fact]
    public void ParseClientsJson_ParsesVisibleMappedWindowsAndSkipsHiddenOrUnmapped()
    {
        var windows = HyprlandWindowManager.ParseClientsJson(SampleClientsJson);

        Assert.Equal(2, windows.Count);
        var ff = windows[0];
        Assert.Equal(0x55a8f1c2d000, ff.Id);
        Assert.Equal("firefox", ff.App);
        Assert.Equal("Antigravity Docs - Mozilla Firefox", ff.Title);
        Assert.Equal(4210, ff.ProcessId);
        Assert.Equal(100, ff.Left);
        Assert.Equal(120, ff.Top);
        Assert.Equal(1280, ff.Width);
        Assert.Equal(720, ff.Height);
    }

    [Fact]
    public void ParseClientsJson_FiltersBlockedTerminalsWhenSafetyGuardProvided()
    {
        var safety = new LinuxSafetyGuard(
            currentPid: 99999,
            runningProcessNamesProvider: () => [],
            processNameByPidProvider: pid => pid == 4211 ? "kitty" : "firefox",
            ancestorPids: []);

        var windows = HyprlandWindowManager.ParseClientsJson(SampleClientsJson, safety);

        Assert.Single(windows);
        Assert.Equal("firefox", windows[0].App);
    }

    [Fact]
    public void ParseMonitorsJson_ParsesFractionalScalesAndMatchesWindowMonitor()
    {
        var monitors = HyprlandCaptureService.ParseMonitorsJson(SampleMonitorsJson);

        Assert.Equal(2, monitors.Count);
        Assert.Equal(1.25, monitors[0].Scale, precision: 3);
        Assert.Equal(1.5, monitors[1].Scale, precision: 3);

        var windows = HyprlandWindowManager.ParseClientsJson(SampleClientsJson);
        var matched = HyprlandCaptureService.FindMonitorForWindow(monitors, windows[0]);

        Assert.NotNull(matched);
        Assert.Equal("eDP-1", matched!.Name);
        Assert.Equal(1.25, matched.Scale, precision: 3);
    }

    [Fact]
    public void ReadPngDimensions_ExtractsWidthAndHeightFromIhdr()
    {
        byte[] fakePng = new byte[24];
        fakePng[0] = 0x89; fakePng[1] = 0x50; fakePng[2] = 0x4E; fakePng[3] = 0x47;
        fakePng[12] = (byte)'I'; fakePng[13] = (byte)'H'; fakePng[14] = (byte)'D'; fakePng[15] = (byte)'R';
        BinaryPrimitives.WriteInt32BigEndian(fakePng.AsSpan(16, 4), 1600);
        BinaryPrimitives.WriteInt32BigEndian(fakePng.AsSpan(20, 4), 900);

        var (w, h) = HyprlandCaptureService.ReadPngDimensions(fakePng, 100, 100);
        Assert.Equal(1600, w);
        Assert.Equal(900, h);
    }
}
