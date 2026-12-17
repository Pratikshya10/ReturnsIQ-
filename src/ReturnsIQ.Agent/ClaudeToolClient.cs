using System.Text.Json;
using System.Text.Json.Nodes;
using ReturnsIQ.Analysis;

namespace ReturnsIQ.Agent;

public sealed class ClaudeToolClient : IToolChatClient
{
    private readonly HttpClient _http;
    private readonly string _model;

    public ClaudeToolClient(HttpClient http, string apiKey, string model = ClaudeLlmClient.DefaultModel)
    {
        _http = http;
        _model = model;
        ClaudeHttp.Configure(http, apiKey, timeoutSeconds: 60);
    }

    public async Task<ToolChatResponse> SendAsync(string system, JsonArray messages, JsonArray tools, int maxTokens, CancellationToken ct)
    {
        var body = new JsonObject
        {
            ["model"] = _model,
            ["max_tokens"] = maxTokens,
            ["temperature"] = 0,
            ["system"] = system,
            ["messages"] = messages.DeepClone(),
            ["tools"] = tools.DeepClone()
        }.ToJsonString();

        var (payload, ms) = await ClaudeHttp.PostMessagesAsync(_http, body, ct);

        try
        {
            var root = JsonNode.Parse(payload)!;
            var usage = root["usage"]!;
            return new ToolChatResponse(
                root["stop_reason"]?.GetValue<string>() ?? "",
                root["content"]!.DeepClone().AsArray(),
                new LlmUsage(usage["input_tokens"]!.GetValue<int>(), usage["output_tokens"]!.GetValue<int>()),
                ms);
        }
        catch (Exception ex) when (ex is JsonException or NullReferenceException or InvalidOperationException or InvalidCastException)
        {
            throw new LlmException("Unexpected response shape from Claude API.");
        }
    }
}