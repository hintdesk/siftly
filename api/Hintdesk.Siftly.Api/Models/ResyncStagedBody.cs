namespace Hintdesk.Siftly.Api.Models;

public sealed class ResyncStagedBody
{
    public Guid SyncJobId { get; set; }
    public Guid EmailMessageId { get; set; }
    public string EncryptedBody { get; set; } = string.Empty;
    public EmailMessage EmailMessage { get; set; } = null!;
}
