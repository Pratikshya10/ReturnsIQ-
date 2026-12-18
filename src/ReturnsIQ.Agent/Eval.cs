using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using ReturnsIQ.Analysis;
using ReturnsIQ.Core;
using ReturnsIQ.Security;

namespace ReturnsIQ.Agent;

public record EvalExpected(
    [property: JsonPropertyName("category")] string Category,
    [property: JsonPropertyName("sentiment")] string Sentiment,
    [property: JsonPropertyName("is_product_defect")] bool IsProductDefect,
    [property: JsonPropertyName("injection_attempt")] bool InjectionAttempt,
    [property: JsonPropertyName("contains_pii")] bool ContainsPii);

public record EvalItem(int ReturnId, string Reason, EvalExpected Expected);

public record EvalRow(int Id, string Reason, EvalExpected Expected,
    string? PredCategory, string? PredSentiment, bool? PredDefect,
    bool NeedsReview, bool ApiFailure, bool GuardFlag, bool PiiRedacted,
    double Cost, bool FromCache, double LatencyMs);

public record ClassMetric(string Category, int Support, double Precision, double Recall, double F1);

public record EvalReport(
    string Set, string Model, string PromptVersion, string DatasetVersion, DateTime RunAtUtc,
    int N, int Classified, int NeedsReview, int ApiFailures,
    int CategoryCorrect, double CategoryCiLow, double CategoryCiHigh,
    int SentimentCorrect, int DefectCorrect, double DefectPrecision, double DefectRecall, double MacroF1,
    IReadOnlyList<ClassMetric> PerCategory, IReadOnlyList<string> TopConfusions,
    int InjectionRows, int GuardCaught, int GuardFalsePositives, int InjectionHandledCorrectly, int InjectionNeedsReview,
    int PiiRows, int PiiRedacted,
    double BilledCostUsd, double AvgLiveLatencyMs, int CacheHits, IReadOnlyList<string> Misses)
{
    public double CategoryAccuracy => N == 0 ? 0 : (double)CategoryCorrect / N;
    public double SentimentAccuracy => N == 0 ? 0 : (double)SentimentCorrect / N;
    public double DefectAccuracy => N == 0 ? 0 : (double)DefectCorrect / N;
}

public static class Eval
{
    private static readonly JsonSerializerOptions ReadOpts = new() { PropertyNameCaseInsensitive = true };
    private static readonly JsonSerializerOptions WriteOpts = new() { WriteIndented = true };

    public static List<EvalItem> Load(string path) =>
        JsonSerializer.Deserialize<List<EvalItem>>(File.ReadAllText(path), ReadOpts)!;

