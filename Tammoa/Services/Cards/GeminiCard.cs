using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Tammoa.Enums;
using Tammoa.Helper;
using Tammoa.Models;

namespace Tammoa.Services.Cards;

/// <summary>One chat turn with a Gemini model through Google AI Studio, streamed and shown live. Tools are not built for Gemini yet (<c>TODO(gemini tools)</c>: the tool loop is written for Ollama).</summary>
public class GeminiCard : ICardType
{
    public const string TypeId = "ai.gemini";
    private readonly ITemplateEngine _templates;
    private readonly IConnectionService _connections;
    private readonly IGeminiClient _gemini;

    public GeminiCard(ITemplateEngine templates, IConnectionService connections, IGeminiClient gemini)
    {
        _templates = templates;
        _connections = connections;
        _gemini = gemini;
    }

    public CardTypeInfo Info { get; } = new(
        TypeId, "Gemini",
        "Asks a Google Gemini model (Google AI Studio) and shows its answer live while it writes. Output: { text, thinking?, model, promptTokens, responseTokens, json? }.",
        CardCategory.Ai, "bot",
        [
            new CardParamInfo("connection", "Connection", ParamKind.Connection, Required: true, Provider: ConnectionProvider.Gemini, Help: "Create a Google AI Studio connection under Connections (it needs an API key)."),
            new CardParamInfo("model", "Model", ParamKind.Select, Required: true, OptionsSource: "gemini.models", OptionsDependsOn: "connection", Help: "Models your key can use."),
            new CardParamInfo("prompt", "Prompt", ParamKind.Code, Required: true, CodeLanguage: "text", Placeholder: "Summarise: {{input.stdout}}", Help: "Templates work: {{input.…}}, {{run.input}}."),
            new CardParamInfo("system", "System prompt (optional)", ParamKind.Code, CodeLanguage: "text"),
            new CardParamInfo("temperature", "Temperature (optional)", ParamKind.Number, Help: "0 to 2. Empty = the model's default."),
            new CardParamInfo("maxTokens", "Max output tokens (optional)", ParamKind.Number, Help: "Empty = the model's limit."),
            new CardParamInfo("jsonMode", "Answer as JSON", ParamKind.Bool, DefaultValue: false, Help: "Asks the model for valid JSON; it is also returned as { json }."),
            new CardParamInfo("think", "Reasoning (think)", ParamKind.Select, DefaultValue: "auto",
                Options: [new("auto", "Auto (model default)"), new("on", "On (show the thoughts)"), new("off", "Off")], Help: "For Gemini 2.5 and newer. Off is faster and cheaper; some models (for example 2.5 Pro) cannot switch it off."),
            new CardParamInfo("timeoutSeconds", "Stop if silent for (seconds)", ParamKind.Number, DefaultValue: 120, Help: "1 to 1800. The card stops when the model sends nothing for this long."),
        ])
    {
        Guide = new CardGuide(
            "Asks a Google Gemini model a question and gives you its answer. Create a Google AI Studio connection (an API key from aistudio.google.com/apikey), choose a model, write a prompt.",
            "Receives the previous card's output as input. Put {{input.field}} in the prompt to include it; {{run.input}} is the Run input. In a chat flow use {{input.historyText}} and {{input.message}}.",
            new JObject { ["text"] = "Two files were found.", ["model"] = "gemini-2.5-flash", ["done"] = true, ["doneReason"] = "stop", ["promptTokens"] = 23, ["responseTokens"] = 5, ["totalDurationMs"] = 900.5 },
            [
                new GuideExample("Summarise the previous card's output", "The prompt can mix instructions and data.",
                    new JObject { ["prompt"] = "Summarise this in two sentences:\n{{input.stdout}}", ["think"] = "off" }, "Summarise this in two sentences:\n{{input.stdout}}", "text",
                    new JObject { ["stdout"] = "a.txt\nb.txt\n" }, "The answer is in {{input.text}} for the next card."),
                new GuideExample("Get structured data back", "Switch on \"Answer as JSON\" and describe the shape you want.",
                    new JObject { ["prompt"] = "Return JSON like {\"sentiment\": \"positive\" or \"negative\"} for this review:\n{{run.input}}", ["jsonMode"] = true, ["temperature"] = 0, ["think"] = "off" },
                    "Return JSON like {\"sentiment\": \"positive\" or \"negative\"} for this review:\n{{run.input}}", "text", RunInput: "Great product, fast delivery",
                    Result: "The answer is also parsed: the next card reads {{input.json.sentiment}}."),
                new GuideExample("A chat agent", "Chat trigger -> Gemini -> Chat reply. Prompt:",
                    new JObject { ["system"] = "You are a friendly assistant.", ["prompt"] = "{{input.historyText}}\nUser: {{input.message}}\nAssistant:", ["think"] = "off" },
                    "{{input.historyText}}\nUser: {{input.message}}\nAssistant:", "text", new JObject { ["message"] = "Hi", ["historyText"] = "" },
                    Result: "Connect it to a Chat reply card (text {{input.text}}) to answer in the chat."),
            ],
            ["Output fields: text (the answer), json (JSON mode), thinking (when Reasoning is On), model, promptTokens, responseTokens, totalDurationMs.",
             "The API key stays on this computer and is sent to Google only with your requests. Free-tier keys have rate limits: a 429 error says so.",
             "Prompts you send to Google AI Studio leave this computer, unlike Ollama on your own machine.",
             "Tools (read file, run script...) are not available for Gemini yet; use the Ollama card for that."]),
    };

