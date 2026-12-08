using System.Text;
using ComputerUse.Core.Abstractions;
using ComputerUse.Core.Mcp;
using ComputerUse.Core.State;
using LinuxComputerUse.McpServer.Hyprland;
using LinuxComputerUse.McpServer.Linux;
using LinuxComputerUse.McpServer.X11;

namespace LinuxComputerUse.McpServer;

internal static class Program
{
    public static async Task<int> Main(string[] args)
    {
        Console.InputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
        Console.OutputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

        using var cts = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) =>
        {
            e.Cancel = true;
            cts.Cancel();
        };

        var session = LinuxSessionDetector.Detect();
        if (session == LinuxSessionType.Unknown)
        {
            Console.Error.WriteLine(
                "[LinuxComputerUse.McpServer] Warning: Neither HYPRLAND_INSTANCE_SIGNATURE nor DISPLAY is set. Defaulting to X11 backend.");
            session = LinuxSessionType.X11;
        }

        var safety = new LinuxSafetyGuard();
        var state = new SessionStateStore();
        using var overlay = new LinuxOverlayManager(session);

        IWindowManager windowManager;
        IWindowCaptureService captureService;
        IInputService inputService;

        if (session == LinuxSessionType.Hyprland)
        {
            windowManager = new HyprlandWindowManager(safety);
            captureService = new HyprlandCaptureService();
            inputService = new HyprlandInputService(windowManager, safety, state, overlay);
        }
        else
        {
            windowManager = new X11WindowManager(safety);
            captureService = new X11CaptureService();
            inputService = new X11InputService(windowManager, safety, state, overlay);
        }

        var accessibilityService = new AtSpiAccessibilityService(windowManager);
        var dispatcher = new ToolDispatcher(windowManager, captureService, accessibilityService, inputService, state, overlay);
        var server = new McpStdioServer(
            dispatcher,
            serverName: "linux-computer-use",
            serverVersion: "0.2.0");

        try
        {
            await server.RunAsync(cts.Token).ConfigureAwait(false);
            return 0;
        }
        catch (OperationCanceledException)
        {
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[LinuxComputerUse.McpServer] Fatal error: {ex}");
            return 1;
        }
    }
}
