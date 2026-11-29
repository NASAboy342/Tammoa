using Newtonsoft.Json.Linq;

namespace Tammoa.Helper;

/// <summary>What a Schedule trigger's settings mean, and when it fires next. Pure (no clock, no I/O): the scheduler passes the time in.
/// Times of day are in the computer's local time zone (the scheduler passes it in).</summary>
public sealed class ScheduleSpec
{
    public const string Interval = "interval", Daily = "daily", Weekly = "weekly";
    public static readonly TimeSpan MinInterval = TimeSpan.FromSeconds(10);
    public static readonly TimeSpan MaxInterval = TimeSpan.FromDays(366);
    private static readonly string[] DayKeys = ["mon", "tue", "wed", "thu", "fri", "sat", "sun"];

    public string Mode { get; private init; } = Interval;
    public TimeSpan Every { get; private init; }
    public TimeOnly TimeOfDay { get; private init; }
    public IReadOnlySet<DayOfWeek> Days { get; private init; } = new HashSet<DayOfWeek>();
    public bool SkipIfRunning { get; private init; } = true;
    /// <summary>Optional text or JSON handed to the flow as the run input.</summary>
    public JToken? RunInput { get; private init; }

    /// <exception cref="ArgumentException">A setting is not usable (the message says which).</exception>
    public static ScheduleSpec Parse(JObject p)
    {
        var mode = ParamReader.GetString(p, "mode").Trim().ToLowerInvariant();
        if (mode.Length == 0) mode = Interval;
        if (mode is not (Interval or Daily or Weekly)) throw new ArgumentException($"Unknown schedule type '{mode}'.");

        var every = TimeSpan.Zero;
        if (mode == Interval)
        {
            var value = ParamReader.GetDouble(p, "intervalValue", 5);
            var unit = ParamReader.GetString(p, "intervalUnit").Trim().ToLowerInvariant();
            if (unit.Length == 0) unit = "minutes";
            if (double.IsNaN(value) || value <= 0) throw new ArgumentException("'Every' must be a number above 0.");
            var seconds = unit switch
            {
                "seconds" => value, "minutes" => value * 60, "hours" => value * 3600, "days" => value * 86400,
                _ => throw new ArgumentException($"Unknown unit '{unit}' (seconds, minutes, hours or days)."),
            };
            if (seconds < MinInterval.TotalSeconds) throw new ArgumentException($"A schedule cannot run more often than every {MinInterval.TotalSeconds:0} seconds.");
            if (seconds > MaxInterval.TotalSeconds) throw new ArgumentException("A schedule cannot be longer than 366 days.");
            every = TimeSpan.FromSeconds(seconds);
        }

        var time = new TimeOnly(9, 0);
        var days = new HashSet<DayOfWeek>();
        if (mode != Interval)
        {
            var text = ParamReader.GetString(p, "time").Trim();
            if (text.Length > 0 && !TimeOnly.TryParseExact(text, ["H:mm", "HH:mm"], System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out time))
                throw new ArgumentException($"Time '{text}' is not a time of day. Write it as HH:mm, for example 09:30.");
            if (text.Length == 0) time = new TimeOnly(9, 0);
        }
        if (mode == Weekly)
        {
            var chosen = p["days"] is null or { Type: JTokenType.Null } ? ["mon", "tue", "wed", "thu", "fri"] : ParamReader.GetStringList(p, "days"); // unset = the default, Monday to Friday
            foreach (var d in chosen)
            {
                var i = Array.IndexOf(DayKeys, d.ToLowerInvariant());
                if (i < 0) throw new ArgumentException($"Unknown day '{d}'.");
                days.Add(i == 6 ? DayOfWeek.Sunday : (DayOfWeek)(i + 1));
            }
            if (days.Count == 0) throw new ArgumentException("Choose at least one day of the week.");
        }

        JToken? runInput = null;
        var raw = ParamReader.GetString(p, "runInput");
        if (raw.Trim().Length > 0)
        {
            try { runInput = JToken.Parse(raw); } catch (Newtonsoft.Json.JsonException) { runInput = raw; }
        }
        return new ScheduleSpec { Mode = mode, Every = every, TimeOfDay = time, Days = days, SkipIfRunning = ParamReader.GetBool(p, "skipIfRunning", true), RunInput = runInput };
    }

    /// <summary>The first moment strictly after <paramref name="after"/> when this schedule fires.</summary>
    public DateTimeOffset NextAfter(DateTimeOffset after, TimeZoneInfo zone)
    {
        if (Mode == Interval) return after + Every;
        var local = TimeZoneInfo.ConvertTime(after, zone);
        for (var offset = 0; offset <= 8; offset++)
        {
            var date = DateOnly.FromDateTime(local.DateTime).AddDays(offset);
            if (Mode == Weekly && !Days.Contains(date.DayOfWeek)) continue;
            var wall = date.ToDateTime(TimeOfDay);
            if (zone.IsInvalidTime(wall)) wall = wall.AddHours(1); // the clock skipped this time (daylight saving): fire right after the gap
            var candidate = new DateTimeOffset(wall, zone.GetUtcOffset(wall));
            if (candidate > after) return candidate;
        }
        throw new InvalidOperationException("Could not find the next run time.");
    }

    public string Describe()
    {
        var at = TimeOfDay.ToString("HH:mm");
        return Mode switch
        {
            Interval => "Every " + Human(Every),
            Daily => $"Every day at {at}",
            _ => "On " + string.Join(", ", DayKeys.Where((_, i) => Days.Contains(i == 6 ? DayOfWeek.Sunday : (DayOfWeek)(i + 1)))) + $" at {at}",
        };
    }

    private static string Human(TimeSpan t) =>
        t.TotalDays >= 1 && t.TotalDays % 1 == 0 ? Plural((int)t.TotalDays, "day")
        : t.TotalHours >= 1 && t.TotalHours % 1 == 0 ? Plural((int)t.TotalHours, "hour")
        : t.TotalMinutes >= 1 && t.TotalMinutes % 1 == 0 ? Plural((int)t.TotalMinutes, "minute")
        : Plural((int)Math.Round(t.TotalSeconds), "second");

    private static string Plural(int n, string unit) => n == 1 ? unit : $"{n} {unit}s";
}
