using Newtonsoft.Json.Linq;
using Tammoa.Enums;
using Tammoa.Helper;
using Tammoa.Models;

namespace Tammoa.Services.Cards;

/// <summary>Turns the flow into a chat room: the flow's Chat page sends each message here. A <c>chat.reply</c> card marks what is shown as the answer.</summary>
public class ChatTriggerCard : ICardType
{
    public const string TypeId = "trigger.chat";
    public const int DefaultHistoryLimit = 20;
    public const int MaxHistoryLimit = 200;

    public CardTypeInfo Info { get; } = new(
        TypeId, "Chat trigger",
        "Makes the flow a chat: the flow gets a Chat page where each message you send starts a run, and the answer of the Chat reply card is shown as the reply. Output: { message, history, historyText }.",
        CardCategory.Trigger, "message-circle",
        [new CardParamInfo("historyLimit", "Messages remembered", ParamKind.Number, DefaultValue: DefaultHistoryLimit,
            Help: "How many earlier messages (yours and the replies) are handed to the flow with each new message. 0 = none: every message starts fresh.")])
    {
        Guide = new CardGuide(
            "Build a chat with your own agent: this trigger receives what you type in the flow's Chat page, the cards after it decide how to answer (an AI model, scripts, conditions, loops...), and a Chat reply card sends the answer back to the chat.",
            "A trigger takes no input from another card. It receives the message and the earlier conversation from the Chat page. Pressing Run in the editor tests it too: the Run input is used as the message, with no history.",
            new JObject
            {
                ["message"] = "What is the capital of Cambodia?",
                ["history"] = new JArray(new JObject { ["role"] = "user", ["text"] = "Hi" }, new JObject { ["role"] = "assistant", ["text"] = "Hello! How can I help?" }),
                ["historyText"] = "User: Hi\nAssistant: Hello! How can I help?",
            },
            [
                new GuideExample("Ask a model", "Chat trigger -> Ollama -> Chat reply. In the Ollama card use this prompt:",
                    Code: "{{input.historyText}}\nUser: {{input.message}}\nAssistant:", Language: "text",
                    SampleInput: new JObject { ["message"] = "What is the capital of Cambodia?", ["historyText"] = "User: Hi\nAssistant: Hello! How can I help?" },
                    Result: "The model sees the earlier conversation and the new message. Connect the Ollama card to a Chat reply card (text {{input.text}}) to show the answer in the chat."),
            ],
            ["Put the answer in a Chat reply card, otherwise the chat shows the `text` of the last card that finished.",
             "`{{input.message}}` is the new message; `{{input.history}}` is a list of { role, text } (role is user or assistant); `{{input.historyText}}` is the same as ready-to-use text for a prompt. Both are also in `{{run.input}}` for cards far down the flow.",
             "A flow can have one Chat trigger. It can also have a Manual or Schedule trigger: each starts only its own branch."]),
    };

    public Task<CardResult> ExecuteAsync(CardExecutionContext context, CancellationToken ct)
    {
        if (context.Params["historyLimit"] is { Type: not JTokenType.Null } && (ParamReader.GetInt(context.Params, "historyLimit", -1) is < 0 or > MaxHistoryLimit))
            throw new ArgumentException($"'Messages remembered' must be from 0 to {MaxHistoryLimit}.");

        string message;
        JArray history;
        if (context.RunInput is JObject o && o["message"] is { } m)
        {
            message = m.Type == JTokenType.String ? (string)m! : m.ToString(Newtonsoft.Json.Formatting.None);
            history = o["history"] as JArray ?? new JArray();
        }
        else
        {
            // a manual test run from the editor: the run input is the message
            message = context.RunInput is null || context.RunInput.Type == JTokenType.Null ? ""
                : context.RunInput.Type == JTokenType.String ? (string)context.RunInput! : context.RunInput.ToString(Newtonsoft.Json.Formatting.None);
            history = new JArray();
        }
        return Task.FromResult<CardResult>(new JObject { ["message"] = message, ["history"] = history, ["historyText"] = HistoryText(history) });
    }

    public static string HistoryText(JArray history) =>
        string.Join("\n", history.OfType<JObject>().Select(h => $"{(string?)h["role"] switch { "user" => "User", "assistant" => "Assistant", var r => r ?? "?" }}: {(string?)h["text"]}"));
}
