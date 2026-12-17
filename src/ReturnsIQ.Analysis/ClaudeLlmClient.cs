using System.Text;
using System.Text.Json;

namespace ReturnsIQ.Analysis;

public sealed class ClaudeLlmClient : ILlmClient
{
    public const string DefaultModel = "claude-haiku-4-5-20251001";

    private readonly HttpClient _http;
    private readonly string _model;

    public ClaudeLlmClient(HttpClient http, string apiKey, string model = DefaultModel)
    {
        _http = http;
        _model = model;
        ClaudeHttp.Configure(http, apiKey);
    }

    public async Task<LlmResponse> CompleteAsync(string system, string user, int maxTokens, CancellationToken ct = default)
    {
        var body = JsonSerializer.Serialize(new
        {
            model = _model,
            max_tokens = maxTokens,
            temperature = 0,
            system,
            messages = new[] { new { role = "user", content = user } }
        });

        var (payload, ms) = await ClaudeHttp.PostMessagesAsync(_http, body, ct);
        return Parse(payload, ms);
    }

    private LlmResponse Parse(string payload, double ms)
    {
        try
        {
            using var doc = JsonDocument.Parse(payload);
            var root = doc.RootElement;
            var sb = new StringBuilder();
            foreach (var block in root.GetProperty("content").EnumerateArray())
                if (block.GetProperty("type").GetString() == "text")
                    sb.Append(block.GetProperty("text").GetString());
            var usage = root.GetProperty("usage");
            return new LlmResponse(sb.ToString(),
                new LlmUsage(usage.GetProperty("input_tokens").GetInt32(),
                             usage.GetProperty("output_tokens").GetInt32()),
                ms, _model);
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            throw new LlmException("Unexpected response shape from Claude API.");
        }
    }
}