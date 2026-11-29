using System.Threading.Channels;
using Tammoa.Models;

namespace Tammoa.Services;

/// <summary>Pushes run changes to every connected UI. Each subscriber has its own small buffer (slow clients drop their oldest events,
/// which is safe because every "run" event is a complete snapshot and carries a revision).</summary>
public interface IRunEventBus
{
    void Publish(FlowRun run);

    /// <summary>Tells every UI that a run was deleted.</summary>
    void PublishRemoved(string flowId, string runId);

    /// <summary>Tells every UI that the stored text of a Data card changed.</summary>
    void PublishDataChanged(string flowId, string cardId);

    /// <summary>Tells every UI that the conversation of a flow's chat changed (a message was added or the chat was cleared).</summary>
    void PublishChatChanged(string flowId);

    /// <summary>Subscribes until <paramref name="ct"/> is cancelled.</summary>
    ChannelReader<RunEvent> Subscribe(CancellationToken ct);
}
