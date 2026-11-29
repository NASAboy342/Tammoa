using Newtonsoft.Json.Linq;
using NSubstitute;
using Tammoa.Enums;
using Tammoa.Models;
using Tammoa.Services;
using Tammoa.Services.Cards;

namespace Tammoa.Test.Services.Cards;

public class GeminiCardTest
{
    private IConnectionService _connections = null!;
    private IGeminiClient _client = null!;
    private GeminiCard _sut = null!;
    private static CardExecutionContext Ctx(object p, JToken? input = null, JToken? run = null) => new(JObject.Parse(JObject.FromObject(p).ToString()), input, run);
    private static Connection Conn(ConnectionProvider provider = ConnectionProvider.Gemini) => new("g1", "Google", provider, "https://x", "k", DateTimeOffset.UtcNow, DateTimeOffset.UtcNow);

    [SetUp]
    public void SetUp()
    {
        _connections = Substitute.For<IConnectionService>();
        _client = Substitute.For<IGeminiClient>();
        _connections.GetForUse("g1").Returns(Conn());
        _client.ChatAsync(default!, default!, default, default).ReturnsForAnyArgs(Task.FromResult(new OllamaChatResult("Hello", "thought", "gemini-2.5-flash", true, "stop", 5, 2, 120.5)));
        _sut = new GeminiCard(new TemplateEngine(), _connections, _client);
    }

    [Test]
    public async Task Run_RendersTemplates_SendsSettings_AndOutputsTheAnswerLikeTheOllamaCard()
    {
        var r = (await _sut.ExecuteAsync(Ctx(new { connection = "g1", model = "gemini-2.5-flash", prompt = "Hi {{input.name}} from {{run.input}}", system = "Be {{input.tone}}", temperature = "0.3", maxTokens = 100, think = "off", timeoutSeconds = 9 },
            JObject.Parse("{\"name\":\"Sok\",\"tone\":\"brief\"}"), "me"), default)).Output;
        await _client.Received(1).ChatAsync(Arg.Is<Connection>(c => c.Id == "g1"),
            Arg.Is<GeminiChatRequest>(q => q.Model == "gemini-2.5-flash" && q.Prompt == "Hi Sok from me" && q.System == "Be brief" && q.Temperature == 0.3 && q.MaxTokens == 100 && q.Think == false && !q.JsonMode),
            TimeSpan.FromSeconds(9), Arg.Any<CancellationToken>(), Arg.Any<Action<string, string>?>());
        Assert.That(((string?)r["text"], (string?)r["thinking"], (string?)r["model"], (int)r["promptTokens"]!), Is.EqualTo(("Hello", "thought", "gemini-2.5-flash", 5)));
    }

    [Test]
    public async Task JsonMode_ParsesTheAnswer_AndABadAnswerIsAWorkError()
    {
        _client.ChatAsync(default!, default!, default, default).ReturnsForAnyArgs(Task.FromResult(new OllamaChatResult("{\"ok\":true}", null, "m", true, "stop", null, null, null)));
        var r = (await _sut.ExecuteAsync(Ctx(new { connection = "g1", model = "m", prompt = "p", jsonMode = true }), default)).Output;
        Assert.That((bool)r["json"]!["ok"]!, Is.True);
        _client.ChatAsync(default!, default!, default, default).ReturnsForAnyArgs(Task.FromResult(new OllamaChatResult("not json", null, "m", true, "stop", null, null, null)));
        Assert.ThrowsAsync<InvalidOperationException>(() => _sut.ExecuteAsync(Ctx(new { connection = "g1", model = "m", prompt = "p", jsonMode = true }), default));
    }

    [Test]
    public async Task LiveProgress_CarriesTheGrowingTextAndThoughts()
    {
        var live = new List<JToken>();
        _client.ChatAsync(default!, default!, default, default, default).ReturnsForAnyArgs(c => { ((Action<string, string>)c[4])("hmm", "He"); return Task.FromResult(new OllamaChatResult("He", "hmm", "m", true, null, null, null, null)); });
        await _sut.ExecuteAsync(new CardExecutionContext(JObject.Parse("{\"connection\":\"g1\",\"model\":\"m\",\"prompt\":\"p\"}"), null, null, Progress: live.Add), default);
        Assert.That(((string?)live[0]["text"], (string?)live[0]["thinking"]), Is.EqualTo(("He", "hmm")));
    }

    [TestCase("{\"model\":\"m\",\"prompt\":\"p\"}", "connection")]
    [TestCase("{\"connection\":\"g1\",\"prompt\":\"p\"}", "model")]
    [TestCase("{\"connection\":\"g1\",\"model\":\"m\",\"prompt\":\" \"}", "prompt is empty")]
    [TestCase("{\"connection\":\"g1\",\"model\":\"m\",\"prompt\":\"p\",\"temperature\":5}", "Temperature")]
    [TestCase("{\"connection\":\"g1\",\"model\":\"m\",\"prompt\":\"p\",\"timeoutSeconds\":0}", "Timeout")]
    [TestCase("{\"connection\":\"g1\",\"model\":\"m\",\"prompt\":\"p\",\"think\":\"maybe\"}", "think")]
    public void BadSettings_AreConfigErrors(string json, string reason) =>
        Assert.That(Assert.ThrowsAsync<ArgumentException>(() => _sut.ExecuteAsync(new CardExecutionContext(JObject.Parse(json), null, null), default))!.Message, Does.Contain(reason));

    [Test]
    public void AnOllamaConnection_AndAMissingConnection_AreRefusedWithAReason()
    {
        _connections.GetForUse("o1").Returns(Conn(ConnectionProvider.Ollama));
        _connections.GetForUse("gone").Returns(_ => throw new KeyNotFoundException());
        Assert.That(Assert.ThrowsAsync<ArgumentException>(() => _sut.ExecuteAsync(Ctx(new { connection = "o1", model = "m", prompt = "p" }), default))!.Message, Does.Contain("not a Google AI Studio"));
        Assert.That(Assert.ThrowsAsync<ArgumentException>(() => _sut.ExecuteAsync(Ctx(new { connection = "gone", model = "m", prompt = "p" }), default))!.Message, Does.Contain("no longer exists"));
    }
}
