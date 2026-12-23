namespace Hintdesk.Siftly.Api.Models;

public enum SyncJobType
{
    InitialImport,
    Sync,
    ResyncAll,
}

public enum SyncJobStatus
{
    Queued,
    Running,
    Succeeded,
    Failed,
}

public sealed class SyncJob
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid MailboxId { get; set; }
    public string RequestedByUserId { get; set; } = string.Empty;
    public SyncJobType Type { get; set; }
    public SyncJobStatus Status { get; set; } = SyncJobStatus.Queued;
    public int CompletedItems { get; set; }
    public int? TotalItems { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? StartedAt { get; set; }
    public DateTimeOffset? CompletedAt { get; set; }
    public DateTimeOffset? LeaseExpiresAt { get; set; }
    public string? ErrorSummary { get; set; }
    public string? CategorySnapshotJson { get; set; }

    public Mailbox Mailbox { get; set; } = null!;
    public ApplicationUser RequestedBy { get; set; } = null!;
}
