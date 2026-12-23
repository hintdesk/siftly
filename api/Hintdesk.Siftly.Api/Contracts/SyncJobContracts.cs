using Hintdesk.Siftly.Api.Models;

namespace Hintdesk.Siftly.Api.Contracts;

public sealed record SyncJobResponse(
    Guid Id,
    Guid MailboxId,
    SyncJobType Type,
    SyncJobStatus Status,
    int CompletedItems,
    int? TotalItems,
    DateTimeOffset CreatedAt,
    DateTimeOffset? StartedAt,
    DateTimeOffset? CompletedAt,
    string? ErrorSummary);
