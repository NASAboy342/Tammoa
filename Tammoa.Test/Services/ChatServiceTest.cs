using Microsoft.Data.Sqlite;
using Newtonsoft.Json.Linq;
using NSubstitute;
using Tammoa.Enums;
using Tammoa.Models;
using Tammoa.Repositories;
using Tammoa.Services;

namespace Tammoa.Test.Services;

public class ChatServiceTest
{
    private string _dir = null!;
    private IFlowService _flows = null!;
    private IRunService _runs = null!;
    private IRunEventBus _bus = null!;
    private ChatRepository _repo = null!;
    private ChatService _sut = null!;
    private int _runCounter;

    [SetUp]
    public void SetUp()
    {
        _runCounter = 0;
        _dir = Path.Combine(Path.GetTempPath(), "tammoa-chatsvc-" + Guid.NewGuid().ToString("N"));
        _repo = new ChatRepository(Path.Combine(_dir, "t.db"));
        _flows = Substitute.For<IFlowService>();
        _runs = Substitute.For<IRunService>();
        _bus = Substitute.For<IRunEventBus>();
        _runs.Start(default!, default, default).ReturnsForAnyArgs(_ => Running("run" + ++_runCounter));
        _sut = new ChatService(_flows, _runs, _repo, _bus, TimeProvider.System);
        SetFlow("{\"historyLimit\":4}");
    }

