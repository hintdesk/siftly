namespace Hintdesk.Siftly.Api.Models;

public sealed class Category
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid CategoryGroupId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    public CategoryGroup CategoryGroup { get; set; } = null!;
    public ICollection<EmailLabel> EmailLabels { get; set; } = new List<EmailLabel>();
}
