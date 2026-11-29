using Newtonsoft.Json.Linq;
using Tammoa.Enums;
using Tammoa.Helper;
using Tammoa.Models;
using Tammoa.Services.Cards;

namespace Tammoa.Services;

public class SchedulerService : ISchedulerService
{
    public static readonly TimeSpan TickEvery = TimeSpan.FromSeconds(5);

    private sealed class Entry
    {
        public string Signature = "";
        public string FlowId = "", FlowName = "", NodeId = "", NodeName = "";
        public ScheduleSpec? Spec;
        public string? Error;
        public DateTimeOffset? Next;
        public DateTimeOffset? Last;
        public string? LastRunId;
    }

    private readonly IFlowService _flows;
    private readonly IRunService _runs;
    private readonly TimeProvider _time;
    private readonly TimeZoneInfo _zone;
    private readonly object _gate = new();
    private readonly Dictionary<(string Flow, string Node), Entry> _entries = new();
    private CancellationTokenSource? _stop;

    public SchedulerService(IFlowService flows, IRunService runs, TimeProvider time, TimeZoneInfo? zone = null)
    {
        _flows = flows;
        _runs = runs;
        _time = time;
        _zone = zone ?? TimeZoneInfo.Local;
    }

    public void Start()
    {
        if (_stop is not null) return;
        var cts = _stop = new CancellationTokenSource();
        _ = Task.Run(async () =>
        {
            using var timer = new PeriodicTimer(TickEvery);
            try
            {
                while (await timer.WaitForNextTickAsync(cts.Token))
                {
                    try { Tick(); }
                    catch (Exception ex) { Console.Error.WriteLine(ex); } // one bad tick must not stop the schedule
                }
            }
            catch (OperationCanceledException) { /* stopped */ }
        });
    }

    public void Stop()
    {
        _stop?.Cancel();
        _stop = null;
    }

    public void Tick()
    {
        lock (_gate)
        {
            var now = _time.GetUtcNow();
            Refresh(now);
            foreach (var entry in _entries.Values.Where(e => e.Spec is not null && e.Next is { } n && n <= now).ToList())
            {
                var spec = entry.Spec!;
                entry.Next = spec.NextAfter(now, _zone); // from now: a time missed while the computer slept fires once, not many times
                if (spec.SkipIfRunning && entry.LastRunId is { } last && StillRunning(last)) continue;
                try
                {
                    var run = _runs.Start(entry.FlowId, spec.RunInput, entry.NodeId);
                    entry.Last = now;
                    entry.LastRunId = run.Id;
                    entry.Error = null;
                }
                catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or KeyNotFoundException)
                {
                    entry.Error = ex.Message;
                }
            }
        }
    }

    public IReadOnlyList<ScheduleInfo> List()
    {
        lock (_gate)
        {
            var flows = Refresh(_time.GetUtcNow());
            var list = new List<ScheduleInfo>();
            foreach (var (flow, nodes) in flows)
                foreach (var n in nodes)
                {
                    _entries.TryGetValue((flow.Id, (string)n["id"]!), out var e);
                    var summary = e?.Spec?.Describe();
                    var error = e?.Error;
                    if (e is null) // a disabled flow has no entry: still say what its schedule is
                        try { summary = ScheduleSpec.Parse(n["params"] as JObject ?? new JObject()).Describe(); }
                        catch (ArgumentException ex) { error = ex.Message; }
                    list.Add(new ScheduleInfo(flow.Id, flow.Name, (string)n["id"]!, (string?)n["name"] ?? "Schedule trigger", flow.Enabled,
                        summary ?? "Invalid schedule", flow.Enabled ? e?.Next : null, e?.Last, e?.LastRunId, error));
                }
            return list;
        }
    }

    private bool StillRunning(string runId)
    {
        try { return _runs.Get(runId).Status == RunStatus.Running; }
        catch (KeyNotFoundException) { return false; }
    }

    /// <summary>Brings the entries in line with the saved flows: new or changed schedules get their next time computed from now; schedules of disabled or deleted flows are forgotten (enabling starts fresh).</summary>
    private List<(Flow Flow, List<JObject> Nodes)> Refresh(DateTimeOffset now)
    {
        var result = new List<(Flow, List<JObject>)>();
        var seen = new HashSet<(string, string)>();
        foreach (var summary in _flows.List().Where(f => f.Triggers.Contains(ScheduleTriggerCard.TypeId)))
        {
            Flow flow;
            try { flow = _flows.Get(summary.Id); }
            catch (KeyNotFoundException) { continue; }
            var nodes = (flow.Definition["nodes"] as JArray ?? new JArray()).OfType<JObject>().Where(n => (string?)n["type"] == ScheduleTriggerCard.TypeId).ToList();
            result.Add((flow, nodes));
            if (!flow.Enabled) continue;
            foreach (var n in nodes)
            {
                var key = (flow.Id, (string)n["id"]!);
                seen.Add(key);
                var p = n["params"] as JObject ?? new JObject();
                var signature = p.ToString(Newtonsoft.Json.Formatting.None);
                if (_entries.TryGetValue(key, out var existing) && existing.Signature == signature) { existing.FlowName = flow.Name; continue; }
                var entry = new Entry { Signature = signature, FlowId = flow.Id, FlowName = flow.Name, NodeId = key.Item2, NodeName = (string?)n["name"] ?? "", Last = existing?.Last, LastRunId = existing?.LastRunId };
                try
                {
                    entry.Spec = ScheduleSpec.Parse(p);
                    entry.Next = entry.Spec.NextAfter(now, _zone);
                }
                catch (ArgumentException ex) { entry.Error = ex.Message; }
                _entries[key] = entry;
            }
        }
        foreach (var gone in _entries.Keys.Where(k => !seen.Contains(k)).ToList()) _entries.Remove(gone);
        return result;
    }
}
