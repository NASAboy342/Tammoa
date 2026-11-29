using Tammoa.Models;

namespace Tammoa.Services;

/// <summary>One call to Google AI Studio's Gemini API. Uses the same result shape as the Ollama client (text, thinking, token counts).</summary>
public record GeminiChatRequest(string Model, string? System, string Prompt, double? Temperature, int? MaxTokens, bool JsonMode, bool? Think);

/// <summary>Talks to the Gemini API (Google AI Studio). The connection's key is sent in the `x-goog-api-key` header, never in the URL.</summary>
public interface IGeminiClient
{
    /// <summary>The models that can generate text (names without the `models/` prefix), sorted.</summary>
    /// <exception cref="InvalidOperationException">Unreachable, bad key or an error from the service (with a readable reason).</exception>
    Task<IReadOnlyList<string>> ListModelsAsync(Connection connection, CancellationToken ct);

    /// <summary>One chat turn, STREAMED: <paramref name="onDelta"/> receives the thinking and the answer written so far.
    /// <paramref name="timeout"/> is how long the model may stay SILENT (it restarts with every piece).</summary>
    /// <exception cref="InvalidOperationException">As above, an unknown model, a blocked answer, or silence for longer than the timeout.</exception>
    Task<OllamaChatResult> ChatAsync(Connection connection, GeminiChatRequest request, TimeSpan timeout, CancellationToken ct, Action<string, string>? onDelta = null);
}
