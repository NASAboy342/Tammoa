namespace Tammoa.Models;

/// <summary>What the event stream carries: a run snapshot ("run"), the news that a run was deleted ("run-removed"), that the stored text of a Data card changed ("data-changed"), or that a flow's chat changed ("chat-changed").</summary>
public record RunEvent(string Kind, FlowRun? Run, string? RunId, string? FlowId, string? CardId = null)
{
    public static RunEvent Changed(FlowRun run) => new("run", run, run.Id, run.FlowId);
    public static RunEvent Removed(string flowId, string runId) => new("run-removed", null, runId, flowId);
    public static RunEvent ChatChanged(string flowId) => new("chat-changed", null, null, flowId);
    public static RunEvent DataChanged(string flowId, string cardId) => new("data-changed", null, null, flowId, cardId);
}
