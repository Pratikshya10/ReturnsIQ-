using ReturnsIQ.Analysis;
using ReturnsIQ.Security;

namespace ReturnsIQ.Agent;

public static class AgentAudit
{
    public static void Write(string runId, AgentToolEvent e) =>
        JsonlLog.Write("agent-tools.jsonl", new
        {
            ts = DateTime.UtcNow,
            runId,
            tool = e.Name,
            input = PiiRedactor.Redact(e.InputJson).Text,   // model-written arguments can echo customer text
            approved = e.Approved,
            isError = e.IsError,
            injectionSuspected = e.InjectionSuspected,
            redactions = e.Redactions,
            resultChars = e.ResultChars
        });
}