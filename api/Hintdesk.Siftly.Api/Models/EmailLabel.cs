namespace Hintdesk.Siftly.Api.Models;

public sealed class EmailLabel
{
    public Guid EmailMessageId { get; set; }
    public Guid CategoryId { get; set; }
    public decimal Probability { get; set; }
    public string ModelName { get; set; } = string.Empty;
    public DateTimeOffset ClassifiedAt { get; set; } = DateTimeOffset.UtcNow;

    public EmailMessage EmailMessage { get; set; } = null!;
    public Category Category { get; set; } = null!;
}
