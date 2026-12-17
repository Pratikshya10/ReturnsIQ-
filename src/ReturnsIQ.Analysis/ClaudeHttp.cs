using System.Diagnostics;
using System.Net;
using System.Text;

namespace ReturnsIQ.Analysis;

public static class ClaudeHttp
{
    private const int MaxAttempts = 3;

    public static void Configure(HttpClient http, string apiKey, int timeoutSeconds = 30)
    {
        http.BaseAddress ??= new Uri("https://api.anthropic.com/");
        http.Timeout = TimeSpan.FromSeconds(timeoutSeconds);
        http.DefaultRequestHeaders.Add("x-api-key", apiKey);
        http.DefaultRequestHeaders.Add("anthropic-version", "2023-06-01");
    }

    public static async Task<(string Payload, double Ms)> PostMessagesAsync(HttpClient http, string body, CancellationToken ct)
    {
        for (var attempt = 1; ; attempt++)
        {
            TimeSpan delay;
            var sw = Stopwatch.StartNew();
            try
            {
                using var req = new HttpRequestMessage(HttpMethod.Post, "v1/messages")
                {
                    Content = new StringContent(body, Encoding.UTF8, "application/json")
                };
                using var res = await http.SendAsync(req, ct);
                var payload = await res.Content.ReadAsStringAsync(ct);

                if (res.IsSuccessStatusCode) return (payload, sw.Elapsed.TotalMilliseconds);

                if (!IsTransient(res.StatusCode) || attempt >= MaxAttempts)
                    throw new LlmException($"Claude API error {(int)res.StatusCode}: {Trunc(payload, 300)}");

                delay = CapDelay(res.Headers.RetryAfter?.Delta) ?? Backoff(attempt);
            }
            catch (Exception ex) when (ex is HttpRequestException ||
                                       (ex is TaskCanceledException && !ct.IsCancellationRequested))
            {
                if (attempt >= MaxAttempts) throw new LlmException($"Network or timeout error: {ex.Message}");
                delay = Backoff(attempt);
            }
            await Task.Delay(delay, ct);
        }
    }

    private static bool IsTransient(HttpStatusCode code) =>
        (int)code is 408 or 429 or 500 or 502 or 503 or 504 or 529;

    private static TimeSpan Backoff(int attempt) =>
        TimeSpan.FromSeconds(Math.Pow(2, attempt - 1)) + TimeSpan.FromMilliseconds(Random.Shared.Next(0, 250));

    private static TimeSpan? CapDelay(TimeSpan? d) =>
        d is null ? null : TimeSpan.FromSeconds(Math.Min(d.Value.TotalSeconds, 20));

    private static string Trunc(string s, int max) => s.Length <= max ? s : s[..max] + "…";
}