    [TearDown]
    public void TearDown()
    {
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(_dir)) Directory.Delete(_dir, true);
    }

    private void SetFlow(string? chatParams, bool withChat = true)
    {
        var chat = withChat ? "{\"id\":\"chat\",\"type\":\"trigger.chat\",\"params\":" + chatParams + "}," : "";
        var def = JObject.Parse("{\"nodes\":[" + chat + "{\"id\":\"ai\",\"type\":\"ai.ollama\"},{\"id\":\"r1\",\"type\":\"chat.reply\"},{\"id\":\"r2\",\"type\":\"chat.reply\"}],\"edges\":[]}");
        _flows.Get("f1").Returns(new Flow("f1", "Agent", "", false, def, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow));
    }

    private static FlowRun Running(string id) => new(id, "f1", "Agent", RunStatus.Running, DateTimeOffset.UtcNow, null, null, null, []);

    private static FlowRun Finished(string id, RunStatus status, string? error = null, params NodeRun[] nodes) =>
        new(id, "f1", "Agent", status, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, null, error, nodes);

    private static NodeRun Done(string id, string text, int secs, JObject? extra = null)
    {
        var o = extra ?? new JObject();
        o["text"] = text;
        return new NodeRun(id, NodeRunStatus.Succeeded, null, DateTimeOffset.UtcNow.AddSeconds(secs), o);
    }

    private void Finish(FlowRun run) => _runs.Finished += Raise.Event<Action<FlowRun>>(run);

    [Test]
    public void Send_SavesTheMessage_StartsOnlyTheChatTrigger_WithMessageAndHistory_AndIsPending()
    {
        var result = _sut.Send("f1", "  Hello  ");
        Assert.That(result.Message.Text, Is.EqualTo("Hello"));
        Assert.That(result.RunId, Is.EqualTo("run1"));
        _runs.Received(1).Start("f1", Arg.Is<JToken?>(t => (string?)t!["message"] == "Hello" && ((JArray)t["history"]!).Count == 0), "chat");
        var state = _sut.Get("f1");
        Assert.That(state.PendingRunId, Is.EqualTo("run1"));
        Assert.That(state.HasChatTrigger, Is.True);
        Assert.That(state.Messages.Select(m => m.Text), Is.EqualTo(new[] { "Hello" }));
        _bus.Received().PublishChatChanged("f1");
    }

    [Test]
    public void TheLastReplyCardThatFinished_BecomesTheAnswer_AndThePendingStateEnds()
    {
        _sut.Send("f1", "Hi");
        Finish(Finished("run1", RunStatus.Succeeded, null, Done("ai", "draft", 1), Done("r1", "first", 2), Done("r2", "second", 3)));
        var state = _sut.Get("f1");
        Assert.That(state.PendingRunId, Is.Null);
        Assert.That(state.Messages.Select(m => (m.Role, m.Text)), Is.EqualTo(new[] { (ChatRole.User, "Hi"), (ChatRole.Assistant, "second") }));
        Assert.That(state.Messages[1].RunId, Is.EqualTo("run1"));
    }

    [Test]
    public void WithoutAReplyCard_TheLastFinishedCardsTextIsUsed()
    {
        _sut.Send("f1", "Hi");
        Finish(Finished("run1", RunStatus.Succeeded, null, Done("ai", "the model said this", 1), new NodeRun("r1", NodeRunStatus.Skipped)));
        Assert.That(_sut.Get("f1").Messages[1].Text, Is.EqualTo("the model said this"));
    }

    [Test]
    public void AFailedRunWithoutAnswer_ShowsTheErrorAsAnErrorMessage()
    {
        _sut.Send("f1", "Hi");
        Finish(Finished("run1", RunStatus.Failed, "Ollama is not reachable.", new NodeRun("ai", NodeRunStatus.Failed, Error: "Ollama is not reachable.")));
        var reply = _sut.Get("f1").Messages[1];
        Assert.That(reply.Role, Is.EqualTo(ChatRole.Error));
        Assert.That(reply.Text, Is.EqualTo("Ollama is not reachable."));
    }

    [Test]
    public void ACancelledRun_SaysStopped_AndNoAnswerAtAllExplainsWhatToAdd()
    {
        _sut.Send("f1", "one");
        Finish(Finished("run1", RunStatus.Cancelled));
        Assert.That(_sut.Get("f1").Messages[1].Text, Is.EqualTo("Stopped."));

        _sut.Send("f1", "two");
        Finish(Finished("run2", RunStatus.Succeeded));
        Assert.That(_sut.Get("f1").Messages[3].Text, Does.Contain("Chat reply"));
    }

    [Test]
    public void ASecondMessageWhileAnswering_IsRefused409_AndCancelStopsThePendingRun()
    {
        _sut.Send("f1", "one");
        Assert.Throws<InvalidOperationException>(() => _sut.Send("f1", "two"));
        Assert.Throws<InvalidOperationException>(() => _sut.Clear("f1"));
        _sut.Cancel("f1");
        _runs.Received(1).Cancel("run1");
    }

    [Test]
    public void History_IsTheLastNMessages_WithoutErrors_AsUserAndAssistant()
    {
        _sut.Send("f1", "q1"); Finish(Finished("run1", RunStatus.Succeeded, null, Done("r1", "a1", 1)));
        _sut.Send("f1", "q2"); Finish(Finished("run2", RunStatus.Failed, "boom"));
        _sut.Send("f1", "q3"); Finish(Finished("run3", RunStatus.Succeeded, null, Done("r1", "a3", 1)));
        _sut.Send("f1", "q4");
        var call = _runs.ReceivedCalls().Last(c => c.GetMethodInfo().Name == "Start");
        var history = (JArray)((JObject)call.GetArguments()[1]!)["history"]!;
        // stored: q1 a1 q2 (error) q3 a3 -> the error reply is not history; the last 4 of the rest
        Assert.That(history.Select(h => (string)h["role"]! + ":" + (string)h["text"]!), Is.EqualTo(new[] { "assistant:a1", "user:q2", "user:q3", "assistant:a3" }));
    }

    [Test]
    public void HistoryLimitZero_SendsNoHistory()
    {
        SetFlow("{\"historyLimit\":0}");
        _sut.Send("f1", "q1"); Finish(Finished("run1", RunStatus.Succeeded, null, Done("r1", "a1", 1)));
        _sut.Send("f1", "q2");
        var call = _runs.ReceivedCalls().Last(c => c.GetMethodInfo().Name == "Start");
        Assert.That((JArray)((JObject)call.GetArguments()[1]!)["history"]!, Is.Empty);
    }

    [TestCase("")]
    [TestCase("   ")]
    [TestCase(null)]
    public void EmptyMessage_IsRefused400(string? text) => Assert.Throws<ArgumentException>(() => _sut.Send("f1", text));

    [Test]
    public void TooLongMessage_AndAFlowWithoutAChatTrigger_AreRefused400()
    {
        Assert.Throws<ArgumentException>(() => _sut.Send("f1", new string('x', ChatService.MaxMessageLength + 1)));
        SetFlow(null, withChat: false);
        Assert.Throws<ArgumentException>(() => _sut.Send("f1", "hi"));
        Assert.That(_sut.Get("f1").HasChatTrigger, Is.False);
    }

    [Test]
    public void AStartThatFails_KeepsTheMessage_ButIsNotPending()
    {
        _runs.Start(default!, default, default).ReturnsForAnyArgs(_ => throw new ArgumentException("nope"));
        Assert.Throws<ArgumentException>(() => _sut.Send("f1", "hi"));
        var state = _sut.Get("f1");
        Assert.That(state.PendingRunId, Is.Null);
        Assert.That(state.Messages, Has.Count.EqualTo(1));
    }

    [Test]
    public void AnUnknownFlow_Is404_AndClearRemovesTheConversation()
    {
        _flows.Get("zz").Returns(_ => throw new KeyNotFoundException());
        Assert.Throws<KeyNotFoundException>(() => _sut.Get("zz"));
        _sut.Send("f1", "a"); Finish(Finished("run1", RunStatus.Succeeded, null, Done("r1", "b", 1)));
        _sut.Clear("f1");
        Assert.That(_sut.Get("f1").Messages, Is.Empty);
    }

    [Test]
    public void AFinishedRunThatIsNotTheChatsRun_IsIgnored()
    {
        _sut.Send("f1", "a");
        Finish(Finished("other-run", RunStatus.Succeeded, null, Done("r1", "not for the chat", 1)));
        Assert.That(_sut.Get("f1").PendingRunId, Is.EqualTo("run1"));
        Assert.That(_sut.Get("f1").Messages, Has.Count.EqualTo(1));
    }
}
