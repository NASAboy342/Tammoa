using System.Collections.Concurrent;
using Newtonsoft.Json.Linq;
using Tammoa.Enums;
using Tammoa.Models;
using Tammoa.Repositories;

namespace Tammoa.Services;

public class RunService : IRunService
{
    private readonly IFlowService _flows;
    private readonly ICardRegistry _cards;
    private readonly IFlowExecutor _executor;
    private readonly IRunRepository _runs;
    private readonly IRunEventBus _bus;
    private readonly TimeProvider _time;
    public const int MaxRunsPerFlow = 50; // older finished runs are dropped automatically so the log cannot grow without bound

    private readonly ConcurrentDictionary<string, CancellationTokenSource> _active = new();

    public RunService(IFlowService flows, ICardRegistry cards, IFlowExecutor executor, IRunRepository runs, IRunEventBus bus, TimeProvider time)
    {
        _flows = flows;
        _cards = cards;
        _executor = executor;
        _runs = runs;
        _bus = bus;
        _time = time;
    }

    public event Action<FlowRun>? Finished;

    public FlowRun Start(string flowId, JToken? input, string? triggerId = null)
    {
        var flow = _flows.Get(flowId);
        var nodes = (flow.Definition["nodes"] as JArray ?? new JArray()).Cast<JObject>().ToList();
        if (!nodes.Any(n => _cards.Find((string?)n["type"] ?? "")?.Info.IsTrigger == true))
            throw new ArgumentException("Add a trigger card to run this flow.");
        HashSet<string> starters;
        if (triggerId is not null)
        {
            var chosen = nodes.FirstOrDefault(n => (string?)n["id"] == triggerId);
            if (chosen is null || _cards.Find((string?)chosen["type"] ?? "")?.Info.IsTrigger != true) throw new ArgumentException($"'{triggerId}' is not a trigger card of this flow.");
            starters = [triggerId];
        }
        else
        {
            // a manual Run: the Manual triggers; a flow that has none (only a schedule or a chat) runs all its triggers so it can still be tested
            var triggers = nodes.Where(n => _cards.Find((string?)n["type"] ?? "")?.Info.IsTrigger == true).ToList();
            var manual = triggers.Where(n => (string?)n["type"] == Cards.ManualTriggerCard.TypeId).ToList();
            starters = (manual.Count > 0 ? manual : triggers).Select(n => (string)n["id"]!).ToHashSet();
        }

        var definition = (JObject)flow.Definition.DeepClone(); // the run uses the definition as it was when started
        var initial = new FlowRun(
            Guid.NewGuid().ToString("N"), flow.Id, flow.Name, RunStatus.Running, _time.GetUtcNow(), null,
            input?.DeepClone(), null,
            nodes.Select(n => new NodeRun((string)n["id"]!, NodeRunStatus.Pending)).ToList());

        Publish(initial);
        var cts = new CancellationTokenSource();
        _active[initial.Id] = cts;
        _ = Task.Run(() => RunAsync(initial, definition, input, starters, cts));
        return initial;
    }

    public FlowRun Get(string runId) => _runs.Get(runId) ?? throw new KeyNotFoundException($"Run '{runId}' was not found.");

    public IReadOnlyList<FlowRun> ListForFlow(string flowId) => _runs.ListForFlow(flowId);

    public void Delete(string runId)
    {
        var run = Get(runId);
        if (run.Status == RunStatus.Running) throw new InvalidOperationException("Cancel the run before deleting it.");
        if (_runs.Remove(runId)) _bus.PublishRemoved(run.FlowId, runId);
    }

    public IReadOnlyList<string> Clear(string flowId)
    {
        var removed = new List<string>();
        foreach (var run in _runs.ListForFlow(flowId).Where(r => r.Status != RunStatus.Running))
            if (_runs.Remove(run.Id)) { removed.Add(run.Id); _bus.PublishRemoved(flowId, run.Id); }
        return removed;
    }

    public FlowRun Cancel(string runId)
    {
        var run = Get(runId);
        if (_active.TryGetValue(runId, out var cts)) cts.Cancel();
        return run;
    }

    private async Task RunAsync(FlowRun initial, JObject definition, JToken? input, IReadOnlySet<string> starters, CancellationTokenSource cts)
    {
        try
        {
            await _executor.ExecuteAsync(initial, definition, input, Publish, cts.Token, starters);
        }
        catch (Exception ex) // the executor reports card failures itself; this is a safety net so a run never stays Running
        {
            Console.Error.WriteLine(ex);
            var last = _runs.Get(initial.Id) ?? initial;
            Publish(last with { Status = RunStatus.Failed, FinishedAt = _time.GetUtcNow(), Error = ex.Message, Revision = last.Revision + 1 });
        }
        finally
        {
            _active.TryRemove(initial.Id, out _);
            cts.Dispose();
            Retain(initial.FlowId);
            try { Finished?.Invoke(_runs.Get(initial.Id) ?? initial); }
            catch (Exception ex) { Console.Error.WriteLine(ex); } // a listener must never break the run
        }
    }

    private void Retain(string flowId)
    {
        foreach (var old in _runs.ListForFlow(flowId).Where(r => r.Status != RunStatus.Running).Skip(MaxRunsPerFlow))
            if (_runs.Remove(old.Id)) _bus.PublishRemoved(flowId, old.Id);
    }

    private void Publish(FlowRun run)
    {
        _runs.Save(run);
        _bus.Publish(run);
    }
}
