using Tammoa.Enums;

namespace Tammoa.Models;

public record ChatMessage(string Id, string FlowId, ChatRole Role, string Text, string? RunId, DateTimeOffset CreatedAt);

/// <summary>The conversation of one flow with a Chat trigger. <see cref="PendingRunId"/> is set while the flow is still working on a reply.</summary>
public record ChatState(IReadOnlyList<ChatMessage> Messages, string? PendingRunId, bool HasChatTrigger);

public record SendChatRequest(string? Text);

public record SendChatResult(ChatMessage Message, string RunId);

/// <summary>When a flow's Schedule trigger runs next. <see cref="NextRunAt"/> is null when the flow is disabled (a schedule only runs while its flow is enabled) or the schedule is invalid (<see cref="Error"/>).</summary>
public record ScheduleInfo(
    string FlowId,
    string FlowName,
    string NodeId,
    string NodeName,
    bool Enabled,
    string Summary,
    DateTimeOffset? NextRunAt,
    DateTimeOffset? LastRunAt,
    string? LastRunId,
    string? Error);
