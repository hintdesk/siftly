namespace Hintdesk.Siftly.Api.Models;

public sealed class Mailbox
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = string.Empty;
    public string Host { get; set; } = string.Empty;
    public int Port { get; set; }
    public string Username { get; set; } = string.Empty;
    public string? FoundryEndpoint { get; set; }
    public string? FoundryDeploymentName { get; set; }
    public string? FoundryEncryptedApiKey { get; set; }
    public string? BodyKeyVerifier { get; set; }
    public long? LastUidValidity { get; set; }
    public uint? LastSyncedUid { get; set; }
    public DateOnly SyncFromDate { get; set; } = DefaultSyncFromDate();
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    public static DateOnly DefaultSyncFromDate() => DateOnly.FromDateTime(DateTime.UtcNow).AddDays(-7);

    public ICollection<CategoryGroup> CategoryGroups { get; set; } = new List<CategoryGroup>();
    public ICollection<MailboxGroupAssignment> GroupAssignments { get; set; } = new List<MailboxGroupAssignment>();
    public ICollection<EmailMessage> EmailMessages { get; set; } = new List<EmailMessage>();
    public ICollection<SyncJob> SyncJobs { get; set; } = new List<SyncJob>();
}
