using Tammoa.Models;

namespace Tammoa.Repositories;

/// <summary>Persistence of chat conversations (one per flow). No rules here.</summary>
public interface IChatRepository
{
    /// <summary>The newest <paramref name="limit"/> messages of a flow, oldest first.</summary>
    IReadOnlyList<ChatMessage> List(string flowId, int limit);

    void Add(ChatMessage message);

    /// <summary>Keeps only the newest <paramref name="keep"/> messages of the flow.</summary>
    void Trim(string flowId, int keep);

    void DeleteFlow(string flowId);
}
