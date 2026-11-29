using Newtonsoft.Json.Linq;
using Tammoa.Enums;
using Tammoa.Helper;
using Tammoa.Models;
using Tammoa.Repositories;
using Tammoa.Services.Cards;

namespace Tammoa.Services;

public class ChatService : IChatService
{
    public const int MaxMessageLength = 20_000;
    public const int MaxStoredMessages = 1000;

    private readonly IFlowService _flows;
    private readonly IRunService _runs;
    private readonly IChatRepository _repo;
    private readonly IRunEventBus _bus;
    private readonly TimeProvider _time;
    private readonly object _gate = new();
    private readonly Dictionary<string, string> _pending = new();             // flowId -> the run that is answering
    private readonly Dictionary<string, HashSet<string>> _replyCards = new(); // flowId -> its Chat reply cards when that run started

    public ChatService(IFlowService flows, IRunService runs, IChatRepository repo, IRunEventBus bus, TimeProvider time)
    {
        _flows = flows;
        _runs = runs;
        _repo = repo;
        _bus = bus;
        _time = time;
        _runs.Finished += OnRunFinished;
    }

    public ChatState Get(string flowId)
    {
        var flow = _flows.Get(flowId);
        string? pending;
        lock (_gate) pending = _pending.GetValueOrDefault(flowId);
        return new ChatState(_repo.List(flowId, MaxStoredMessages), pending, ChatTrigger(flow) is not null);
    }

    public SendChatResult Send(string flowId, string? text)
    {
        var flow = _flows.Get(flowId);
        var trigger = ChatTrigger(flow) ?? throw new ArgumentException("This flow has no Chat trigger. Add one in the editor to chat with it.");
        text = text?.Trim() ?? "";
        if (text.Length == 0) throw new ArgumentException("Write a message first.");
        if (text.Length > MaxMessageLength) throw new ArgumentException($"A message is limited to {MaxMessageLength:N0} characters.");

        lock (_gate)
        {
            if (_pending.ContainsKey(flowId)) throw new InvalidOperationException("The flow is still answering. Wait for the reply or stop it first.");

            var limit = Math.Clamp(ParamReader.GetInt(trigger["params"] as JObject ?? new JObject(), "historyLimit", ChatTriggerCard.DefaultHistoryLimit), 0, ChatTriggerCard.MaxHistoryLimit);
            var history = new JArray(limit == 0 ? [] : _repo.List(flowId, limit * 2).Where(m => m.Role != ChatRole.Error).TakeLast(limit)
                .Select(m => new JObject { ["role"] = m.Role == ChatRole.User ? "user" : "assistant", ["text"] = m.Text }));
            var message = new ChatMessage(Guid.NewGuid().ToString("N"), flowId, ChatRole.User, text, null, _time.GetUtcNow());
            _repo.Add(message);

            FlowRun run;
            try
            {
                run = _runs.Start(flowId, new JObject { ["message"] = text, ["history"] = history }, (string)trigger["id"]!);
            }
            catch
            {
                _bus.PublishChatChanged(flowId); // the message was saved: show it, the caller reports why nothing started
                throw;
            }
            _replyCards[flowId] = ReplyCards(flow);
            _pending[flowId] = run.Id; // registered before the run can end: OnRunFinished takes the same lock
            _repo.Trim(flowId, MaxStoredMessages);
            _bus.PublishChatChanged(flowId);
            return new SendChatResult(message, run.Id);
        }
    }

    public void Cancel(string flowId)
    {
        string? run;
        lock (_gate) run = _pending.GetValueOrDefault(flowId);
        if (run is not null) _runs.Cancel(run);
    }

    public void Clear(string flowId)
    {
        _flows.Get(flowId);
        lock (_gate)
        {
            if (_pending.ContainsKey(flowId)) throw new InvalidOperationException("The flow is still answering. Stop it before clearing the chat.");
            _repo.DeleteFlow(flowId);
        }
        _bus.PublishChatChanged(flowId);
    }

    private void OnRunFinished(FlowRun run)
    {
        lock (_gate)
        {
            if (!_pending.TryGetValue(run.FlowId, out var pendingRun) || pendingRun != run.Id) return;
            _pending.Remove(run.FlowId);
            _replyCards.Remove(run.FlowId, out var replies);
            var (role, text) = Answer(run, replies ?? []);
            _repo.Add(new ChatMessage(Guid.NewGuid().ToString("N"), run.FlowId, role, text, run.Id, _time.GetUtcNow()));
            _repo.Trim(run.FlowId, MaxStoredMessages);
        }
        _bus.PublishChatChanged(run.FlowId);
    }

    /// <summary>The text of the Chat reply card that finished last; without one, the `text` of the last card that finished; otherwise why there is no answer.</summary>
    public static (ChatRole Role, string Text) Answer(FlowRun run, IReadOnlySet<string> replyNodeIds)
    {
        static string? TextOf(NodeRun n) => (n.Output as JObject)?["text"] is { Type: JTokenType.String } t ? (string)t! : null;
        var done = run.Nodes.Where(n => n.Status == NodeRunStatus.Succeeded && TextOf(n) is not null).OrderBy(n => n.FinishedAt).ToList();
        var reply = done.LastOrDefault(n => replyNodeIds.Contains(n.NodeId)) ?? done.LastOrDefault();
        if (reply is not null) return (ChatRole.Assistant, TextOf(reply)!);
        if (run.Status == RunStatus.Cancelled) return (ChatRole.Error, "Stopped.");
        var failed = run.Nodes.FirstOrDefault(n => n.Status == NodeRunStatus.Failed);
        return (ChatRole.Error, run.Error ?? failed?.Error ?? "The flow finished without an answer. Add a Chat reply card at the end of it.");
    }

    private static HashSet<string> ReplyCards(Flow flow) =>
        ((flow.Definition["nodes"] as JArray)?.OfType<JObject>().Where(n => (string?)n["type"] == ChatReplyCard.TypeId).Select(n => (string)n["id"]!) ?? []).ToHashSet();

    private static JObject? ChatTrigger(Flow flow) =>
        (flow.Definition["nodes"] as JArray)?.OfType<JObject>().FirstOrDefault(n => (string?)n["type"] == ChatTriggerCard.TypeId);
}
