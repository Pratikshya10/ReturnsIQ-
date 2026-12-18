using System.Text.Json;
using ReturnsIQ.Analysis;

namespace ReturnsIQ.Agent;

public static class UsageReport
{
    private record Entry(string Component, string Model, string Status, bool FromCache, int In, int Out,
        double Cost, double LatencyMs, string RunId);

    public static void Print(string path)
    {
        if (!File.Exists(path))
        {
            Console.WriteLine("No log file yet. Run classify, eval or ask with a live model first.");
            return;
        }

        var entries = File.ReadLines(path).Select(Parse).Where(e => e is not null).Select(e => e!)
            .Where(e => e.Model != "mock").ToList();
        if (entries.Count == 0) { Console.WriteLine("No real-model calls logged yet."); return; }

        Console.WriteLine("=== Usage report (real model calls only; mock excluded) ===");
        Console.WriteLine($"{"component",-11} {"calls",6} {"billed",6} {"cached",6} {"errors",6} {"tokens in/out",18} {"billed $",9} {"avg ms",7} {"p95 ms",7}");

        foreach (var g in entries.GroupBy(e => e.Component).OrderBy(g => g.Key))
        {
            var ok = g.Where(e => e.Status == "ok").ToList();
            var billed = ok.Where(e => !e.FromCache).ToList();
            var lat = billed.Select(e => e.LatencyMs).OrderBy(x => x).ToList();
            var p95 = lat.Count == 0 ? 0 : lat[Math.Max(0, (int)Math.Ceiling(0.95 * lat.Count) - 1)];
            var avg = billed.Count == 0 ? 0 : billed.Average(e => e.LatencyMs);
            Console.WriteLine(
                $"{g.Key,-11} {g.Count(),6} {billed.Count,6} {ok.Count - billed.Count,6} {g.Count(e => e.Status != "ok"),6} " +
                $"{billed.Sum(e => (long)e.In),9:N0}/{billed.Sum(e => (long)e.Out),-8:N0} ${billed.Sum(e => e.Cost),8:F4} {avg,7:F0} {p95,7:F0}");
        }

        // List-price cost per call uses token counts from ALL successful calls, so cached runs still count.
        var cls = entries.Where(e => e.Component == "classifier" && e.Status == "ok").ToList();
        if (cls.Count > 0)
        {
            var total = cls.Sum(e => CostCalculator.Estimate(e.In, e.Out));
            Console.WriteLine();
            Console.WriteLine($"Classifier list-price cost per 1,000 returns: ${total / cls.Count * 1000:F2} " +
                              $"(from {cls.Count} logged calls, includes retries)");
        }
        var ag = entries.Where(e => e.Component == "agent" && e.Status == "ok").ToList();
        if (ag.Count > 0)
            Console.WriteLine($"Agent: {ag.Count} model calls, average ${ag.Average(e => e.Cost):F4} per call");
    }

    private static Entry? Parse(string line)
    {
        try
        {
            using var d = JsonDocument.Parse(line);
            var r = d.RootElement;
            string S(string n) => r.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
            double N(string n) => r.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : 0;
            bool B(string n) => r.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.True;
            return new Entry(S("component"), S("model"), S("status"), B("fromCache"),
                (int)N("inputTokens"), (int)N("outputTokens"), N("costUsd"), N("latencyMs"), S("runId"));
        }
        catch (JsonException) { return null; }
    }
}