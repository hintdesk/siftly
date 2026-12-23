namespace Hintdesk.Siftly.Api.Models;

public enum EmailClassificationStatus
{
    Unclassified,
    Classified,
    Failed,
}

public sealed class EmailMessage
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid MailboxId { get; set; }
    public long UidValidity { get; set; }
    public uint ImapUid { get; set; }
    public string? MessageId { get; set; }
    public string Sender { get; set; } = string.Empty;
    public string Subject { get; set; } = string.Empty;
    public DateTimeOffset ReceivedAt { get; set; }
    public string TextBody { get; set; } = string.Empty;
    public EmailClassificationStatus ClassificationStatus { get; set; }
    public string? ClassificationError { get; set; }
    public DateTimeOffset ImportedAt { get; set; } = DateTimeOffset.UtcNow;

    public Mailbox Mailbox { get; set; } = null!;
    public ICollection<EmailLabel> Labels { get; set; } = new List<EmailLabel>();
}
