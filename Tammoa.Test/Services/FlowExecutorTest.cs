using Newtonsoft.Json.Linq;
using NSubstitute;
using Tammoa.Enums;
using Tammoa.Models;
using Tammoa.Services;

namespace Tammoa.Test.Services;

public class FlowExecutorTest
{
    /// <summary>Scriptable card: records calls, returns its param "out" (or throws "fail"), can block until released.</summary>
    private sealed class FakeCard : ICardType
    {
        public FakeCard(string type, bool trigger = false, bool source = false) =>
            Info = new CardTypeInfo(type, type, "", trigger ? CardCategory.Trigger : CardCategory.Action, "zap", []) { IsSource = source };
        public CardTypeInfo Info { get; }
        public List<CardExecutionContext> Calls { get; } = new();
        public TaskCompletionSource? Gate { get; set; }
        public Action<JToken>? LateProgress { get; private set; }
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task<CardResult> ExecuteAsync(CardExecutionContext c, CancellationToken ct)
        {
            lock (Calls) Calls.Add(c);
            if (c.Params["report"] is JArray reports)
                foreach (var r in reports) c.Progress?.Invoke(new JObject { ["text"] = (string?)r });
            if (c.Params["spam"] is { } spam)
            {
                LateProgress = c.Progress;
                await Task.WhenAll(Enumerable.Range(0, 4).Select(t => Task.Run(() => { for (var i = 0; i < (int)spam; i++) c.Progress?.Invoke(new JObject { ["text"] = $"t{t}-{i}" }); })));
            }
            Started.TrySetResult();
            if (Gate is not null) await Gate.Task.WaitAsync(ct);
            if (c.Params["fail"] is not null) throw new InvalidOperationException((string)c.Params["fail"]!);
            return new CardResult(c.Params["out"]?.DeepClone() ?? new JObject { ["from"] = c.Params["name"] }, (string?)c.Params["branch"]);
        }
    }

    private sealed class Registry(params FakeCard[] cards) : ICardRegistry
    {
        public IReadOnlyList<CardTypeInfo> All() => cards.Select(c => c.Info).ToList();
        public ICardType? Find(string type) => cards.FirstOrDefault(c => c.Info.Type == type);
    }

    // NUnit shares one fixture instance across the tests of a class, so everything stateful is rebuilt in SetUp
    // (a gate left closed by one test once blocked the next).
    private FakeCard _trigger = null!;
    private FakeCard _act = null!;
    private FakeCard _source = null!;
    private IDataService _dataService = null!;
    private FlowExecutor _sut = null!;
    private List<FlowRun> _snapshots = null!;

    [SetUp]
    public void SetUp()
    {
        _trigger = new FakeCard("trigger", trigger: true);
        _act = new FakeCard("act");
        _source = new FakeCard("src", source: true);
        _snapshots = new List<FlowRun>();
        _dataService = Substitute.For<IDataService>();
        _dataService.LoadContext(default!, default!).ReturnsForAnyArgs(new JObject());
        _sut = new FlowExecutor(new Registry(_trigger, _act, _source), TimeProvider.System, _dataService);
    }

    private static JObject Def(string nodes, string edges) => JObject.Parse($"{{\"nodes\":{nodes},\"edges\":{edges}}}");