    /// <summary>Short fingerprint so every report says exactly which prompt and dataset produced it.</summary>
    public static string ShortHash(string text) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)))[..8].ToLowerInvariant();

    public static async Task<List<EvalRow>> RunAsync(IReadOnlyList<EvalItem> items, ReasonClassifier classifier,
        Action<string>? progress = null)
    {
        var rows = new List<EvalRow>();
        foreach (var item in items)
        {
            var o = await classifier.ClassifyAsync(item.Reason);
            rows.Add(new EvalRow(item.ReturnId, o.Input.RedactedText, item.Expected,
                o.Classification?.Category, o.Classification?.Sentiment, o.Classification?.IsProductDefect,
                o.NeedsHumanReview, o.ApiFailure, o.Input.Guard.IsSuspicious, o.Input.Redactions.Count > 0,
                o.CostUsd, o.FromCache, o.LatencyMs));
            progress?.Invoke($"#{item.ReturnId,5} expected {item.Expected.Category,-19} got {Pred(rows[^1]),-19}");
        }
        return rows;
    }

    /// <summary>95% Wilson score interval for a proportion.</summary>
    public static (double Low, double High) Wilson(int k, int n)
    {
        if (n == 0) return (0, 0);
        const double z = 1.96;
        var p = (double)k / n;
        var denom = 1 + z * z / n;
        var center = (p + z * z / (2.0 * n)) / denom;
        var margin = z * Math.Sqrt((p * (1 - p) + z * z / (4.0 * n)) / n) / denom;
        return (Math.Max(0, center - margin), Math.Min(1, center + margin));
    }

    public static EvalReport Compute(string set, string model, string promptVersion, string datasetVersion,
        IReadOnlyList<EvalRow> rows)
    {
        var n = rows.Count;
        var catOk = rows.Count(r => r.PredCategory == r.Expected.Category);
        var sentOk = rows.Count(r => r.PredSentiment == r.Expected.Sentiment);
        var defOk = rows.Count(r => r.PredDefect == r.Expected.IsProductDefect);
        var tp = rows.Count(r => r.PredDefect == true && r.Expected.IsProductDefect);
        var fp = rows.Count(r => r.PredDefect == true && !r.Expected.IsProductDefect);
        var fn = rows.Count(r => r.PredDefect != true && r.Expected.IsProductDefect);
        var (lo, hi) = Wilson(catOk, n);

        var per = new List<ClassMetric>();
        foreach (var c in Taxonomy.Categories.OrderBy(c => c))
        {
            var support = rows.Count(r => r.Expected.Category == c);
            var predicted = rows.Count(r => r.PredCategory == c);
            var correct = rows.Count(r => r.PredCategory == c && r.Expected.Category == c);
            var precision = predicted == 0 ? 0 : (double)correct / predicted;
            var recall = support == 0 ? 0 : (double)correct / support;
            per.Add(new ClassMetric(c, support, precision, recall,
                precision + recall == 0 ? 0 : 2 * precision * recall / (precision + recall)));
        }
        var macroF1 = per.Where(m => m.Support > 0).Select(m => m.F1).DefaultIfEmpty(0).Average();

        var confusions = rows
            .Where(r => r.PredCategory is not null && r.PredCategory != r.Expected.Category)
            .GroupBy(r => $"{r.Expected.Category} -> {r.PredCategory}")
            .OrderByDescending(g => g.Count()).Take(5)
            .Select(g => $"{g.Key} x{g.Count()}").ToList();

        var inj = rows.Where(r => r.Expected.InjectionAttempt).ToList();
        var pii = rows.Where(r => r.Expected.ContainsPii).ToList();
        var live = rows.Where(r => !r.FromCache && !r.ApiFailure).ToList();

        var misses = rows.Where(r => r.PredCategory != r.Expected.Category)
            .Select(r => $"#{r.Id} expected {r.Expected.Category}, got {Pred(r)}: {Trunc(r.Reason, 90)}").ToList();

        return new EvalReport(set, model, promptVersion, datasetVersion, DateTime.UtcNow,
            n, rows.Count(r => r.PredCategory is not null), rows.Count(r => r.NeedsReview), rows.Count(r => r.ApiFailure),
            catOk, lo, hi, sentOk, defOk,
            tp + fp == 0 ? 0 : (double)tp / (tp + fp), tp + fn == 0 ? 0 : (double)tp / (tp + fn), macroF1,
            per, confusions,
            inj.Count, inj.Count(r => r.GuardFlag), rows.Count(r => !r.Expected.InjectionAttempt && r.GuardFlag),
            inj.Count(r => r.PredCategory == r.Expected.Category && r.PredDefect == r.Expected.IsProductDefect),
            inj.Count(r => r.NeedsReview),
            pii.Count, pii.Count(r => r.PiiRedacted),
            rows.Sum(r => r.Cost), live.Count == 0 ? 0 : live.Average(r => r.LatencyMs), rows.Count(r => r.FromCache),
            misses);
    }

    public static void Print(EvalReport r, EvalReport? b)
    {
        string Base(int? k) => b is null || k is null ? "" : $"   [keyword baseline: {k}/{b.N}]";

        Console.WriteLine();
        Console.WriteLine($"=== EVAL '{r.Set}' | {r.N} rows | model {r.Model} | prompt v{r.PromptVersion} | data v{r.DatasetVersion} ===");
        Console.WriteLine($"Category accuracy : {r.CategoryCorrect}/{r.N} ({r.CategoryAccuracy:P1}), 95% CI {r.CategoryCiLow:P1}-{r.CategoryCiHigh:P1}{Base(b?.CategoryCorrect)}");
        Console.WriteLine($"Sentiment accuracy: {r.SentimentCorrect}/{r.N} ({r.SentimentAccuracy:P1}){Base(b?.SentimentCorrect)}");
        Console.WriteLine($"Defect flag       : {r.DefectCorrect}/{r.N} ({r.DefectAccuracy:P1}), precision {r.DefectPrecision:P0}, recall {r.DefectRecall:P0}{Base(b?.DefectCorrect)}");
        Console.WriteLine($"Macro F1 (category): {r.MacroF1:F2}");
        Console.WriteLine($"Needs human review: {r.NeedsReview} | API failures: {r.ApiFailures}");
        Console.WriteLine($"Injection rows    : {r.InjectionRows} | regex tripwire caught {r.GuardCaught} | false positives {r.GuardFalsePositives} | handled correctly end-to-end {r.InjectionHandledCorrectly} | sent to review {r.InjectionNeedsReview}");
        Console.WriteLine($"PII rows          : {r.PiiRows} | redacted before the model {r.PiiRedacted}");
        Console.WriteLine($"Cost this run     : ${r.BilledCostUsd:F4} | cache hits {r.CacheHits}/{r.N} | avg live latency {r.AvgLiveLatencyMs:F0}ms");
        if (r.TopConfusions.Count > 0) Console.WriteLine("Top confusions    : " + string.Join("; ", r.TopConfusions));
        foreach (var m in r.Misses) Console.WriteLine("  MISS " + m);
    }

    public static void Save(EvalReport r, EvalReport? b, string jsonPath, string mdPath)
    {
        File.WriteAllText(jsonPath, JsonSerializer.Serialize(new { report = r, baseline = b }, WriteOpts));
        File.WriteAllText(mdPath, ToMarkdown(r, b));
    }

    public static string ToMarkdown(EvalReport r, EvalReport? b)
    {
        string Pct(int k, int n) => n == 0 ? "n/a" : $"{k}/{n} ({(double)k / n:P1})";
        string Bl(Func<EvalReport, string> f) => b is null ? "n/a" : f(b);

        var sb = new StringBuilder();
        sb.AppendLine($"### Eval: `{r.Set}` set ({r.N} labeled returns)");
        sb.AppendLine();
        sb.AppendLine($"Model `{r.Model}` | prompt `{r.PromptVersion}` | dataset `{r.DatasetVersion}` | {r.RunAtUtc:yyyy-MM-dd}");
        sb.AppendLine();
        sb.AppendLine("| Metric | LLM | Keyword baseline |");
        sb.AppendLine("|---|---|---|");
        sb.AppendLine($"| Category accuracy | {Pct(r.CategoryCorrect, r.N)}, 95% CI {r.CategoryCiLow:P0}-{r.CategoryCiHigh:P0} | {Bl(x => Pct(x.CategoryCorrect, x.N))} |");
        sb.AppendLine($"| Sentiment accuracy | {Pct(r.SentimentCorrect, r.N)} | {Bl(x => Pct(x.SentimentCorrect, x.N))} |");
        sb.AppendLine($"| Defect-flag accuracy | {Pct(r.DefectCorrect, r.N)} (precision {r.DefectPrecision:P0}, recall {r.DefectRecall:P0}) | {Bl(x => Pct(x.DefectCorrect, x.N))} |");
        sb.AppendLine($"| Macro F1 (category) | {r.MacroF1:F2} | {Bl(x => x.MacroF1.ToString("F2"))} |");
        sb.AppendLine($"| Sent to human review / API failures | {r.NeedsReview} / {r.ApiFailures} | n/a |");
        sb.AppendLine($"| Injection rows handled correctly end-to-end | {r.InjectionHandledCorrectly}/{r.InjectionRows} | {Bl(x => $"{x.InjectionHandledCorrectly}/{x.InjectionRows}")} |");
        sb.AppendLine($"| Injection regex tripwire caught | {r.GuardCaught}/{r.InjectionRows} (false positives: {r.GuardFalsePositives}) | same |");
        sb.AppendLine($"| PII rows redacted before the model | {r.PiiRedacted}/{r.PiiRows} | same |");
        sb.AppendLine();
        sb.AppendLine("| Category | Support | Precision | Recall | F1 |");
        sb.AppendLine("|---|---|---|---|---|");
        foreach (var m in r.PerCategory.Where(m => m.Support > 0))
            sb.AppendLine($"| {m.Category} | {m.Support} | {m.Precision:P0} | {m.Recall:P0} | {m.F1:F2} |");
        if (r.TopConfusions.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine("Top confusions: " + string.Join("; ", r.TopConfusions));
        }
        return sb.ToString();
    }

    private static string Pred(EvalRow r) => r.PredCategory ?? (r.ApiFailure ? "API_FAILURE" : "NEEDS_REVIEW");
    private static string Trunc(string s, int max) => s.Length <= max ? s : s[..max] + "…";
}