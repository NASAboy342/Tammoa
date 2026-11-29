using Newtonsoft.Json.Linq;
using Tammoa.Services;
using Tammoa.Services.Cards;
using Tammoa.Models;

namespace Tammoa.Test.Services.Cards;

public class TriggerCardsTest
{
    private sealed class FixedTime(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private static CardExecutionContext Ctx(JObject p, JToken? runInput = null) => new(p, null, runInput);

    [Test]
    public async Task Schedule_OutputsWhenItFired_AndTheRunInput()
    {
        var card = new ScheduleTriggerCard(new FixedTime(new DateTimeOffset(2026, 1, 5, 9, 0, 0, TimeSpan.Zero)));
        var o = (JObject)(await card.ExecuteAsync(Ctx(new JObject(), "hello"), default)).Output;
        Assert.That((string)o["firedAt"]!, Does.StartWith("2026-01-05T09:00:00"));
        Assert.That((string)o["input"]!, Is.EqualTo("hello"));
        Assert.That(o["date"], Is.Not.Null);
        Assert.That(o["weekday"], Is.Not.Null);
    }

    [Test]
    public async Task Chat_FromTheChatPage_GivesMessageHistoryAndReadyText()
    {
        var run = new JObject { ["message"] = "And Laos?", ["history"] = new JArray(new JObject { ["role"] = "user", ["text"] = "Capital of Cambodia?" }, new JObject { ["role"] = "assistant", ["text"] = "Phnom Penh." }) };
        var o = (JObject)(await new ChatTriggerCard().ExecuteAsync(Ctx(new JObject(), run), default)).Output;
        Assert.That((string)o["message"]!, Is.EqualTo("And Laos?"));
        Assert.That(((JArray)o["history"]!).Count, Is.EqualTo(2));
        Assert.That((string)o["historyText"]!, Is.EqualTo("User: Capital of Cambodia?\nAssistant: Phnom Penh."));
    }

    [Test]
    public async Task Chat_ATestRunFromTheEditor_UsesTheRunInputAsTheMessage()
    {
        var o = (JObject)(await new ChatTriggerCard().ExecuteAsync(Ctx(new JObject(), "just testing"), default)).Output;
        Assert.That((string)o["message"]!, Is.EqualTo("just testing"));
        Assert.That((JArray)o["history"]!, Is.Empty);
        var none = (JObject)(await new ChatTriggerCard().ExecuteAsync(Ctx(new JObject()), default)).Output;
        Assert.That((string)none["message"]!, Is.EqualTo(""));
    }

    [Test]
    public void Chat_BadHistoryLimit_IsAConfigError() =>
        Assert.ThrowsAsync<ArgumentException>(() => new ChatTriggerCard().ExecuteAsync(Ctx(new JObject { ["historyLimit"] = 9999 }), default));

    [Test]
    public async Task Reply_DefaultsToTheInputText_AndResolvesTemplates()
    {
        var card = new ChatReplyCard(new TemplateEngine());
        var input = new JObject { ["text"] = "Phnom Penh.", ["model"] = "m" };
        var plain = (JObject)(await card.ExecuteAsync(new CardExecutionContext(new JObject(), input, null), default)).Output;
        Assert.That((string)plain["text"]!, Is.EqualTo("Phnom Penh."));
        var custom = (JObject)(await card.ExecuteAsync(new CardExecutionContext(new JObject { ["text"] = "Answer: {{input.text}} ({{input.model}})" }, input, null), default)).Output;
        Assert.That((string)custom["text"]!, Is.EqualTo("Answer: Phnom Penh. (m)"));
    }
}
