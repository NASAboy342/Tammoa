using Tammoa.Models;

namespace Tammoa.Services;

/// <summary>The chat room of a flow that has a Chat trigger: each message starts a run of that trigger, the flow's Chat reply becomes the answer.</summary>
public interface IChatService
{
    /// <exception cref="KeyNotFoundException">No such flow (404).</exception>
    ChatState Get(string flowId);

    /// <summary>Saves the message and starts the flow; the reply is added when the run ends (watch the "chat-changed" event).</summary>
    /// <exception cref="KeyNotFoundException">No such flow (404).</exception>
    /// <exception cref="ArgumentException">Empty or too long message, or the flow has no Chat trigger (400).</exception>
    /// <exception cref="InvalidOperationException">The flow is still answering the previous message (409).</exception>
    SendChatResult Send(string flowId, string? text);

    /// <summary>Stops the run that is answering; the chat then shows "Stopped". Does nothing when nothing is pending.</summary>
    void Cancel(string flowId);

    /// <summary>Deletes the whole conversation.</summary>
    /// <exception cref="InvalidOperationException">The flow is still answering (409).</exception>
    void Clear(string flowId);
}
