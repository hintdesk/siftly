namespace Hintdesk.Siftly.Api.Contracts;

public sealed record MailboxCategoryCount(Guid CategoryId, string Name, int Count);

public sealed record MailboxCategoryDashboardResponse(
    Guid MailboxId,
    int TotalEmails,
    IReadOnlyList<MailboxCategoryCount> Categories);

public sealed record CategoryEmail(
    Guid Id,
    string Sender,
    string Subject,
    DateTimeOffset ReceivedAt,
    string TextBody);

public sealed record CategoryEmailPage(int TotalCount, IReadOnlyList<CategoryEmail> Emails);
