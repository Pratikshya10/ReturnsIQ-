using System.Text.Json;
using ModelContextProtocol;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace ReturnsIQ.Agent;

public sealed class McpToolHost : IToolHost, IAsyncDisposable
{
    private readonly McpClient _client;
    public IReadOnlyList<ToolDef> Tools { get; }

    private McpToolHost(McpClient client, IReadOnlyList<ToolDef> tools)
    {
        _client = client;
        Tools = tools;
    }

    public static async Task<McpToolHost> ConnectAsync(string serverDll, CancellationToken ct = default)
    {
        var transport = new StdioClientTransport(new StdioClientTransportOptions
        {
            Name = "ReturnsIQ",
            Command = "dotnet",
            Arguments = [serverDll],
        });

        var client = await McpClient.CreateAsync(transport, cancellationToken: ct);   // starts the process + handshake
        var tools = (await client.ListToolsAsync(cancellationToken: ct))               // discovery: tools/list
            .Select(t => new ToolDef(t.Name, t.Description ?? "", t.JsonSchema))
            .ToList();
        return new McpToolHost(client, tools);
    }

    public async Task<ToolCallResult> CallAsync(string name, JsonElement input, CancellationToken ct)
    {
        var args = new Dictionary<string, object?>();
        if (input.ValueKind == JsonValueKind.Object)
            foreach (var p in input.EnumerateObject())
                args[p.Name] = p.Value.Clone();

        try
        {
            var result = await _client.CallToolAsync(name, args, cancellationToken: ct);   // tools/call
            var text = string.Join("\n", result.Content.OfType<TextContentBlock>().Select(b => b.Text));
            return new ToolCallResult(text, result.IsError == true);
        }
        catch (McpException ex)
        {
            return new ToolCallResult(ex.Message, true);
        }
    }

    public ValueTask DisposeAsync() => _client.DisposeAsync();
}