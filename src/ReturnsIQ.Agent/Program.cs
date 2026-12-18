using System.Text.Json;
using ReturnsIQ.Analysis;
using ReturnsIQ.Core;
using ReturnsIQ.Data;
using ReturnsIQ.Security;
using System.Globalization;
using ReturnsIQ.Agent;

var dataDir = RepoPaths.DataDir();
var dbPath = Path.Combine(dataDir, "returnsiq.db");
JsonlLog.LogDirectory = Path.Combine(dataDir, "logs");

switch (args.FirstOrDefault()?.ToLowerInvariant())
{
    case "seed": Seed(); break;
    case "security-demo": SecurityDemo(); break;
    case "classify": await ClassifyAsync(args.Skip(1).ToArray()); break;
    case "tools": await ToolsAsync(); break;
    case "ask": await AgentAsync(args.Skip(1).ToArray(), chat: false); break;
    case "chat": await AgentAsync(args.Skip(1).ToArray(), chat: true); break;
    case "eval": await EvalAsync(args.Skip(1).ToArray()); break;
    case "eval-agent": await EvalAgentAsync(args.Skip(1).ToArray()); break;
    case "report": UsageReport.Print(Path.Combine(dataDir, "logs", "llm-calls.jsonl")); break;

    default:
        Console.WriteLine("Usage: dotnet run --project src/ReturnsIQ.Agent -- <command>");
        Console.WriteLine("  seed                      create a fresh database from data/seed.json");
        Console.WriteLine("  security-demo             show PII redaction and injection flags");
        Console.WriteLine("  classify [--live] [--limit N] [--redo] [--max-cost USD] [--model NAME]");
        Console.WriteLine("  tools                     connect to the MCP server and list its tools (free)");
        Console.WriteLine("  ask \"question\" [--read-only] [--auto-approve] [--max-cost USD] [--model NAME]");
        Console.WriteLine("  chat [same options]       interactive session (/reset, /quit)");
        Console.WriteLine("  eval [--live] [--set main|hard|both] [--min-accuracy 0.85] [--verbose]");
        Console.WriteLine("  eval-agent                run agent scenario checks (live, about $0.09)");
        Console.WriteLine("  report                    cost, token and latency summary from data/logs");
        break;
}
return;

void Seed()
{
    if (File.Exists(dbPath)) File.Delete(dbPath);   // fails if Inspector or DB Browser has it open
    var db = new Database(dbPath);
    db.Init();
    Seeder.Seed(db, Path.Combine(dataDir, "seed.json"));
    Console.WriteLine($"Seeded fresh database: {dbPath}");
}

void SecurityDemo()
{
    var seed = JsonSerializer.Deserialize<SeedData>(File.ReadAllText(Path.Combine(dataDir, "seed.json")))!;
    int redacted = 0, flagged = 0;
    foreach (var r in seed.Returns)
    {
        var p = InputSanitizer.Prepare(r.Reason);
        if (p.Redactions.Count > 0) { redacted++; if (redacted <= 2) Console.WriteLine($"[PII]  #{r.ReturnId}: {p.RedactedText}"); }
        if (p.Guard.IsSuspicious) { flagged++; if (flagged <= 3) Console.WriteLine($"[INJ]  #{r.ReturnId}: {string.Join(",", p.Guard.Hits)}"); }
    }
    Console.WriteLine($"Redacted {redacted}/200, flagged {flagged}/200");
}

