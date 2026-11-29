using System.Net;
using System.Text;
using Newtonsoft.Json.Linq;
using Tammoa.Models;

namespace Tammoa.Services;

public class GeminiClient : IGeminiClient
{
    private const string KeyHeader = "x-goog-api-key";
    private readonly HttpClient _http;

    public GeminiClient(HttpClient http) => _http = http;

    public async Task<IReadOnlyList<string>> ListModelsAsync(Connection c, CancellationToken ct)
    {
        RequireKey(c);
        var names = new List<string>();
        string? page = null;
        for (var i = 0; i < 5; i++) // a few pages are plenty (about 50 models exist)
        {
            var json = await SendAsync(c, HttpMethod.Get, $"/v1beta/models?pageSize=1000{(page is null ? "" : "&pageToken=" + Uri.EscapeDataString(page))}", null, TimeSpan.FromSeconds(20), ct);
            foreach (var m in json["models"] as JArray ?? new JArray())
            {
                var methods = (m["supportedGenerationMethods"] as JArray)?.Select(x => (string?)x).ToList();
                var name = (string?)m["name"];
                if (!string.IsNullOrEmpty(name) && (methods is null || methods.Contains("generateContent"))) names.Add(name.StartsWith("models/") ? name[7..] : name);
            }
            page = (string?)json["nextPageToken"];
            if (string.IsNullOrEmpty(page)) break;
        }
        return names.Distinct().OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public async Task<OllamaChatResult> ChatAsync(Connection c, GeminiChatRequest r, TimeSpan timeout, CancellationToken ct, Action<string, string>? onDelta = null)
    {
        RequireKey(c);
        var model = r.Model.StartsWith("models/") ? r.Model[7..] : r.Model;
        if (model.Length == 0 || model.Contains('/') || model.Contains('?')) throw new InvalidOperationException($"'{r.Model}' is not a model name.");

        var body = new JObject { ["contents"] = new JArray(new JObject { ["role"] = "user", ["parts"] = new JArray(new JObject { ["text"] = r.Prompt }) }) };
        if (!string.IsNullOrWhiteSpace(r.System)) body["systemInstruction"] = new JObject { ["parts"] = new JArray(new JObject { ["text"] = r.System }) };
        var config = new JObject();
        if (r.Temperature is { } t) config["temperature"] = t;
        if (r.MaxTokens is { } n) config["maxOutputTokens"] = n;
        if (r.JsonMode) config["responseMimeType"] = "application/json";
        if (r.Think == true) config["thinkingConfig"] = new JObject { ["includeThoughts"] = true };
        else if (r.Think == false) config["thinkingConfig"] = new JObject { ["thinkingBudget"] = 0 };
        if (config.HasValues) body["generationConfig"] = config;

        using var request = new HttpRequestMessage(HttpMethod.Post, $"{c.BaseUrl.TrimEnd('/')}/v1beta/models/{Uri.EscapeDataString(model)}:streamGenerateContent?alt=sse");
        request.Headers.Add(KeyHeader, c.ApiKey);
        request.Content = new StringContent(body.ToString(Newtonsoft.Json.Formatting.None), Encoding.UTF8, "application/json");

        using var silence = new CancellationTokenSource(timeout);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, silence.Token);
        var text = new StringBuilder();
        var thinking = new StringBuilder();
        string? finish = null, blocked = null, servedModel = null;
        int? promptTokens = null, responseTokens = null;
        var started = DateTimeOffset.UtcNow;
        var sawData = false;
        try
        {
            using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, linked.Token);
            if (!response.IsSuccessStatusCode) throw new InvalidOperationException(ErrorMessage(response.StatusCode, ErrorText(await response.Content.ReadAsStringAsync(linked.Token))));
            await using var stream = await response.Content.ReadAsStreamAsync(linked.Token);
            using var reader = new StreamReader(stream, Encoding.UTF8);
            while (await reader.ReadLineAsync(linked.Token) is { } line)
            {
                silence.CancelAfter(timeout);
                if (!line.StartsWith("data:")) continue;
                var payload = line[5..].Trim();
                if (payload.Length == 0 || payload == "[DONE]") continue;
                JObject piece;
                try { piece = JObject.Parse(payload); }
                catch (Newtonsoft.Json.JsonReaderException) { throw new InvalidOperationException($"{c.BaseUrl} answered, but it does not look like the Gemini API."); }
                if (piece["error"] is JObject err) throw new InvalidOperationException($"Gemini: {(string?)err["message"] ?? "error"}");
                sawData = true;
                servedModel ??= (string?)piece["modelVersion"];
                blocked ??= (string?)piece["promptFeedback"]?["blockReason"];
                if (piece["candidates"] is JArray { Count: > 0 } cands)
                {
                    var cand = cands[0];
                    foreach (var part in cand["content"]?["parts"] as JArray ?? new JArray())
                    {
                        var s = (string?)part["text"];
                        if (s is null) continue;
                        if ((bool?)part["thought"] == true) thinking.Append(s); else text.Append(s);
                    }
                    finish = (string?)cand["finishReason"] ?? finish;
                    onDelta?.Invoke(thinking.ToString(), text.ToString());
                }
                if (piece["usageMetadata"] is JObject u)
                {
                    promptTokens = (int?)u["promptTokenCount"] ?? promptTokens;
                    responseTokens = (int?)u["candidatesTokenCount"] ?? responseTokens;
                }
            }
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new InvalidOperationException($"Gemini was silent for {timeout.TotalSeconds:0.##} s.");
        }
        catch (HttpRequestException ex)
        {
            throw new InvalidOperationException($"Could not reach {c.BaseUrl}: {ex.Message}");
        }

