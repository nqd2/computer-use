using System.Text;
using WinComputerUse.McpServer.Mcp;
using WinComputerUse.McpServer.Overlay;
using WinComputerUse.McpServer.Safety;
using WinComputerUse.McpServer.Services;
using WinComputerUse.McpServer.State;

namespace WinComputerUse.McpServer;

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

        var safety = new SafetyGuard();
        var state = new SessionStateStore();
        using var overlay = new OverlayManager();
        var windowManager = new WindowManager(safety);
        var captureService = new WindowCaptureService();
        var uiaService = new UiAutomationService();
        var inputService = new InputService(windowManager, safety, state, overlay);
        var dispatcher = new ToolDispatcher(windowManager, captureService, uiaService, inputService, state, overlay);
        var server = new McpStdioServer(dispatcher);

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
            Console.Error.WriteLine($"[WinComputerUse.McpServer] Fatal error: {ex}");
            return 1;
        }
    }
}