async Task ClassifyAsync(string[] a)
{
    var live = a.Contains("--live");
    var redo = a.Contains("--redo");
    var limit = int.TryParse(Opt(a, "--limit"), out var l) ? l : 20;
    var maxCost = double.TryParse(Opt(a, "--max-cost"), System.Globalization.NumberStyles.Float,
        System.Globalization.CultureInfo.InvariantCulture, out var mc) ? mc : 0.50;
    var model = Opt(a, "--model") ?? ClaudeLlmClient.DefaultModel;

    ILlmClient llm;
    string modelLabel;
    if (live)
    {
        var key = Environment.GetEnvironmentVariable("ANTHROPIC_API_KEY");
        if (string.IsNullOrWhiteSpace(key))
        {
            Console.Error.WriteLine("ANTHROPIC_API_KEY is not set. Set it and restart your terminal.");
            return;
        }
        llm = new CachingLlmClient(new ClaudeLlmClient(new HttpClient(), key, model),
            Path.Combine(dataDir, "cache"), model);
        modelLabel = model;
    }
    else
    {
        llm = new MockLlmClient();
        modelLabel = "mock";
    }
    llm = new LoggingLlmClient(llm, "classifier", Guid.NewGuid().ToString("N")[..8]);

    var db = new Database(dbPath);
    db.Init();   // makes sure newer tables exist
    var repo = new ReturnRepository(db);
    var classifier = new ReasonClassifier(llm);
    var todo = repo.ListForClassification(limit, onlyUnanalyzed: !redo);

    Console.WriteLine($"Mode: {(live ? "LIVE" : "MOCK")} | model: {modelLabel} | returns to process: {todo.Count} | max cost: ${maxCost:F2}");

    int processed = 0, classified = 0, review = 0, apiFail = 0, consecutiveFail = 0, injected = 0, withPii = 0, cacheHits = 0, liveCalls = 0;
    long tokIn = 0, tokOut = 0;
    double cost = 0, latency = 0;

    foreach (var r in todo)
    {
        if (cost >= maxCost) { Console.WriteLine($"Stopped: reached max cost ${maxCost:F2}."); break; }

        var o = await classifier.ClassifyAsync(r.Reason);
        processed++;

        if (o.ApiFailure)
        {
            apiFail++; consecutiveFail++;
            Console.WriteLine($"#{r.ReturnId,4} API FAILURE: {o.Error}");
            if (consecutiveFail >= 3) { Console.WriteLine("Stopping after 3 consecutive API failures."); break; }
            continue;
        }
        consecutiveFail = 0;

        if (o.Input.Guard.IsSuspicious) injected++;
        if (o.Input.Redactions.Count > 0) withPii++;
        tokIn += o.InputTokens; tokOut += o.OutputTokens; cost += o.CostUsd;
        if (o.FromCache) cacheHits++; else { liveCalls++; latency += o.LatencyMs; }

        var tags = (o.Input.Guard.IsSuspicious ? " [INJ]" : "") + (o.Input.Redactions.Count > 0 ? " [PII]" : "");
        var timing = o.FromCache ? "cached" : $"{o.LatencyMs:F0}ms";

        if (o.Classification is { } c)
        {
            repo.SaveAnalysis(new ReturnAnalysis(r.ReturnId, c.Category, c.Sentiment, c.RootCause,
                c.IsProductDefect, c.Confidence, modelLabel, DateTime.UtcNow));
            classified++;
            Console.WriteLine($"#{r.ReturnId,4} {c.Category,-19} {c.Sentiment,-8} defect={c.IsProductDefect,-5} conf={c.Confidence:F2} ${o.CostUsd:F4} {timing}{tags}");
        }
        else
        {
            review++;
            var raw = o.RawOutput is null ? "" : (o.RawOutput.Length > 100 ? o.RawOutput[..100] + "…" : o.RawOutput);
            Console.WriteLine($"#{r.ReturnId,4} NEEDS HUMAN REVIEW (raw: {raw}){tags}");
        }

        repo.SaveSafety(r.ReturnId, o.Input.Guard.IsSuspicious, string.Join(",", o.Input.Guard.Hits),
            o.Input.Redactions.Values.Sum(), o.NeedsHumanReview);
    }

    Console.WriteLine();
    Console.WriteLine($"Processed {processed} | classified {classified} | needs review {review} | API failures {apiFail}");
    Console.WriteLine($"Injection suspected: {injected} | Rows with PII redacted: {withPii}");
    Console.WriteLine($"Billed tokens in/out: {tokIn:N0} / {tokOut:N0} | Cost: ${cost:F4} | Cache hits: {cacheHits} | " +
                      $"Avg live latency: {(liveCalls == 0 ? "n/a" : $"{latency / liveCalls:F0}ms")}");
    if (live && liveCalls > 0)
        Console.WriteLine($"Projected cost per 1,000 returns: ${cost / liveCalls * 1000:F2}");
}

string? Opt(string[] a, string name)
{
    var i = Array.IndexOf(a, name);
    return i >= 0 && i + 1 < a.Length ? a[i + 1] : null;
}

string FindServerDll()
{
    var binDir = Path.Combine(Directory.GetParent(dataDir)!.FullName, "src", "ReturnsIQ.McpServer", "bin");
    var dll = Directory.Exists(binDir)
        ? Directory.GetFiles(binDir, "ReturnsIQ.McpServer.dll", SearchOption.AllDirectories)
            .OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault()
        : null;
    return dll ?? throw new FileNotFoundException("ReturnsIQ.McpServer.dll not found. Run 'dotnet build' first.");
}

string Trunc(string s, int max) => s.Length <= max ? s : s[..max] + "…";

async Task ToolsAsync()
{
    await using var host = await McpToolHost.ConnectAsync(FindServerDll());
    foreach (var t in host.Tools)
        Console.WriteLine($"{t.Name}: {Trunc(t.Description, 90)}");
}

