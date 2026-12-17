using System.Text.Json;
using System.Text.Json.Nodes;
using ReturnsIQ.Analysis;

namespace ReturnsIQ.Agent;

public record AgentOptions(int MaxIterations = 6, int MaxToolCalls = 12, double MaxCostUsd = 0.10, int MaxTokens = 1024);

public record AgentToolEvent(string Name, string InputJson, bool Approved, bool IsError,
    bool InjectionSuspected, int Redactions, int ResultChars);

public record AgentResult(string Answer, IReadOnlyList<AgentToolEvent> ToolEvents, int Iterations,
    int InputTokens, int OutputTokens, double CostUsd, string StopReason);

public sealed class AgentLoop
{
    private readonly IToolChatClient _model;
    private readonly IToolHost _host;
    private readonly ISet<string> _allowed;
    private readonly ISet<string> _needsApproval;
    private readonly Func<string, string, Task<bool>> _approve;
    private readonly string _system;
    private readonly AgentOptions _opts;
    private readonly Action<AgentToolEvent>? _onEvent;
    private readonly JsonArray _toolDefs = new();
    private readonly JsonArray _messages = new();

    public AgentLoop(IToolChatClient model, IToolHost host, ISet<string> allowedTools,
        ISet<string> approvalRequired, Func<string, string, Task<bool>> approve, string system,
        AgentOptions? options = null, Action<AgentToolEvent>? onEvent = null)
    {
        _model = model; _host = host; _allowed = allowedTools; _needsApproval = approvalRequired;
        _approve = approve; _system = system; _opts = options ?? new AgentOptions(); _onEvent = onEvent;

        // Least privilege: Claude is only ever shown the allowed tools.
        // MCP's inputSchema and Claude's input_schema are the same JSON Schema.
        foreach (var t in host.Tools.Where(t => allowedTools.Contains(t.Name)))
            _toolDefs.Add(new JsonObject
            {
                ["name"] = t.Name,
                ["description"] = t.Description,
                ["input_schema"] = JsonNode.Parse(t.InputSchema.GetRawText())
            });
    }

    public void Reset() => _messages.Clear();

    public async Task<AgentResult> AskAsync(string question, CancellationToken ct = default)
    {
        _messages.Add(new JsonObject { ["role"] = "user", ["content"] = question });
        var run = new RunState();

        for (var iteration = 1; iteration <= _opts.MaxIterations; iteration++)
        {
            var resp = await _model.SendAsync(_system, _messages, _toolDefs, _opts.MaxTokens, ct);
            run.Iterations = iteration;
            run.InTok += resp.Usage.InputTokens;
            run.OutTok += resp.Usage.OutputTokens;
            run.Cost += CostCalculator.Estimate(resp.Usage.InputTokens, resp.Usage.OutputTokens);

            var toolBlocks = resp.Content.OfType<JsonObject>()
                .Where(b => (string?)b["type"] == "tool_use").ToList();

            // Only a real "tool_use" stop means the tool calls are complete. A truncated reply
            // (max_tokens) can contain half-formed tool_use blocks, which must never be stored or run.
            if (resp.StopReason != "tool_use" || toolBlocks.Count == 0)
            {
                var text = TextOf(resp.Content);
                _messages.Add(new JsonObject
                {
                    ["role"] = "assistant",
                    ["content"] = string.IsNullOrWhiteSpace(text) ? "(no answer)" : text
                });
                return Finish(text, run, resp.StopReason);
            }

            // Keep the assistant turn verbatim, then answer EVERY tool_use block with a tool_result,
            // all in one user message. The API rejects the next call otherwise.
            _messages.Add(new JsonObject { ["role"] = "assistant", ["content"] = resp.Content.DeepClone() });
            var results = new JsonArray();
            foreach (var block in toolBlocks)
                results.Add(await RunToolAsync(block, run, ct));
            _messages.Add(new JsonObject { ["role"] = "user", ["content"] = results });

            if (run.Cost >= _opts.MaxCostUsd)
                return Stop($"Stopped: the cost limit of ${_opts.MaxCostUsd:F2} for one question was reached.", run, "cost_limit");
        }

        return Stop("Stopped: the maximum number of model calls for one question was reached.", run, "iteration_limit");
    }

    private async Task<JsonObject> RunToolAsync(JsonObject block, RunState run, CancellationToken ct)
    {
        var id = (string)block["id"]!;
        var name = (string)block["name"]!;
        var input = block["input"] ?? new JsonObject();
        var inputJson = input.ToJsonString();

        string text;
        bool isError = false, approved = true, injection = false;
        int redactions = 0;

        if (run.ToolCalls >= _opts.MaxToolCalls)
        {
            text = "Tool call budget for this question is exhausted. Answer with the data you already have.";
            isError = true;
        }
        else if (!_allowed.Contains(name))
        {
            text = $"Tool '{name}' is not available.";
            isError = true;
        }
        else
        {
            run.ToolCalls++;
            if (_needsApproval.Contains(name) && !await _approve(name, inputJson))
            {
                approved = false;
                text = "The human operator declined this action. Do not retry it.";
                isError = true;
            }
            else
            {
                try
                {
                    var r = await _host.CallAsync(name, JsonSerializer.Deserialize<JsonElement>(inputJson), ct);
                    isError = r.IsError;
                    var clean = ToolResultSanitizer.Sanitize(r.Text);
                    text = clean.Text; injection = clean.InjectionSuspected; redactions = clean.Redactions;
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    text = "Tool failed: " + (ex.Message.Length > 200 ? ex.Message[..200] : ex.Message);
                    isError = true;
                }
            }
        }

        var evt = new AgentToolEvent(name, inputJson, approved, isError, injection, redactions, text.Length);
        run.Events.Add(evt);
        _onEvent?.Invoke(evt);

        // Errors go back to the model as data so it can adapt, instead of crashing the loop.
        return new JsonObject
        {
            ["type"] = "tool_result",
            ["tool_use_id"] = id,
            ["content"] = text,
            ["is_error"] = isError
        };
    }

    private AgentResult Stop(string message, RunState run, string reason)
    {
        _messages.Add(new JsonObject { ["role"] = "assistant", ["content"] = message });  // keep roles alternating
        return Finish(message, run, reason);
    }

    private static AgentResult Finish(string answer, RunState run, string stop) =>
        new(answer, run.Events, run.Iterations, run.InTok, run.OutTok, run.Cost, stop);

    private static string TextOf(JsonArray content) =>
        string.Join("\n", content.OfType<JsonObject>()
            .Where(b => (string?)b["type"] == "text")
            .Select(b => (string?)b["text"] ?? ""));

    private sealed class RunState
    {
        public int Iterations, InTok, OutTok, ToolCalls;
        public double Cost;
        public List<AgentToolEvent> Events { get; } = new();
    }
}