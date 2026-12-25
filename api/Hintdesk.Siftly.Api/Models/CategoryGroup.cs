namespace Hintdesk.Siftly.Api.Models;

public sealed class CategoryGroup
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid MailboxId { get; set; }
    public string Name { get; set; } = string.Empty;
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    public Mailbox Mailbox { get; set; } = null!;
    public ICollection<Category> Categories { get; set; } = new List<Category>();
    public ICollection<MailboxGroupAssignment> MailboxAssignments { get; set; } = new List<MailboxGroupAssignment>();
}
