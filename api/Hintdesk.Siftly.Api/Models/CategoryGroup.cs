namespace Hintdesk.Siftly.Api.Models;

public sealed class CategoryGroup
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string OwnerUserId { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    public ApplicationUser Owner { get; set; } = null!;
    public ICollection<Category> Categories { get; set; } = new List<Category>();
    public ICollection<MailboxGroupAssignment> MailboxAssignments { get; set; } = new List<MailboxGroupAssignment>();
}