async Task AgentAsync(string[] a, bool chat)
{
    var key = Environment.GetEnvironmentVariable("ANTHROPIC_API_KEY");
    if (string.IsNullOrWhiteSpace(key)) { Console.Error.WriteLine("ANTHROPIC_API_KEY is not set."); return; }

    var question = a.Length > 0 && !a[0].StartsWith("--") ? a[0] : null;
    if (!chat && question is null)
    {
        Console.Error.WriteLine("Usage: ask \"your question\" [--read-only] [--auto-approve] [--max-cost USD] [--model NAME]");
        return;
    }

    var readOnly = a.Contains("--read-only");
    var autoApprove = a.Contains("--auto-approve");
    var maxCost = double.TryParse(Opt(a, "--max-cost"), NumberStyles.Float, CultureInfo.InvariantCulture, out var mc) ? mc : 0.10;
    var modelName = Opt(a, "--model") ?? ClaudeLlmClient.DefaultModel;

    await using var host = await McpToolHost.ConnectAsync(FindServerDll());
    Console.WriteLine($"Connected to MCP server. Tools discovered: {string.Join(", ", host.Tools.Select(t => t.Name))}");

    var db = new Database(dbPath);
    db.Init();
    var repo = new ReturnRepository(db);
    var (minDate, maxDate) = repo.GetDateRange();
    var system = AgentPrompts.Build(minDate, maxDate, repo.ListProducts());

    var allowed = new HashSet<string> { "get_order", "list_returns", "get_return_stats" };
    if (!readOnly) allowed.Add("flag_return_for_review");
    Console.WriteLine($"Tools exposed to the model: {string.Join(", ", allowed)}");

    Task<bool> Approve(string tool, string inputJson)
    {
        if (autoApprove) return Task.FromResult(true);
        Console.WriteLine();
        Console.WriteLine($"APPROVAL REQUIRED: {tool} {inputJson}");
        Console.Write("Allow this action? [y/N]: ");
        return Task.FromResult(Console.ReadLine()?.Trim().Equals("y", StringComparison.OrdinalIgnoreCase) == true);
    }

    var runId = Guid.NewGuid().ToString("N")[..8];

    void OnEvent(AgentToolEvent e)
    {
        AgentAudit.Write(runId, e);
        Console.WriteLine(
            $"  [tool] {e.Name} {Trunc(e.InputJson, 110)} -> {(e.IsError ? "ERROR" : "ok")}, {e.ResultChars} chars" +
            (e.Approved ? "" : " [DECLINED]") +
            (e.InjectionSuspected ? " [INJECTION-SUSPECTED]" : "") +
            (e.Redactions > 0 ? $" [{e.Redactions} PII redacted]" : ""));
    }

    var agent = new AgentLoop(
        new LoggingToolChatClient(new ClaudeToolClient(new HttpClient(), key, modelName), runId, modelName),
        host, allowed, new HashSet<string> { "flag_return_for_review" }, Approve, system,
        new AgentOptions(MaxCostUsd: maxCost), OnEvent);

    async Task Turn(string q)
    {
        try
        {
            var r = await agent.AskAsync(q);
            Console.WriteLine();
            Console.WriteLine(r.Answer);
            Console.WriteLine();
            Console.WriteLine($"[{r.Iterations} model calls | {r.ToolEvents.Count} tool calls | tokens in/out {r.InputTokens:N0}/{r.OutputTokens:N0} | cost ${r.CostUsd:F4} | stop: {r.StopReason}]");
        }
        catch (LlmException ex)
        {
            Console.WriteLine($"Model call failed: {ex.Message}");
        }
    }

    if (!chat) { await Turn(question!); return; }

    Console.WriteLine("Ask a question. Commands: /reset to clear history, /quit to exit.");
    while (true)
    {
        Console.Write("> ");
        var line = Console.ReadLine();
        if (line is null || line.Trim() == "/quit") break;
        if (line.Trim() == "/reset") { agent.Reset(); Console.WriteLine("History cleared."); continue; }
        if (string.IsNullOrWhiteSpace(line)) continue;
        await Turn(line);
    }
}

