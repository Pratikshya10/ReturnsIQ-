using System.Diagnostics;
using System.Text.Json.Nodes;
using ReturnsIQ.Analysis;

namespace ReturnsIQ.Agent;

public sealed class LoggingToolChatClient(IToolChatClient inner, string runId, string model) : IToolChatClient
{
    public async Task<ToolChatResponse> SendAsync(string system, JsonArray messages, JsonArray tools, int maxTokens, CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        try
        {
            var r = await inner.SendAsync(system, messages, tools, maxTokens, ct);
            JsonlLog.Write("llm-calls.jsonl", new
            {
                ts = DateTime.UtcNow,
                runId,
                component = "agent",
                model,
                status = "ok",
                inputTokens = r.Usage.InputTokens,
                outputTokens = r.Usage.OutputTokens,
                costUsd = CostCalculator.Estimate(r.Usage.InputTokens, r.Usage.OutputTokens),
                latencyMs = Math.Round(r.LatencyMs),
                fromCache = false,
                stopReason = r.StopReason,
                messageCount = messages.Count
            });
            return r;
        }
        catch (LlmException ex)
        {
            JsonlLog.Write("llm-calls.jsonl", new
            {
                ts = DateTime.UtcNow,
                runId,
                component = "agent",
                status = "error",
                error = ex.Message.Length > 200 ? ex.Message[..200] : ex.Message,
                latencyMs = Math.Round(sw.Elapsed.TotalMilliseconds)
            });
            throw;
        }
    }
}