using System.Diagnostics;

namespace ReturnsIQ.Analysis;

public sealed class LoggingLlmClient(ILlmClient inner, string component, string runId) : ILlmClient
{
    public async Task<LlmResponse> CompleteAsync(string system, string user, int maxTokens, CancellationToken ct = default)
    {
        var sw = Stopwatch.StartNew();
        try
        {
            var r = await inner.CompleteAsync(system, user, maxTokens, ct);
            JsonlLog.Write("llm-calls.jsonl", new
            {
                ts = DateTime.UtcNow,
                runId,
                component,
                model = r.Model,
                status = "ok",
                inputTokens = r.Usage.InputTokens,
                outputTokens = r.Usage.OutputTokens,
                costUsd = r.FromCache ? 0 : CostCalculator.Estimate(r.Usage.InputTokens, r.Usage.OutputTokens),
                latencyMs = Math.Round(r.LatencyMs),
                fromCache = r.FromCache,
                userChars = user.Length
            });
            return r;
        }
        catch (LlmException ex)
        {
            JsonlLog.Write("llm-calls.jsonl", new
            {
                ts = DateTime.UtcNow,
                runId,
                component,
                status = "error",
                error = ex.Message.Length > 200 ? ex.Message[..200] : ex.Message,
                latencyMs = Math.Round(sw.Elapsed.TotalMilliseconds)
            });
            throw;
        }
    }
}