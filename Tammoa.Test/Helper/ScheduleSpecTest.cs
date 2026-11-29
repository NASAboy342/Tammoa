using Newtonsoft.Json.Linq;
using Tammoa.Helper;

namespace Tammoa.Test.Helper;

public class ScheduleSpecTest
{
    private static readonly TimeZoneInfo Utc = TimeZoneInfo.Utc;
    private static DateTimeOffset At(int y, int mo, int d, int h, int mi, int s = 0) => new(y, mo, d, h, mi, s, TimeSpan.Zero);
    private static ScheduleSpec P(string json) => ScheduleSpec.Parse(JObject.Parse(json));

    [Test]
    public void NoSettings_AreTheDefaults_EveryFiveMinutes()
    {
        var s = P("{}");
        Assert.That(s.Mode, Is.EqualTo("interval"));
        Assert.That(s.NextAfter(At(2026, 1, 5, 12, 0), Utc), Is.EqualTo(At(2026, 1, 5, 12, 5)));
        Assert.That(s.SkipIfRunning, Is.True);
        Assert.That(s.Describe(), Is.EqualTo("Every 5 minutes"));
    }

    [TestCase("{\"intervalValue\":1,\"intervalUnit\":\"hours\"}", "Every hour", 3600)]
    [TestCase("{\"intervalValue\":\"30\",\"intervalUnit\":\"seconds\"}", "Every 30 seconds", 30)]
    [TestCase("{\"intervalValue\":2,\"intervalUnit\":\"days\"}", "Every 2 days", 172800)]
    public void Interval_UnitsAndTolerantNumbers(string json, string text, int seconds)
    {
        var s = P(json);
        Assert.That(s.Describe(), Is.EqualTo(text));
        Assert.That(s.Every.TotalSeconds, Is.EqualTo(seconds));
    }

    [TestCase("{\"intervalValue\":5,\"intervalUnit\":\"seconds\"}", "10 seconds")]
    [TestCase("{\"intervalValue\":0}", "above 0")]
    [TestCase("{\"intervalValue\":2,\"intervalUnit\":\"years\"}", "Unknown unit")]
    [TestCase("{\"mode\":\"yearly\"}", "Unknown schedule")]
    [TestCase("{\"mode\":\"daily\",\"time\":\"25:99\"}", "HH:mm")]
    [TestCase("{\"mode\":\"weekly\",\"days\":[]}", "at least one day")]
    [TestCase("{\"mode\":\"weekly\",\"days\":[\"funday\"]}", "Unknown day")]
    public void BadSettings_AreRefusedWithAReason(string json, string reason) =>
        Assert.That(Assert.Throws<ArgumentException>(() => P(json))!.Message, Does.Contain(reason));

    [Test]
    public void Daily_FiresToday_WhenTheTimeIsStillAhead_ElseTomorrow()
    {
        var s = P("{\"mode\":\"daily\",\"time\":\"09:30\"}");
        Assert.That(s.NextAfter(At(2026, 1, 5, 8, 0), Utc), Is.EqualTo(At(2026, 1, 5, 9, 30)));
        Assert.That(s.NextAfter(At(2026, 1, 5, 9, 30), Utc), Is.EqualTo(At(2026, 1, 6, 9, 30)), "strictly after: at the exact time the next one is tomorrow");
        Assert.That(s.Describe(), Is.EqualTo("Every day at 09:30"));
    }

    [Test]
    public void Weekly_SkipsOtherDays_AndWrapsTheWeek()
    {
        var s = P("{\"mode\":\"weekly\",\"time\":\"08:00\",\"days\":[\"mon\",\"fri\",\"sun\"]}");
        Assert.That(s.NextAfter(At(2026, 1, 5, 9, 0), Utc), Is.EqualTo(At(2026, 1, 9, 8, 0)), "Monday 9:00 -> Friday");
        Assert.That(s.NextAfter(At(2026, 1, 9, 9, 0), Utc), Is.EqualTo(At(2026, 1, 11, 8, 0)), "Friday -> Sunday");
        Assert.That(s.NextAfter(At(2026, 1, 11, 9, 0), Utc), Is.EqualTo(At(2026, 1, 12, 8, 0)), "Sunday -> Monday");
        Assert.That(s.Describe(), Is.EqualTo("On mon, fri, sun at 08:00"));
    }

    [Test]
    public void WeeklyWithoutDays_MeansWeekdays()
    {
        var s = P("{\"mode\":\"weekly\"}");
        Assert.That(s.NextAfter(At(2026, 1, 9, 10, 0), Utc), Is.EqualTo(At(2026, 1, 12, 9, 0)), "Friday after 09:00 -> Monday");
    }

    [Test]
    public void TimesOfDay_FollowTheGivenTimeZone()
    {
        var zone = TimeZoneInfo.CreateCustomTimeZone("t", TimeSpan.FromHours(7), "t", "t");
        var s = P("{\"mode\":\"daily\",\"time\":\"09:00\"}");
        Assert.That(s.NextAfter(At(2026, 1, 5, 0, 0), zone), Is.EqualTo(At(2026, 1, 5, 2, 0)), "09:00 in UTC+7 is 02:00 UTC");
    }

    [Test]
    public void RunInput_IsJsonWhenItParses_ElseText()
    {
        Assert.That(P("{\"runInput\":\"{\\\"a\\\":1}\"}").RunInput!["a"]!.Value<int>(), Is.EqualTo(1));
        Assert.That((string?)P("{\"runInput\":\"check the news\"}").RunInput, Is.EqualTo("check the news"));
        Assert.That(P("{\"runInput\":\"  \"}").RunInput, Is.Null);
    }
}
