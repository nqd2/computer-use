using System.Text.Json;
using System.Text.Json.Nodes;

namespace ComputerUse.Core.Mcp;

public sealed class McpStdioServer
{
    public const string DefaultServerName = "win-computer-use";
    public const string DefaultServerVersion = "0.2.0";
    private const string ProtocolVersion = "2024-11-05";

    private readonly ToolDispatcher _dispatcher;
    private readonly TextReader _input;
    private readonly TextWriter _output;
    private readonly string _serverName;
    private readonly string _serverVersion;

    public McpStdioServer(
        ToolDispatcher dispatcher,
        TextReader? input = null,
        TextWriter? output = null,
        string serverName = DefaultServerName,
        string serverVersion = DefaultServerVersion)
    {
        _dispatcher = dispatcher;
        _input = input ?? Console.In;
        _output = output ?? Console.Out;
        _serverName = serverName;
        _serverVersion = serverVersion;
    }

    public async Task RunAsync(CancellationToken ct = default)
    {
        while (!ct.IsCancellationRequested)
        {
            string? line = await _input.ReadLineAsync(ct).ConfigureAwait(false);
            if (line == null) break;
            if (string.IsNullOrWhiteSpace(line)) continue;

            var response = await HandleMessageAsync(line, ct).ConfigureAwait(false);
            if (response != null)
            {
                await _output.WriteLineAsync(response.ToJsonString()).ConfigureAwait(false);
                await _output.FlushAsync(ct).ConfigureAwait(false);
            }
        }
    }

    public async Task<JsonObject?> HandleMessageAsync(string rawJson, CancellationToken ct = default)
    {
        JsonNode? parsed;
        try
        {
            parsed = JsonNode.Parse(rawJson);
        }
        catch (JsonException ex)
        {
            return MakeError(null, -32700, $"Parse error: {ex.Message}");
        }

        if (parsed is not JsonObject req)
        {
            return MakeError(null, -32600, "Invalid Request: expected JSON object.");
        }

        JsonNode? id = req["id"]?.DeepClone();
        string? method = req["method"]?.GetValue<string>();
        JsonObject? @params = req["params"] as JsonObject;

        if (string.IsNullOrEmpty(method))
        {
            return id != null ? MakeError(id, -32600, "Invalid Request: missing method.") : null;
        }

        // Notifications have no id and expect no response
        if (id == null)
        {
            return null;
        }

        try
        {
            return method switch
            {
                "initialize" => MakeResult(id, new JsonObject
                {
                    ["protocolVersion"] = ProtocolVersion,
                    ["capabilities"] = new JsonObject
                    {
                        ["tools"] = new JsonObject { ["listChanged"] = false }
                    },
                    ["serverInfo"] = new JsonObject
                    {
                        ["name"] = _serverName,
                        ["version"] = _serverVersion
                    }
                }),
                "ping" => MakeResult(id, new JsonObject()),
                "tools/list" => MakeResult(id, new JsonObject
                {
                    ["tools"] = _dispatcher.GetToolDefinitions()
                }),
                "tools/call" => await HandleToolCallAsync(id, @params, ct).ConfigureAwait(false),
                _ => MakeError(id, -32601, $"Method not found: {method}")
            };
        }
        catch (Exception ex)
        {
            return MakeError(id, -32603, $"Internal error: {ex.Message}");
        }
    }

    private async Task<JsonObject> HandleToolCallAsync(JsonNode id, JsonObject? @params, CancellationToken ct)
    {
        string? toolName = @params?["name"]?.GetValue<string>();
        if (string.IsNullOrWhiteSpace(toolName))
        {
            return MakeError(id, -32602, "Invalid params: missing tool name.");
        }

        var args = @params?["arguments"] as JsonObject;
        var result = await _dispatcher.DispatchAsync(toolName, args, ct).ConfigureAwait(false);
        return MakeResult(id, result);
    }

    private static JsonObject MakeResult(JsonNode id, JsonObject result) => new()
    {
        ["jsonrpc"] = "2.0",
        ["id"] = id,
        ["result"] = result
    };

    private static JsonObject MakeError(JsonNode? id, int code, string message) => new()
    {
        ["jsonrpc"] = "2.0",
        ["id"] = id,
        ["error"] = new JsonObject
        {
            ["code"] = code,
            ["message"] = message
        }
    };
}
