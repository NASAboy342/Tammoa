using Newtonsoft.Json.Linq;
using Tammoa.Enums;
using Tammoa.Helper;
using Tammoa.Models;

namespace Tammoa.Services.Cards;

/// <summary>Starts the flow by the clock. The scheduler (<see cref="SchedulerService"/>) starts a run of this trigger when its time comes, but only while the flow is Enabled and the app is open.</summary>
public class ScheduleTriggerCard : ICardType
{
    public const string TypeId = "trigger.schedule";
    private readonly TimeProvider _time;

    public ScheduleTriggerCard(TimeProvider time) => _time = time;

    public CardTypeInfo Info { get; } = new(
        TypeId, "Schedule trigger",
        "Starts the flow on a schedule (every N minutes, every day at a time, or on chosen weekdays) while the flow is Enabled and Tammoa is open. Output: { firedAt, date, time, weekday, input }.",
        CardCategory.Trigger, "calendar",
        [
            new CardParamInfo("mode", "Runs", ParamKind.Select, DefaultValue: ScheduleSpec.Interval,
                Options: [new(ScheduleSpec.Interval, "Every so often"), new(ScheduleSpec.Daily, "Every day at a time"), new(ScheduleSpec.Weekly, "On chosen days at a time")]),
            new CardParamInfo("intervalValue", "Every", ParamKind.Number, DefaultValue: 5, Help: "At least 10 seconds.",
                VisibleWhen: new ParamVisibility("mode", [ScheduleSpec.Interval])),
            new CardParamInfo("intervalUnit", "Unit", ParamKind.Select, DefaultValue: "minutes",
                Options: [new("seconds", "Seconds"), new("minutes", "Minutes"), new("hours", "Hours"), new("days", "Days")],
                VisibleWhen: new ParamVisibility("mode", [ScheduleSpec.Interval])),
            new CardParamInfo("time", "At", ParamKind.Text, DefaultValue: "09:00", Placeholder: "09:00", Help: "24-hour time, this computer's time zone (HH:mm).",
                VisibleWhen: new ParamVisibility("mode", [ScheduleSpec.Daily, ScheduleSpec.Weekly])),
            new CardParamInfo("days", "Days", ParamKind.MultiSelect, DefaultValue: new JArray("mon", "tue", "wed", "thu", "fri"),
                Options: [new("mon", "Mon"), new("tue", "Tue"), new("wed", "Wed"), new("thu", "Thu"), new("fri", "Fri"), new("sat", "Sat"), new("sun", "Sun")],
                VisibleWhen: new ParamVisibility("mode", [ScheduleSpec.Weekly])),
            new CardParamInfo("skipIfRunning", "Skip if still running", ParamKind.Bool, DefaultValue: true, Help: "Do not start a new run while the previous scheduled run of this card is still going."),
            new CardParamInfo("runInput", "Run input", ParamKind.Textarea, Help: "Optional text or JSON handed to the flow (like the Run input of a manual run): the next card reads it as {{input.input}}."),
        ])
    {
        Guide = new CardGuide(
            "Runs the flow by itself on a schedule. Switch the flow to Enabled; the next run time is shown in the flow's toolbar and in the list.",
            "A trigger takes no input from another card. The scheduler starts it; Run input is the optional text or JSON you set on the card (also available everywhere as {{run.input}}). Pressing Run in the editor tests the flow at once.",
            new JObject { ["firedAt"] = "2026-01-05T09:00:00.0000000+00:00", ["date"] = "2026-01-05", ["time"] = "09:00", ["weekday"] = "Monday", ["input"] = null },
            [
                new GuideExample("Every 15 minutes", "Runs the flow every 15 minutes.", new JObject { ["mode"] = "interval", ["intervalValue"] = 15, ["intervalUnit"] = "minutes" },
                    Result: "Starts a run every 15 minutes while the flow is Enabled. The next card can read {{input.time}} or {{input.date}}."),
                new GuideExample("Weekday mornings", "Runs at 08:30 from Monday to Friday.", new JObject { ["mode"] = "weekly", ["time"] = "08:30", ["days"] = new JArray("mon", "tue", "wed", "thu", "fri") },
                    Result: "Starts a run at 08:30 on weekdays, in this computer's time zone."),
            ],
            ["A schedule only runs while Tammoa is open and the flow is Enabled. If the computer was asleep at the time, the run happens once when it wakes (missed runs are not repeated).",
             "A flow can have several Schedule triggers (for example one for mornings and one for evenings). Each starts only its own branch.",
             "Add a Manual trigger too if you also want to run the flow by hand with the Run button."]),
    };

    public Task<CardResult> ExecuteAsync(CardExecutionContext context, CancellationToken ct)
    {
        var now = _time.GetUtcNow();
        var local = TimeZoneInfo.ConvertTime(now, TimeZoneInfo.Local);
        return Task.FromResult<CardResult>(new JObject
        {
            ["firedAt"] = now.ToString("o"),
            ["date"] = local.ToString("yyyy-MM-dd"),
            ["time"] = local.ToString("HH:mm"),
            ["weekday"] = local.DayOfWeek.ToString(),
            ["input"] = context.RunInput?.DeepClone() ?? JValue.CreateNull(),
        });
    }
}