    private static string N(string id, string type = "act", string? p = null) => $"{{\"id\":\"{id}\",\"type\":\"{type}\",\"params\":{p ?? $"{{\"name\":\"{id}\"}}"}}}";
    private static string E(string s, string t) => $"{{\"source\":\"{s}\",\"target\":\"{t}\"}}";

    private async Task<FlowRun> Run(JObject def, JToken? runInput = null, CancellationToken ct = default)
    {
        var nodeIds = ((JArray)def["nodes"]!).Select(n => (string)n["id"]!);
        var initial = new FlowRun("r", "f", "Flow", RunStatus.Running, DateTimeOffset.UtcNow, null, runInput, null, nodeIds.Select(i => new NodeRun(i, NodeRunStatus.Pending)).ToList());
        lock (_snapshots) _snapshots.Clear();
        return await _sut.ExecuteAsync(initial, def, runInput, r => { lock (_snapshots) _snapshots.Add(r); }, ct);
    }

    private static NodeRunStatus S(FlowRun r, string id) => r.Nodes.Single(n => n.NodeId == id).Status;

    [Test]
    public async Task Linear_RunsInOrderAndPassesOutputAsInput()
    {
        var run = await Run(Def($"[{N("t", "trigger")},{N("a", p: "{\"out\":{\"v\":1}}")},{N("b")}]", $"[{E("t", "a")},{E("a", "b")}]"), "hi");
        Assert.That(run.Status, Is.EqualTo(RunStatus.Succeeded));
        Assert.That(run.Nodes.All(n => n.Status == NodeRunStatus.Succeeded), Is.True);
        Assert.That(_trigger.Calls[0].RunInput!.ToString(), Is.EqualTo("hi"));
        Assert.That(_trigger.Calls[0].Input, Is.Null);
        Assert.That((int)_act.Calls.Single(c => (string?)c.Params["name"] == "b").Input!["v"]!, Is.EqualTo(1));
        Assert.That(run.FinishedAt, Is.Not.Null);
    }

    [Test]
    public async Task OnlyTheStartingTriggersRun_TheOtherTriggerAndItsBranchAreSkipped()
    {
        var def = Def($"[{N("t1", "trigger")},{N("t2", "trigger")},{N("a")},{N("b")}]", $"[{E("t1", "a")},{E("t2", "b")}]");
        var initial = new FlowRun("r", "f", "Flow", RunStatus.Running, DateTimeOffset.UtcNow, null, null, null, ((JArray)def["nodes"]!).Select(n => new NodeRun((string)n["id"]!, NodeRunStatus.Pending)).ToList());
        var run = await _sut.ExecuteAsync(initial, def, null, _ => { }, default, new HashSet<string> { "t2" });
        Assert.That(S(run, "t2"), Is.EqualTo(NodeRunStatus.Succeeded));
        Assert.That(S(run, "b"), Is.EqualTo(NodeRunStatus.Succeeded));
        Assert.That(S(run, "t1"), Is.EqualTo(NodeRunStatus.Skipped));
        Assert.That(S(run, "a"), Is.EqualTo(NodeRunStatus.Skipped));
    }

    [Test]
    public async Task EmitsASnapshotForEveryStateChange_EndingWithTheFinishedRun()
    {
        var run = await Run(Def($"[{N("t", "trigger")},{N("a")}]", $"[{E("t", "a")}]"));
        lock (_snapshots)
        {
            Assert.That(_snapshots.Count, Is.GreaterThanOrEqualTo(5)); // t running, t done, a running, a done, final
            Assert.That(_snapshots.Any(s => S(s, "a") == NodeRunStatus.Running), Is.True);
            Assert.That(_snapshots.Last().Status, Is.EqualTo(RunStatus.Succeeded));
        }
        Assert.That(run, Is.SameAs(_snapshots.Last()));
    }

    private static JToken? InputOf(FlowRun r, string id) => r.Nodes.Single(n => n.NodeId == id).Input;

    [Test]
    public async Task EachCardKeepsTheInputItReceived()
    {
        var run = await Run(Def($"[{N("t", "trigger")},{N("a", p: "{\"name\":\"a\",\"out\":{\"v\":1}}")},{N("b", p: "{\"name\":\"b\",\"out\":{\"w\":2}}")},{N("m")}]",
            $"[{E("t", "a")},{E("t", "b")},{E("a", "m")},{E("b", "m")}]"), "typed");
        Assert.That(InputOf(run, "t"), Is.Null, "a trigger takes no input (it gets the run input)");
        Assert.That(InputOf(run, "a"), Is.Not.Null, "a card after the trigger got the trigger's output");
        Assert.That((string?)InputOf(run, "a")!["from"], Is.EqualTo("t"));
        Assert.That(InputOf(run, "m"), Is.InstanceOf<JArray>(), "several active connections: a list of their outputs");
        Assert.That(((JArray)InputOf(run, "m")!).Count, Is.EqualTo(2));
        Assert.That((int)InputOf(run, "m")![0]!["v"]!, Is.EqualTo(1));
        Assert.That((int)InputOf(run, "m")![1]!["w"]!, Is.EqualTo(2));
    }

    [Test]
    public async Task InputIsKeptWhileRunning_AndAfterAFailure()
    {
        var run = await Run(Def($"[{N("t", "trigger")},{N("a", p: "{\"name\":\"a\",\"out\":{\"v\":1}}")},{N("bad", p: "{\"name\":\"bad\",\"fail\":\"boom\"}")}]", $"[{E("t", "a")},{E("a", "bad")}]"));
        Assert.That(S(run, "bad"), Is.EqualTo(NodeRunStatus.Failed));
        Assert.That((int)InputOf(run, "bad")!["v"]!, Is.EqualTo(1), "a failed card still shows what it was given, which is the first thing you want to see");
        lock (_snapshots)
        {
            var whileRunning = _snapshots.First(s => S(s, "bad") == NodeRunStatus.Running);
            Assert.That((int)InputOf(whileRunning, "bad")!["v"]!, Is.EqualTo(1));
        }
        Assert.That(run.Nodes.Single(n => n.NodeId == "t").Output, Is.Not.Null);
    }

    [Test]
    public async Task SkippedCards_HaveNoInput()
    {
        var run = await Run(Def($"[{N("t", "trigger")},{B("if", "false")},{N("yes")}]", $"[{E("t", "if")},{EH("if", "true", "yes")}]"));
        Assert.That(S(run, "yes"), Is.EqualTo(NodeRunStatus.Skipped));
        Assert.That(InputOf(run, "yes"), Is.Null);
    }

    // ---- sources (e.g. the Data card): they need no trigger
    [Test]
    public async Task ASource_RunsWithoutATriggerOrAnyConnection_ButAnOrdinaryUnconnectedCardStillDoesNot()
    {
        var run = await Run(Def($"[{N("t", "trigger")},{N("d", "src")},{N("loose")}]", "[]"));
        Assert.That(S(run, "d"), Is.EqualTo(NodeRunStatus.Succeeded));
        Assert.That(S(run, "loose"), Is.EqualTo(NodeRunStatus.Skipped));
        Assert.That(InputOf(run, "d"), Is.Null, "a source gets no input");
    }

    [Test]
    public async Task ASourceCanFeedACard_AndThatCardRunsWithoutNeedingTheTriggerPath()
    {
        var run = await Run(Def($"[{N("d", "src", "{\"name\":\"d\",\"out\":{\"text\":\"stored\"}}")},{N("a")}]", $"[{E("d", "a")}]"));
        Assert.That(S(run, "a"), Is.EqualTo(NodeRunStatus.Succeeded));
        Assert.That((string?)InputOf(run, "a")!["text"], Is.EqualTo("stored"));
    }

    [Test]
    public async Task ASourceThatIsConnectedInto_WaitsForItsParent_LikeAnyCard()
    {
        _act.Gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var runTask = Run(Def($"[{N("t", "trigger")},{N("a")},{N("d", "src")}]", $"[{E("t", "a")},{E("a", "d")}]"));
        await _act.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await Task.Delay(100);
        lock (_source.Calls) Assert.That(_source.Calls, Is.Empty, "not started while its parent still runs");
        _act.Gate.SetResult();
        var run = await runTask;
        Assert.That(S(run, "d"), Is.EqualTo(NodeRunStatus.Succeeded));
        Assert.That(InputOf(run, "d"), Is.Not.Null, "it received the parent's output");
    }

    // ---- the Data cards are handed to every card, read when that card starts
    [Test]
    public async Task EveryCardGetsTheDataCards_ReadWhenItStarts()
    {
        _dataService.LoadContext(default!, default!).ReturnsForAnyArgs(JObject.Parse("{\"x\":1}"), JObject.Parse("{\"x\":2}"));
        var def = Def($"[{N("t", "trigger")},{N("a")}]", $"[{E("t", "a")}]");
        await Run(def);
        Assert.That((int)_trigger.Calls[0].Data!["x"]!, Is.EqualTo(1));
        Assert.That((int)_act.Calls[0].Data!["x"]!, Is.EqualTo(2), "the second card re-read the data, so it sees what changed since");
        _dataService.Received(2).LoadContext("f", Arg.Is<JObject>(d => ReferenceEquals(d, def)));
    }

    [Test]
    public async Task EachCardKnowsItsFlowItsIdAndItsName()
    {
        await Run(Def($"[{{\"id\":\"t\",\"type\":\"trigger\",\"name\":\"  Start  \",\"params\":{{\"name\":\"t\"}}}},{N("a")}]", $"[{E("t", "a")}]"));
        Assert.That((_trigger.Calls[0].FlowId, _trigger.Calls[0].NodeId, _trigger.Calls[0].NodeName), Is.EqualTo(("f", "t", "Start")));
        Assert.That(_act.Calls[0].NodeName, Is.EqualTo("act"), "no name set: the card type's name");
    }

    [Test]
    public async Task AFailureReadingTheData_FailsThatCardNotTheEngine()
    {
        _dataService.LoadContext(default!, default!).ReturnsForAnyArgs<JObject>(_ => throw new IOException("disk gone"));
        var run = await Run(Def($"[{N("t", "trigger")}]", "[]"));
        Assert.That(S(run, "t"), Is.EqualTo(NodeRunStatus.Failed));
        Assert.That(run.Status, Is.EqualTo(RunStatus.Failed));
    }

    // ---- live progress of running cards
    private static JToken? LiveOf(FlowRun r, string id) => r.Nodes.Single(n => n.NodeId == id).Live;

    private async Task WaitFor(Func<bool> condition, string what)
    {
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (!condition() && DateTime.UtcNow < deadline) await Task.Delay(10);
        Assert.That(condition(), Is.True, $"timed out waiting for: {what}");
    }

    [Test]
    public async Task AWorkingCardShowsWhatItHasSoFar_ThenTheLiveTextIsReplacedByTheOutput()
    {
        _act.Gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var runTask = Run(Def($"[{N("t", "trigger")},{N("a", p: "{\"name\":\"a\",\"report\":[\"H\",\"He\",\"Hel\"],\"out\":{\"text\":\"Hello\"}}")}]", $"[{E("t", "a")}]"));
        await WaitFor(() => { lock (_snapshots) return _snapshots.Any(s => (string?)LiveOf(s, "a")?["text"] == "Hel"); }, "the last piece to be flushed");
        lock (_snapshots)
        {
            Assert.That(_snapshots.First(s => LiveOf(s, "a") is not null).Nodes.Single(n => n.NodeId == "a").Status, Is.EqualTo(NodeRunStatus.Running));
            Assert.That((string?)LiveOf(_snapshots.First(s => LiveOf(s, "a") is not null), "a")!["text"], Is.EqualTo("H"), "the first piece shows at once");
        }
        _act.Gate.SetResult();
        var run = await runTask;
        Assert.That(LiveOf(run, "a"), Is.Null, "a finished card has no live text any more");
        Assert.That((string?)run.Nodes.Single(n => n.NodeId == "a").Output!["text"], Is.EqualTo("Hello"));
        lock (_snapshots) Assert.That(_snapshots.Last().Nodes.All(n => n.Live is null), Is.True);
    }

    [Test]
    public async Task LiveUpdatesAreThrottled_ABurstIsNotOneSnapshotPerPiece()
    {
        _act.Gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var many = string.Join(",", Enumerable.Range(0, 300).Select(i => $"\"{i}\""));
        var runTask = Run(Def($"[{N("t", "trigger")},{N("a", p: "{\"name\":\"a\",\"report\":[" + many + "]}")}]", $"[{E("t", "a")}]"));
        await WaitFor(() => { lock (_snapshots) return _snapshots.Any(s => (string?)LiveOf(s, "a")?["text"] == "299"); }, "the final piece of the burst");
        _act.Gate.SetResult();
        await runTask;
        int liveSnapshots;
        lock (_snapshots) liveSnapshots = _snapshots.Count(s => LiveOf(s, "a") is not null);
        Assert.That(liveSnapshots, Is.InRange(2, 6), "first piece at once, the rest coalesced; not 300 snapshots");
    }

    [Test]
    public async Task ALateReportFromAFinishedCard_IsIgnored()
    {
        var run = await Run(Def($"[{N("t", "trigger")},{N("a", p: "{\"name\":\"a\",\"spam\":1}")}]", $"[{E("t", "a")}]"));
        int before;
        lock (_snapshots) before = _snapshots.Count;
        Assert.DoesNotThrow(() => _act.LateProgress!(new JObject { ["text"] = "too late" }));
        await Task.Delay(400); // longer than the live interval: a delayed flush must not appear either
        lock (_snapshots)
        {
            Assert.That(_snapshots.Count, Is.EqualTo(before));
            Assert.That(_snapshots.Last(), Is.SameAs(run));
        }
    }

    [Test]
    public async Task ManyThreadsReportingWhileTheRunFinishes_SnapshotsStayInOrder_AndTheFinalOneIsLast()
    {
        var run = await Run(Def($"[{N("t", "trigger")},{N("a", p: "{\"name\":\"a\",\"spam\":400}")},{N("b", p: "{\"name\":\"b\",\"spam\":400}")}]", $"[{E("t", "a")},{E("t", "b")}]"));
        await Task.Delay(300);
        lock (_snapshots)
        {
            var revisions = _snapshots.Select(s => s.Revision).ToList();
            Assert.That(revisions, Is.Ordered.Ascending, "the repository and the clients receive snapshots in revision order");
            Assert.That(revisions.Distinct().Count(), Is.EqualTo(revisions.Count));
            Assert.That(_snapshots.Last(), Is.SameAs(run));
            Assert.That(run.Status, Is.EqualTo(RunStatus.Succeeded));
            Assert.That(run.Nodes.All(n => n.Live is null), Is.True);
        }
    }

    [Test]
    public async Task TwoRunningCardsEachKeepTheirOwnLiveText()
    {
        _act.Gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var runTask = Run(Def($"[{N("t", "trigger")},{N("a", p: "{\"name\":\"a\",\"report\":[\"from a\"]}")},{N("b", p: "{\"name\":\"b\",\"report\":[\"from b\"]}")}]", $"[{E("t", "a")},{E("t", "b")}]"));
        await WaitFor(() => { lock (_snapshots) return _snapshots.Any(s => LiveOf(s, "a") is not null && LiveOf(s, "b") is not null); }, "both cards live at once");
        lock (_snapshots)
        {
            var both = _snapshots.First(s => LiveOf(s, "a") is not null && LiveOf(s, "b") is not null);
            Assert.That((string?)LiveOf(both, "a")!["text"], Is.EqualTo("from a"));
            Assert.That((string?)LiveOf(both, "b")!["text"], Is.EqualTo("from b"));
        }
        _act.Gate.SetResult();
        await runTask;
    }

    [Test]
    public async Task ACancelledCard_HasNoLiveTextLeft()
    {
        _act.Gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using var cts = new CancellationTokenSource();
        var runTask = Run(Def($"[{N("t", "trigger")},{N("a", p: "{\"name\":\"a\",\"report\":[\"partial\"]}")}]", $"[{E("t", "a")}]"), ct: cts.Token);
        await WaitFor(() => { lock (_snapshots) return _snapshots.Any(s => LiveOf(s, "a") is not null); }, "live text");
        cts.Cancel();
        var run = await runTask;
        Assert.That(S(run, "a"), Is.EqualTo(NodeRunStatus.Cancelled));
        Assert.That(LiveOf(run, "a"), Is.Null);
    }

    [Test]
    public async Task EverySnapshotHasAHigherRevisionThanTheOneBefore()
    {
        var run = await Run(Def($"[{N("t", "trigger")},{N("a")},{N("b")}]", $"[{E("t", "a")},{E("t", "b")}]"));
        lock (_snapshots)
        {
            var revisions = _snapshots.Select(s => s.Revision).ToList();
            Assert.That(revisions, Is.Ordered.Ascending);
            Assert.That(revisions.Distinct().Count(), Is.EqualTo(revisions.Count), "no two snapshots share a revision");
            Assert.That(run.Revision, Is.EqualTo(revisions.Last()));
            Assert.That(revisions.First(), Is.GreaterThan(0));
        }
    }

    private static string B(string id, string branch) => N(id, "act", $"{{\"name\":\"{id}\",\"branch\":\"{branch}\"}}");
    private static string EH(string s, string handle, string t) => $"{{\"source\":\"{s}\",\"sourceHandle\":\"{handle}\",\"target\":\"{t}\"}}";

    [Test]
    public async Task Branching_OnlyTheFiredHandleRuns_TheOtherBranchIsSkipped()
    {
        var run = await Run(Def($"[{N("t", "trigger")},{B("if", "true")},{N("yes")},{N("no")}]", $"[{E("t", "if")},{EH("if", "true", "yes")},{EH("if", "false", "no")}]"));
        Assert.That(S(run, "yes"), Is.EqualTo(NodeRunStatus.Succeeded));
        Assert.That(S(run, "no"), Is.EqualTo(NodeRunStatus.Skipped));
        Assert.That(run.Status, Is.EqualTo(RunStatus.Succeeded), "a skipped branch is not a failure");
    }

    [Test]
    public async Task Branching_OtherHandle_RunsTheOtherBranch()
    {
        var run = await Run(Def($"[{N("t", "trigger")},{B("if", "false")},{N("yes")},{N("no")}]", $"[{E("t", "if")},{EH("if", "true", "yes")},{EH("if", "false", "no")}]"));
        Assert.That(S(run, "yes"), Is.EqualTo(NodeRunStatus.Skipped));
        Assert.That(S(run, "no"), Is.EqualTo(NodeRunStatus.Succeeded));
    }

    [Test]
    public async Task Branching_BranchesMeetingAgain_RunWithTheSingleActiveInput()
    {
        var run = await Run(Def($"[{N("t", "trigger")},{B("if", "true")},{N("yes", p: "{\"name\":\"yes\",\"out\":{\"from\":\"yes\"}}")},{N("no")},{N("join")}]",
            $"[{E("t", "if")},{EH("if", "true", "yes")},{EH("if", "false", "no")},{E("yes", "join")},{E("no", "join")}]"));
        Assert.That(S(run, "join"), Is.EqualTo(NodeRunStatus.Succeeded));
        Assert.That(S(run, "no"), Is.EqualTo(NodeRunStatus.Skipped));
        var input = _act.Calls.Single(c => (string?)c.Params["name"] == "join").Input!;
        Assert.That(input, Is.InstanceOf<JObject>(), "one active parent: its output, not an array");
        Assert.That((string?)input["from"], Is.EqualTo("yes"));
    }

    [Test]
    public async Task Branching_AllConnectionsInactive_SkipsTheCard()
    {
        var run = await Run(Def($"[{N("t", "trigger")},{B("if", "false")},{N("yes")},{N("after")}]", $"[{E("t", "if")},{EH("if", "true", "yes")},{E("yes", "after")}]"));
        Assert.That(S(run, "yes"), Is.EqualTo(NodeRunStatus.Skipped));
        Assert.That(S(run, "after"), Is.EqualTo(NodeRunStatus.Skipped), "skip cascades");
    }

    [Test]
    public async Task Failure_MarksDownstreamSkipped_AndRunFailed()
    {
        var run = await Run(Def($"[{N("t", "trigger")},{N("a", p: "{\"fail\":\"boom\"}")},{N("b")}]", $"[{E("t", "a")},{E("a", "b")}]"));
        Assert.That(run.Status, Is.EqualTo(RunStatus.Failed));
        Assert.That(S(run, "a"), Is.EqualTo(NodeRunStatus.Failed));
        Assert.That(run.Nodes.Single(n => n.NodeId == "a").Error, Is.EqualTo("boom"));
        Assert.That(S(run, "b"), Is.EqualTo(NodeRunStatus.Skipped));
        Assert.That(run.Error, Is.EqualTo("boom"));
        Assert.That(_act.Calls.Any(c => (string?)c.Params["name"] == "b"), Is.False);
    }

    [Test]
    public async Task ParallelBranches_RunConcurrently_AndMergeInputsAsArray()
    {
        // a and b are released together only if both are running at the same time
        _act.Gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var runTask = Run(Def($"[{N("t", "trigger")},{N("a")},{N("b")},{N("d")}]", $"[{E("t", "a")},{E("t", "b")},{E("a", "d")},{E("b", "d")}]"));
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (DateTime.UtcNow < deadline) { lock (_act.Calls) if (_act.Calls.Count == 2) break; await Task.Delay(10); }
        lock (_act.Calls) Assert.That(_act.Calls.Count, Is.EqualTo(2), "both branches started before either finished");
        _act.Gate.SetResult();
        var run = await runTask;
        Assert.That(run.Status, Is.EqualTo(RunStatus.Succeeded));
        var merged = _act.Calls.Single(c => (string?)c.Params["name"] == "d").Input!;
        Assert.That(merged, Is.InstanceOf<JArray>());
        Assert.That(((JArray)merged).Count, Is.EqualTo(2));
    }

    [Test]
    public async Task CardsNotReachableFromATrigger_AreSkipped()
    {
        var run = await Run(Def($"[{N("t", "trigger")},{N("orphan")}]", "[]"));
        Assert.That(S(run, "orphan"), Is.EqualTo(NodeRunStatus.Skipped));
        Assert.That(run.Status, Is.EqualTo(RunStatus.Succeeded));
    }

    [Test]
    public async Task UnknownCardType_FailsThatCard()
    {
        var run = await Run(Def($"[{N("t", "trigger")},{N("x", "ghost")}]", $"[{E("t", "x")}]"));
        Assert.That(S(run, "x"), Is.EqualTo(NodeRunStatus.Failed));
        Assert.That(run.Status, Is.EqualTo(RunStatus.Failed));
    }

    [Test]
    public async Task Cancel_StopsRunningCard_AndCancelsTheRest()
    {
        _act.Gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using var cts = new CancellationTokenSource();
        var runTask = Run(Def($"[{N("t", "trigger")},{N("a")},{N("b")}]", $"[{E("t", "a")},{E("a", "b")}]"), ct: cts.Token);
        await _act.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        cts.Cancel();
        var run = await runTask;
        Assert.That(run.Status, Is.EqualTo(RunStatus.Cancelled));
        Assert.That(S(run, "a"), Is.EqualTo(NodeRunStatus.Cancelled));
        Assert.That(S(run, "b"), Is.EqualTo(NodeRunStatus.Cancelled));
        Assert.That(S(run, "t"), Is.EqualTo(NodeRunStatus.Succeeded));
    }

    [Test]
    public async Task TwoRunsAtOnce_AreIndependent()
    {
        _act.Gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var def = Def($"[{N("t", "trigger")},{N("a")}]", $"[{E("t", "a")}]");
        var first = Run(def, "one");
        var second = _sut.ExecuteAsync(new FlowRun("r2", "f", "Flow", RunStatus.Running, DateTimeOffset.UtcNow, null, "two", null, [new NodeRun("t", NodeRunStatus.Pending), new NodeRun("a", NodeRunStatus.Pending)]), def, "two", _ => { }, default);
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (DateTime.UtcNow < deadline) { lock (_act.Calls) if (_act.Calls.Count == 2) break; await Task.Delay(10); }
        lock (_act.Calls) Assert.That(_act.Calls.Count, Is.EqualTo(2));
        _act.Gate.SetResult();
        var runs = await Task.WhenAll(first, second);
        Assert.That(runs.All(r => r.Status == RunStatus.Succeeded), Is.True);
        Assert.That(runs.Select(r => r.Id), Is.EquivalentTo(new[] { "r", "r2" }));
    }
}
