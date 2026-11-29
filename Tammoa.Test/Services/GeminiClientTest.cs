using System.Net;
using Newtonsoft.Json.Linq;
using Tammoa.Enums;
using Tammoa.Models;
using Tammoa.Services;

namespace Tammoa.Test.Services;

public class GeminiClientTest
{
    private static Connection Conn(string? key = "SECRET-KEY") =>
        new("g1", "Google", ConnectionProvider.Gemini, "https://gemini.test/", key, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow);

    private static StubHandler Sse(params object[] chunks) =>
        new((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(string.Concat(chunks.Select(c => "data: " + JObject.FromObject(c).ToString(Newtonsoft.Json.Formatting.None) + "\r\n\r\n")), System.Text.Encoding.UTF8, "text/event-stream"),
        }));

    private static object Chunk(string text, bool thought = false, string? finish = null, object? usage = null) =>
        new { candidates = new[] { new { content = new { role = "model", parts = new[] { new { text, thought = thought ? (bool?)true : null } } }, finishReason = finish } }, usageMetadata = usage, modelVersion = "gemini-2.5-flash" };

    [Test]
    public async Task Models_AreFilteredToTextGeneration_StripTheModelsPrefix_AreSorted_AndTheKeyGoesInAHeaderNotTheUrl()
    {
        var stub = StubHandler.Json("""{"models":[{"name":"models/zz-gemini-2.5-pro","supportedGenerationMethods":["generateContent"]},{"name":"models/embedding-001","supportedGenerationMethods":["embedContent"]},{"name":"models/gemini-2.5-flash","supportedGenerationMethods":["generateContent","countTokens"]}]}""");
        var models = await new GeminiClient(new HttpClient(stub)).ListModelsAsync(Conn(), default);
        Assert.That(models, Is.EqualTo(new[] { "gemini-2.5-flash", "zz-gemini-2.5-pro" }));
        Assert.That(stub.Seen[0].Request.Headers.GetValues("x-goog-api-key").Single(), Is.EqualTo("SECRET-KEY"));
        Assert.That(stub.Seen[0].Request.RequestUri!.ToString(), Does.Not.Contain("SECRET-KEY"));
        Assert.That(stub.Seen[0].Request.RequestUri!.AbsolutePath, Is.EqualTo("/v1beta/models"));
    }

    [Test]
    public async Task Models_FollowTheNextPage()
    {
        var calls = 0;
        var stub = new StubHandler((req, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(++calls == 1
                ? """{"models":[{"name":"models/a","supportedGenerationMethods":["generateContent"]}],"nextPageToken":"p2"}"""
                : """{"models":[{"name":"models/b","supportedGenerationMethods":["generateContent"]}]}"""),
        }));
        Assert.That(await new GeminiClient(new HttpClient(stub)).ListModelsAsync(Conn(), default), Is.EqualTo(new[] { "a", "b" }));
        Assert.That(stub.Seen[1].Request.RequestUri!.Query, Does.Contain("pageToken=p2"));
    }

    [Test]
    public void NoKey_IsRefusedBeforeAnyRequest_WithTheWayToGetOne()
    {
        var stub = StubHandler.Json("{}");
        var ex = Assert.ThrowsAsync<InvalidOperationException>(() => new GeminiClient(new HttpClient(stub)).ListModelsAsync(Conn(null), default))!;
        Assert.That(ex.Message, Does.Contain("aistudio.google.com"));
        Assert.That(stub.Seen, Is.Empty);
    }

    [Test]
    public async Task Chat_SendsPromptSystemAndSettings_StreamsThoughtsAndAnswer_AndReadsTheUsage()
    {
        var stub = Sse(Chunk("hm", thought: true), Chunk("Hel"), Chunk("lo", finish: "STOP", usage: new { promptTokenCount = 11, candidatesTokenCount = 4 }));
        var seen = new List<(string, string)>();
        var r = await new GeminiClient(new HttpClient(stub)).ChatAsync(Conn(), new GeminiChatRequest("models/gemini-2.5-flash", "be brief", "hi", 0.4, 50, true, true), TimeSpan.FromSeconds(30), default, (th, tx) => seen.Add((th, tx)));

        var req = stub.Seen[0].Request;
        Assert.That(req.RequestUri!.AbsolutePath, Is.EqualTo("/v1beta/models/gemini-2.5-flash:streamGenerateContent"));
        Assert.That(req.RequestUri.Query, Is.EqualTo("?alt=sse"));
        Assert.That(req.Headers.GetValues("x-goog-api-key").Single(), Is.EqualTo("SECRET-KEY"));
        var body = JObject.Parse(stub.Seen[0].Body);
        Assert.That((string?)body["contents"]![0]!["parts"]![0]!["text"], Is.EqualTo("hi"));
        Assert.That((string?)body["contents"]![0]!["role"], Is.EqualTo("user"));
        Assert.That((string?)body["systemInstruction"]!["parts"]![0]!["text"], Is.EqualTo("be brief"));
        Assert.That((double)body["generationConfig"]!["temperature"]!, Is.EqualTo(0.4));
        Assert.That((int)body["generationConfig"]!["maxOutputTokens"]!, Is.EqualTo(50));
        Assert.That((string?)body["generationConfig"]!["responseMimeType"], Is.EqualTo("application/json"));
        Assert.That((bool)body["generationConfig"]!["thinkingConfig"]!["includeThoughts"]!, Is.True);

        Assert.That(r.Text, Is.EqualTo("Hello"));
        Assert.That(r.Thinking, Is.EqualTo("hm"));
        Assert.That(r.Model, Is.EqualTo("gemini-2.5-flash"));
        Assert.That((r.DoneReason, r.PromptTokens, r.ResponseTokens), Is.EqualTo(("stop", 11, 4)));
        Assert.That(seen.Select(s => s.Item2), Is.EqualTo(new[] { "", "Hel", "Hello" }), "the growing answer is reported on every piece");
    }

    [Test]
    public async Task Chat_ThinkOff_SetsABudgetOfZero_AutoSendsNothing()
    {
        var off = Sse(Chunk("x", finish: "STOP"));
        await new GeminiClient(new HttpClient(off)).ChatAsync(Conn(), new GeminiChatRequest("m", null, "p", null, null, false, false), TimeSpan.FromSeconds(5), default);
        Assert.That((int)JObject.Parse(off.Seen[0].Body)["generationConfig"]!["thinkingConfig"]!["thinkingBudget"]!, Is.EqualTo(0));
        var auto = Sse(Chunk("x", finish: "STOP"));
        await new GeminiClient(new HttpClient(auto)).ChatAsync(Conn(), new GeminiChatRequest("m", null, "p", null, null, false, null), TimeSpan.FromSeconds(5), default);
        Assert.That(JObject.Parse(auto.Seen[0].Body)["generationConfig"], Is.Null);
        Assert.That(JObject.Parse(auto.Seen[0].Body)["systemInstruction"], Is.Null);
    }

    [TestCase(HttpStatusCode.BadRequest, """{"error":{"code":400,"message":"API key not valid. Please pass a valid API key."}}""", "API key is not valid")]
    [TestCase(HttpStatusCode.Forbidden, """{"error":{"message":"denied"}}""", "Check the API key")]
    [TestCase(HttpStatusCode.NotFound, """{"error":{"message":"models/zzz is not found"}}""", "model not found")]
    [TestCase(HttpStatusCode.TooManyRequests, """{"error":{"message":"Resource exhausted"}}""", "quota or rate limit")]
    [TestCase(HttpStatusCode.InternalServerError, "plain text", "500")]
    public void Errors_AreReadableAndNeverContainTheKey(HttpStatusCode status, string body, string expected)
    {
        var stub = StubHandler.Json(body, status);
        var ex = Assert.ThrowsAsync<InvalidOperationException>(() => new GeminiClient(new HttpClient(stub)).ChatAsync(Conn(), new GeminiChatRequest("m", null, "p", null, null, false, null), TimeSpan.FromSeconds(5), default))!;
        Assert.That(ex.Message, Does.Contain(expected));
        Assert.That(ex.Message, Does.Not.Contain("SECRET-KEY"));
    }

    [Test]
    public void ABlockedPrompt_AndASafetyStopWithoutText_AreExplained()
    {
        var blocked = new StubHandler((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("data: {\"promptFeedback\":{\"blockReason\":\"SAFETY\"}}\n\n") }));
        Assert.That(Assert.ThrowsAsync<InvalidOperationException>(() => new GeminiClient(new HttpClient(blocked)).ChatAsync(Conn(), new GeminiChatRequest("m", null, "p", null, null, false, null), TimeSpan.FromSeconds(5), default))!.Message, Does.Contain("refused the prompt (SAFETY)"));
        var stopped = Sse(new { candidates = new[] { new { finishReason = "SAFETY" } } });
        Assert.That(Assert.ThrowsAsync<InvalidOperationException>(() => new GeminiClient(new HttpClient(stopped)).ChatAsync(Conn(), new GeminiChatRequest("m", null, "p", null, null, false, null), TimeSpan.FromSeconds(5), default))!.Message, Does.Contain("without an answer (SAFETY)"));
    }

    [Test]
    public void AModelNameThatCouldChangeThePath_IsRefused() =>
        Assert.ThrowsAsync<InvalidOperationException>(() => new GeminiClient(new HttpClient(StubHandler.Json("{}"))).ChatAsync(Conn(), new GeminiChatRequest("../x?y", null, "p", null, null, false, null), TimeSpan.FromSeconds(5), default));

    [Test]
    public void ASilentServer_FailsWithTheSilenceMessage_ButCancellationIsNotRewritten()
    {
        var hang = new StubHandler(async (_, ct) => { await Task.Delay(Timeout.Infinite, ct); return new HttpResponseMessage(); });
        var ex = Assert.ThrowsAsync<InvalidOperationException>(() => new GeminiClient(new HttpClient(hang)).ChatAsync(Conn(), new GeminiChatRequest("m", null, "p", null, null, false, null), TimeSpan.FromMilliseconds(150), default))!;
        Assert.That(ex.Message, Does.Contain("silent"));
        using var cts = new CancellationTokenSource(100);
        Assert.CatchAsync<OperationCanceledException>(() => new GeminiClient(new HttpClient(hang)).ChatAsync(Conn(), new GeminiChatRequest("m", null, "p", null, null, false, null), TimeSpan.FromSeconds(30), cts.Token));
    }
}
