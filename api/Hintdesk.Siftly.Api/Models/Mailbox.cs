namespace Hintdesk.Siftly.Api.Models;

public sealed class Mailbox
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string OwnerUserId { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Host { get; set; } = string.Empty;
    public int Port { get; set; }
    public string Username { get; set; } = string.Empty;
    public string EncryptedPassword { get; set; } = string.Empty;
    public long? LastUidValidity { get; set; }
    public uint? LastSyncedUid { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    public ApplicationUser Owner { get; set; } = null!;
    public ICollection<MailboxGroupAssignment> GroupAssignments { get; set; } = new List<MailboxGroupAssignment>();
    public ICollection<EmailMessage> EmailMessages { get; set; } = new List<EmailMessage>();
    public ICollection<SyncJob> SyncJobs { get; set; } = new List<SyncJob>();
}
