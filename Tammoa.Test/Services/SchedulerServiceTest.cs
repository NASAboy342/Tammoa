using Newtonsoft.Json.Linq;
using NSubstitute;
using Tammoa.Enums;
using Tammoa.Models;
using Tammoa.Services;
using Tammoa.Services.Cards;

namespace Tammoa.Test.Services;

public class SchedulerServiceTest
{
    private sealed class FixedTime(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private static readonly DateTimeOffset T0 = new(2026, 1, 5, 12, 0, 0, TimeSpan.Zero);
    private FixedTime _time = null!;
    private IFlowService _flows = null!;
    private IRunService _runs = null!;
    private SchedulerService _sut = null!;

    [SetUp]
    public void SetUp()
    {
        _time = new FixedTime(T0);
        _flows = Substitute.For<IFlowService>();
        _runs = Substitute.For<IRunService>();
        _runs.Start(default!, default, default).ReturnsForAnyArgs(c => Run("run-" + Guid.NewGuid().ToString("N")[..6], RunStatus.Running));
        _sut = new SchedulerService(_flows, _runs, _time, TimeZoneInfo.Utc);
    }

    private static FlowRun Run(string id, RunStatus status) => new(id, "f1", "Flow", status, T0, null, null, null, []);

    private void Flows(bool enabled, string scheduleParams, string name = "Flow")
    {
        var def = JObject.Parse("{\"nodes\":[{\"id\":\"tick\",\"type\":\"trigger.schedule\",\"name\":\"Tick\",\"params\":" + scheduleParams + "},{\"id\":\"m\",\"type\":\"trigger.manual\"}],\"edges\":[]}");
        var flow = new Flow("f1", name, "", enabled, def, T0, T0);
        _flows.List().Returns([new FlowSummary("f1", name, "", enabled, 2, T0, T0) { Triggers = [ScheduleTriggerCard.TypeId, "trigger.manual"] }]);
        _flows.Get("f1").Returns(flow);
    }

    [Test]
    public void NothingFiresBeforeItsTime_ThenFiresOnceStartingOnlyThatTrigger()
    {
        Flows(true, "{\"intervalValue\":10,\"intervalUnit\":\"minutes\"}");
        _sut.Tick();
        _time.Now = T0.AddMinutes(9);
        _sut.Tick();
        _runs.DidNotReceiveWithAnyArgs().Start(default!, default, default);

        _time.Now = T0.AddMinutes(10);
        _sut.Tick();
        _runs.Received(1).Start("f1", null, "tick");
        _sut.Tick();
        _runs.Received(1).Start("f1", null, "tick"); // not again until the next time
    }

    [Test]
    public void ADisabledFlowNeverRuns_AndEnablingStartsFresh_NoCatchUp()
    {
        Flows(false, "{\"intervalValue\":1,\"intervalUnit\":\"minutes\"}");
        _time.Now = T0.AddHours(3);
        _sut.Tick();
        _runs.DidNotReceiveWithAnyArgs().Start(default!, default, default);
        var info = _sut.List().Single();
        Assert.That(info.Enabled, Is.False);
        Assert.That(info.NextRunAt, Is.Null);
        Assert.That(info.Summary, Is.EqualTo("Every minute"));

        Flows(true, "{\"intervalValue\":1,\"intervalUnit\":\"minutes\"}");
        _sut.Tick();
        _runs.DidNotReceiveWithAnyArgs().Start(default!, default, default); // the hours missed while disabled are not replayed
        Assert.That(_sut.List().Single().NextRunAt, Is.EqualTo(T0.AddHours(3).AddMinutes(1)));
    }

    [Test]
    public void ALongSleep_FiresOnce_NotOncePerMissedTime()
    {
        Flows(true, "{\"intervalValue\":1,\"intervalUnit\":\"minutes\"}");
        _sut.Tick();
        _time.Now = T0.AddHours(5);
        _sut.Tick();
        _runs.Received(1).Start("f1", null, "tick");
        Assert.That(_sut.List().Single().NextRunAt, Is.EqualTo(T0.AddHours(5).AddMinutes(1)));
    }

    [Test]
    public void SkipIfRunning_DoesNotStartASecondRunWhileTheFirstIsGoing()
    {
        Flows(true, "{\"intervalValue\":1,\"intervalUnit\":\"minutes\"}");
        _runs.Get("r1").Returns(Run("r1", RunStatus.Running));
        _runs.Start(default!, default, default).ReturnsForAnyArgs(Run("r1", RunStatus.Running));
        _sut.Tick();
        _time.Now = T0.AddMinutes(1);
        _sut.Tick();
        _runs.Received(1).Start("f1", null, "tick");

        _runs.Get("r1").Returns(Run("r1", RunStatus.Succeeded));
        _time.Now = T0.AddMinutes(2);
        _sut.Tick();
        _runs.Received(2).Start("f1", null, "tick");
    }

    [Test]
    public void SkipIfRunningOff_StartsEveryTime()
    {
        Flows(true, "{\"intervalValue\":1,\"intervalUnit\":\"minutes\",\"skipIfRunning\":false}");
        _runs.Start(default!, default, default).ReturnsForAnyArgs(Run("r1", RunStatus.Running));
        _runs.Get("r1").Returns(Run("r1", RunStatus.Running));
        _sut.Tick();
        _time.Now = T0.AddMinutes(1);
        _sut.Tick();
        _time.Now = T0.AddMinutes(2);
        _sut.Tick();
        _runs.Received(2).Start("f1", null, "tick");
    }

    [Test]
    public void TheRunInputOfTheCard_IsPassedToTheRun()
    {
        Flows(true, "{\"intervalValue\":1,\"intervalUnit\":\"minutes\",\"runInput\":\"{\\\"topic\\\":\\\"news\\\"}\"}");
        _sut.Tick();
        _time.Now = T0.AddMinutes(1);
        _sut.Tick();
        _runs.Received(1).Start("f1", Arg.Is<JToken?>(t => (string?)t!["topic"] == "news"), "tick");
    }

    [Test]
    public void ChangingTheSchedule_RecomputesFromNow()
    {
        Flows(true, "{\"intervalValue\":1,\"intervalUnit\":\"hours\"}");
        _sut.Tick();
        Assert.That(_sut.List().Single().NextRunAt, Is.EqualTo(T0.AddHours(1)));
        _time.Now = T0.AddMinutes(10);
        Flows(true, "{\"intervalValue\":2,\"intervalUnit\":\"hours\"}");
        Assert.That(_sut.List().Single().NextRunAt, Is.EqualTo(T0.AddMinutes(10).AddHours(2)));
    }

    [Test]
    public void AnInvalidSchedule_IsReportedNotFired_AndDoesNotStopOthers()
    {
        Flows(true, "{\"mode\":\"daily\",\"time\":\"nope\"}");
        _sut.Tick();
        var info = _sut.List().Single();
        Assert.That(info.Error, Does.Contain("HH:mm"));
        Assert.That(info.NextRunAt, Is.Null);
        _runs.DidNotReceiveWithAnyArgs().Start(default!, default, default);
    }

    [Test]
    public void AStartThatFails_IsRecordedOnTheScheduleAndTheNextTimeIsStillSet()
    {
        Flows(true, "{\"intervalValue\":1,\"intervalUnit\":\"minutes\"}");
        _runs.Start(default!, default, default).ReturnsForAnyArgs(_ => throw new ArgumentException("Add a trigger card to run this flow."));
        _sut.Tick();
        _time.Now = T0.AddMinutes(1);
        _sut.Tick();
        var info = _sut.List().Single();
        Assert.That(info.Error, Does.Contain("trigger"));
        Assert.That(info.NextRunAt, Is.EqualTo(T0.AddMinutes(2)));
    }
}