        if (blocked is not null) throw new InvalidOperationException($"Gemini refused the prompt ({blocked}).");
        if (text.Length == 0 && finish is "SAFETY" or "RECITATION" or "PROHIBITED_CONTENT" or "BLOCKLIST") throw new InvalidOperationException($"Gemini stopped without an answer ({finish}).");
        if (!sawData) throw new InvalidOperationException("Gemini sent no answer.");
        return new OllamaChatResult(text.ToString(), thinking.Length == 0 ? null : thinking.ToString(), servedModel ?? model, true, finish?.ToLowerInvariant(), promptTokens, responseTokens,
            Math.Round((DateTimeOffset.UtcNow - started).TotalMilliseconds, 1));
    }

    private static void RequireKey(Connection c)
    {
        if (string.IsNullOrEmpty(c.ApiKey)) throw new InvalidOperationException("This connection has no API key. Create one in Google AI Studio (aistudio.google.com/apikey) and add it to the connection.");
    }

    private static string ErrorMessage(HttpStatusCode status, string detail) => status switch
    {
        HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => $"Google refused the request ({(int)status}). Check the API key of this connection" + (detail.Length > 0 ? $": {detail}" : "."),
        HttpStatusCode.BadRequest when detail.Contains("API key", StringComparison.OrdinalIgnoreCase) => "Google says the API key is not valid. Check the key of this connection.",
        HttpStatusCode.NotFound => $"Gemini: model not found or not available to this key" + (detail.Length > 0 ? $" ({detail})" : "."),
        HttpStatusCode.TooManyRequests => "Gemini: quota or rate limit reached" + (detail.Length > 0 ? $" ({detail})" : ". Wait a moment or check the plan of your key."),
        _ => $"Gemini answered {(int)status}" + (detail.Length > 0 ? $": {detail}" : "."),
    };

    private async Task<JObject> SendAsync(Connection c, HttpMethod method, string path, JObject? body, TimeSpan timeout, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(method, c.BaseUrl.TrimEnd('/') + path);
        request.Headers.Add(KeyHeader, c.ApiKey);
        if (body is not null) request.Content = new StringContent(body.ToString(Newtonsoft.Json.Formatting.None), Encoding.UTF8, "application/json");
        using var timeoutCts = new CancellationTokenSource(timeout);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, timeoutCts.Token);
        try
        {
            using var response = await _http.SendAsync(request, linked.Token);
            var text = await response.Content.ReadAsStringAsync(linked.Token);
            if (response.IsSuccessStatusCode)
            {
                try { return JObject.Parse(text); }
                catch (Newtonsoft.Json.JsonReaderException) { throw new InvalidOperationException($"{c.BaseUrl} answered, but it does not look like the Gemini API."); }
            }
            throw new InvalidOperationException(ErrorMessage(response.StatusCode, ErrorText(text)));
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new InvalidOperationException($"{c.BaseUrl} did not answer within {timeout.TotalSeconds:0} s.");
        }
        catch (HttpRequestException ex)
        {
            throw new InvalidOperationException($"Could not reach {c.BaseUrl}: {ex.Message}");
        }
    }

    private static string ErrorText(string body)
    {
        try { return (string?)JObject.Parse(body)["error"]?["message"] ?? ""; }
        catch (Newtonsoft.Json.JsonReaderException) { return body.Trim().Length > 200 ? body.Trim()[..200] : body.Trim(); }
    }
}
