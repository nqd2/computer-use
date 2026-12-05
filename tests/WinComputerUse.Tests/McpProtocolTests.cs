using System.Text.Json.Nodes;
using WinComputerUse.McpServer.Mcp;
using WinComputerUse.McpServer.Models;
using WinComputerUse.McpServer.Overlay;
using WinComputerUse.McpServer.Safety;
using WinComputerUse.McpServer.Services;
using WinComputerUse.McpServer.State;
using Xunit;

namespace WinComputerUse.Tests;

public sealed class McpProtocolTests
{
    private sealed class NoopOverlay : IOverlayController
    {
        public bool IsCancelled { get; set; }
        public void ShowForWindow(WindowDetails window) { }
        public void UpdateCursorPosition(int screenX, int screenY) { }
        public void ShowClickRipple(int screenX, int screenY) { }
        public void ResetCancellation() => IsCancelled = false;
        public void Hide() { }
        public void Dispose() { }
    }

    private static McpStdioServer CreateServer()
    {
        var safety = new SafetyGuard();
        var state = new SessionStateStore();
        var overlay = new NoopOverlay();
        var winMgr = new WindowManager(safety);
        var cap = new WindowCaptureService();
        var uia = new UiAutomationService();
        var input = new InputService(winMgr, safety, state, overlay);
        var dispatcher = new ToolDispatcher(winMgr, cap, uia, input, state, overlay);
        return new McpStdioServer(dispatcher);
    }

    [Fact]
    public async Task InitializeAndListToolsWork()
    {
        var server = CreateServer();

        var initResp = await server.HandleMessageAsync("""{"jsonrpc":"2.0","id":1,"method":"initialize","params":{}}""");
        Assert.NotNull(initResp);
        Assert.Equal("win-computer-use", initResp!["result"]!["serverInfo"]!["name"]!.GetValue<string>());

        var listResp = await server.HandleMessageAsync("""{"jsonrpc":"2.0","id":2,"method":"tools/list","params":{}}""");
        Assert.NotNull(listResp);
        var tools = listResp!["result"]!["tools"]!.AsArray();
        Assert.Equal(16, tools.Count);
    }

    [Fact]
    public async Task NotificationReturnsNull()
    {
        var server = CreateServer();
        var resp = await server.HandleMessageAsync("""{"jsonrpc":"2.0","method":"notifications/initialized"}""");
        Assert.Null(resp);
    }
}
