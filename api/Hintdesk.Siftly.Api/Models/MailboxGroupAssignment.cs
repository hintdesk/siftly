namespace Hintdesk.Siftly.Api.Models;

public sealed class MailboxGroupAssignment
{
    public Guid MailboxId { get; set; }
    public Guid CategoryGroupId { get; set; }

    public Mailbox Mailbox { get; set; } = null!;
    public CategoryGroup CategoryGroup { get; set; } = null!;
}