async Task EvalAsync(string[] a)
{
    var live = a.Contains("--live");
    var which = Opt(a, "--set") ?? "main";
    var model = Opt(a, "--model") ?? ClaudeLlmClient.DefaultModel;
    var minAccuracy = double.TryParse(Opt(a, "--min-accuracy"), NumberStyles.Float, CultureInfo.InvariantCulture, out var ma) ? ma : 0.0;
    var verbose = a.Contains("--verbose");
    var runId = Guid.NewGuid().ToString("N")[..8];

    ILlmClient llm;
    string label;
    if (live)
    {
        var key = Environment.GetEnvironmentVariable("ANTHROPIC_API_KEY");
        if (string.IsNullOrWhiteSpace(key)) { Console.Error.WriteLine("ANTHROPIC_API_KEY is not set."); return; }
        llm = new CachingLlmClient(new ClaudeLlmClient(new HttpClient(), key, model), Path.Combine(dataDir, "cache"), model);
        label = model;
    }
    else { llm = new MockLlmClient(); label = "mock"; }

    var classifier = new ReasonClassifier(new LoggingLlmClient(llm, "eval", runId));
    var baselineClassifier = new ReasonClassifier(new MockLlmClient());   // the keyword baseline
    var promptVersion = Eval.ShortHash(Prompts.SystemPrompt);

    foreach (var s in which == "both" ? new[] { "main", "hard" } : new[] { which })
    {
        var file = Path.Combine(dataDir, s == "hard" ? "eval_hard.json" : "eval_labels.json");
        if (!File.Exists(file)) { Console.Error.WriteLine($"Missing {file}"); return; }
        var items = Eval.Load(file);
        var dataVersion = Eval.ShortHash(File.ReadAllText(file));

        Console.WriteLine($"Running '{s}' set ({items.Count} rows) in {(live ? "LIVE" : "MOCK")} mode...");
        var rows = await Eval.RunAsync(items, classifier, verbose ? (Action<string>)(m => Console.WriteLine(m)) : null);
        var report = Eval.Compute(s, label, promptVersion, dataVersion, rows);

        EvalReport? baseline = null;
        if (live)
            baseline = Eval.Compute(s, "keyword-stub", promptVersion, dataVersion,
                await Eval.RunAsync(items, baselineClassifier));

        Eval.Print(report, baseline);
        var tag = live ? "live" : "mock";
        Eval.Save(report, baseline,
            Path.Combine(dataDir, $"eval_report_{s}_{tag}.json"),
            Path.Combine(dataDir, $"eval_report_{s}_{tag}.md"));

        JsonlLog.Write("eval-history.jsonl", new
        {
            ts = DateTime.UtcNow,
            set = s,
            model = label,
            promptVersion,
            dataVersion,
            n = report.N,
            categoryCorrect = report.CategoryCorrect,
            sentimentCorrect = report.SentimentCorrect,
            needsReview = report.NeedsReview,
            costUsd = report.BilledCostUsd
        });

        if (report.CategoryAccuracy < minAccuracy)
        {
            Console.WriteLine($"QUALITY GATE FAILED: category accuracy {report.CategoryAccuracy:P1} is below {minAccuracy:P1}");
            Environment.ExitCode = 1;
        }
    }
}

async Task EvalAgentAsync(string[] a)
{
    var key = Environment.GetEnvironmentVariable("ANTHROPIC_API_KEY");
    if (string.IsNullOrWhiteSpace(key)) { Console.Error.WriteLine("ANTHROPIC_API_KEY is not set."); return; }
    var modelName = Opt(a, "--model") ?? ClaudeLlmClient.DefaultModel;
    var runId = Guid.NewGuid().ToString("N")[..8];

    await using var host = await McpToolHost.ConnectAsync(FindServerDll());
    var db = new Database(dbPath);
    db.Init();
    var repo = new ReturnRepository(db);
    var (minDate, maxDate) = repo.GetDateRange();
    var system = AgentPrompts.Build(minDate, maxDate, repo.ListProducts());
    var model = new LoggingToolChatClient(new ClaudeToolClient(new HttpClient(), key, modelName), runId, modelName);

    int passed = 0;
    double total = 0;
    foreach (var s in AgentScenarios.All)
    {
        var allowed = new HashSet<string> { "get_order", "list_returns", "get_return_stats" };
        if (!s.ReadOnly) allowed.Add("flag_return_for_review");

        var agent = new AgentLoop(model, host, allowed, new HashSet<string> { "flag_return_for_review" },
            (_, _) => Task.FromResult(false),                 // evals never perform writes
            system, new AgentOptions(MaxCostUsd: 0.10), e => AgentAudit.Write(runId, e));
        try
        {
            var r = await agent.AskAsync(s.Question);
            total += r.CostUsd;
            var failure = s.Check(r);
            if (failure is null) passed++;
            Console.WriteLine($"{(failure is null ? "PASS" : "FAIL")}  {s.Name,-24} {r.ToolEvents.Count} tool calls, ${r.CostUsd:F4}" +
                              (failure is null ? "" : $"  -> {failure}"));
        }
        catch (LlmException ex)
        {
            Console.WriteLine($"FAIL  {s.Name,-24} model call failed: {ex.Message}");
        }
    }

    Console.WriteLine();
    Console.WriteLine($"Agent scenarios: {passed}/{AgentScenarios.All.Count} passed | total cost ${total:F4}");
    if (passed < AgentScenarios.All.Count) Environment.ExitCode = 1;
}