    public async Task<CardResult> ExecuteAsync(CardExecutionContext context, CancellationToken ct)
    {
        var ctx = context.TemplateContext;
        var connectionId = ParamReader.GetString(context.Params, "connection").Trim();
        if (connectionId.Length == 0) throw new ArgumentException("Choose a connection.");
        Connection connection;
        try { connection = _connections.GetForUse(connectionId); }
        catch (KeyNotFoundException) { throw new ArgumentException("The connection of this card no longer exists. Choose another."); }
        if (connection.Provider != ConnectionProvider.Gemini) throw new ArgumentException($"'{connection.Name}' is not a Google AI Studio connection.");

        var model = ParamReader.GetString(context.Params, "model").Trim();
        if (model.Length == 0) throw new ArgumentException("Choose a model.");
        var prompt = _templates.Render(ParamReader.GetString(context.Params, "prompt"), ctx);
        if (prompt.Trim().Length == 0) throw new ArgumentException("The prompt is empty.");
        var systemText = ParamReader.GetString(context.Params, "system");
        var system = systemText.Trim().Length > 0 ? _templates.Render(systemText, ctx) : null;

        var temperature = ParamReader.GetOptionalDouble(context.Params, "temperature");
        if (temperature is < 0 or > 2) throw new ArgumentException("Temperature must be between 0 and 2.");
        var maxTokens = ParamReader.GetOptionalDouble(context.Params, "maxTokens");
        if (maxTokens is < 1 or > 1_000_000) throw new ArgumentException("Max tokens must be at least 1.");
        var seconds = ParamReader.GetInt(context.Params, "timeoutSeconds", 120);
        if (seconds < 1 || seconds > 1800) throw new ArgumentException("Timeout must be between 1 and 1800 seconds.");
        var jsonMode = ParamReader.GetBool(context.Params, "jsonMode", false);
        bool? think = ParamReader.GetString(context.Params, "think") switch { "on" => true, "off" => false, "" or "auto" => null, var other => throw new ArgumentException($"Unknown think setting '{other}'.") };

        var result = await _gemini.ChatAsync(connection,
            new GeminiChatRequest(model, system, prompt, temperature, maxTokens is { } m ? (int)m : null, jsonMode, think),
            TimeSpan.FromSeconds(seconds), ct,
            (thinkingSoFar, textSoFar) =>
            {
                var live = new JObject { ["text"] = textSoFar };
                if (thinkingSoFar.Length > 0) live["thinking"] = thinkingSoFar;
                context.Progress?.Invoke(live);
            });

        var output = new JObject { ["text"] = result.Text, ["model"] = result.Model, ["done"] = result.Done };
        if (result.Thinking is not null) output["thinking"] = result.Thinking;
        if (result.DoneReason is not null) output["doneReason"] = result.DoneReason;
        if (result.PromptTokens is { } pt) output["promptTokens"] = pt;
        if (result.ResponseTokens is { } rt) output["responseTokens"] = rt;
        if (result.TotalDurationMs is { } ms) output["totalDurationMs"] = ms;
        if (jsonMode)
        {
            try { output["json"] = JToken.Parse(result.Text); }
            catch (JsonReaderException) { throw new InvalidOperationException("The model did not return valid JSON. Try again or lower the temperature."); }
        }
        return output;
    }
}
