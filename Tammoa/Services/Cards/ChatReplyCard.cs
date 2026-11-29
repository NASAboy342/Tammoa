using Newtonsoft.Json.Linq;
using Tammoa.Enums;
using Tammoa.Helper;
using Tammoa.Models;

namespace Tammoa.Services.Cards;

/// <summary>Marks what the chat shows as the answer. <see cref="ChatService"/> reads <c>text</c> of the last Chat reply card that finished.</summary>
public class ChatReplyCard : ICardType
{
    public const string TypeId = "chat.reply";
    private readonly ITemplateEngine _templates;

    public ChatReplyCard(ITemplateEngine templates) => _templates = templates;

    public CardTypeInfo Info { get; } = new(
        TypeId, "Chat reply",
        "Sends its text to the chat as the answer. Use it at the end of a flow that starts with a Chat trigger. Output: { text }.",
        CardCategory.Action, "reply",
        [new CardParamInfo("text", "Reply", ParamKind.Textarea, DefaultValue: "{{input.text}}", Placeholder: "{{input.text}}",
            Help: "What the chat shows. {{input.text}} is the answer of an Ollama card before it.")])
    {
        Guide = new CardGuide(
            "The answer of a chat flow. Whatever this card's Reply says is what appears in the chat room.",
            "Receives the previous card's output; the Reply setting is a template that picks what to show, by default {{input.text}} (the answer of an AI model).",
            new JObject { ["text"] = "Phnom Penh." },
            [new GuideExample("Show the model's answer", "Connect an Ollama card to this card.", new JObject { ["text"] = "{{input.text}}" }, "{{input.text}}", "text",
                new JObject { ["text"] = "Phnom Penh.", ["model"] = "qwen3:14b" }, "The chat shows: Phnom Penh.")],
            ["Several Chat reply cards (for example after an IF) are fine: the one that finishes last is the answer.",
             "If a flow has no Chat reply card, the chat shows the `text` of the last card that finished."]),
    };

    public Task<CardResult> ExecuteAsync(CardExecutionContext context, CancellationToken ct)
    {
        var template = context.Params["text"] is { Type: not JTokenType.Null } ? ParamReader.GetString(context.Params, "text") : "{{input.text}}";
        var resolved = _templates.Resolve(new JValue(template), context.TemplateContext);
        var text = resolved.Type == JTokenType.String ? (string)resolved! : resolved.ToString(Newtonsoft.Json.Formatting.Indented);
        return Task.FromResult<CardResult>(new JObject { ["text"] = text });
    }
}
