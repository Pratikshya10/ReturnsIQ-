using System.Text.Json;
using System.Text.Json.Nodes;
using ReturnsIQ.Analysis;

namespace ReturnsIQ.Agent;

public record ToolDef(string Name, string Description, JsonElement InputSchema);
public record ToolCallResult(string Text, bool IsError);

public interface IToolHost
{
    IReadOnlyList<ToolDef> Tools { get; }
    Task<ToolCallResult> CallAsync(string name, JsonElement input, CancellationToken ct);
}

public record ToolChatResponse(string StopReason, JsonArray Content, LlmUsage Usage, double LatencyMs);

public interface IToolChatClient
{
    Task<ToolChatResponse> SendAsync(string system, JsonArray messages, JsonArray tools, int maxTokens, CancellationToken ct);
}