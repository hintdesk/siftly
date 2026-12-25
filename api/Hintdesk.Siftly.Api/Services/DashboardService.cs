using Hintdesk.Siftly.Api.Contracts;
using Hintdesk.Siftly.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace Hintdesk.Siftly.Api.Services;

public sealed class DashboardService(
    ApplicationDbContext database,
    CurrentMailbox currentMailbox)
{
    public async Task<CategoryEmailPage?> GetCategoryEmailsAsync(
        Guid mailboxId,
        Guid categoryId,
        int page,
        string password,
        CancellationToken cancellationToken)
    {
        if (currentMailbox.RequireMailboxId() != mailboxId)
        {
            return null;
        }
        var mailboxExists = await database.Mailboxes.AnyAsync(
            mailbox => mailbox.Id == mailboxId,
            cancellationToken);
        var categoryExists = await database.Categories.AnyAsync(
            category => category.Id == categoryId && category.CategoryGroup.MailboxId == mailboxId,
            cancellationToken);
        if (!mailboxExists || !categoryExists)
        {
            return null;
        }

        var labels = database.EmailLabels.AsNoTracking().Where(label =>
            label.CategoryId == categoryId &&
            label.EmailMessage.MailboxId == mailboxId &&
            label.Category.CategoryGroup.MailboxId == mailboxId);
        var totalCount = await labels.CountAsync(cancellationToken);
        var emails = await labels
            .OrderByDescending(label => label.EmailMessage.ReceivedAt)
            .ThenByDescending(label => label.EmailMessageId)
            .Skip((page - 1) * 10)
            .Take(10)
            .Select(label => new
            {
                label.EmailMessage.Id,
                label.EmailMessage.Sender,
                label.EmailMessage.Subject,
                label.EmailMessage.ReceivedAt,
                label.EmailMessage.TextBody,
            })
            .ToListAsync(cancellationToken);
        using var cipher = new EmailBodyCipher(mailboxId, password);
        return new CategoryEmailPage(totalCount, emails.Select(email => new CategoryEmail(
            email.Id, email.Sender, email.Subject, email.ReceivedAt,
            cipher.Decrypt(email.Id, email.TextBody))).ToArray());
    }

    public async Task<MailboxCategoryDashboardResponse?> GetMailboxCategoriesAsync(
        Guid mailboxId,
        CancellationToken cancellationToken)
    {
        if (currentMailbox.RequireMailboxId() != mailboxId)
        {
            return null;
        }
        var mailbox = await database.Mailboxes
            .AsNoTracking()
            .Where(item => item.Id == mailboxId)
            .Select(item => new
            {
                item.Id,
                TotalEmails = item.EmailMessages.Count,
            })
            .SingleOrDefaultAsync(cancellationToken);
        if (mailbox is null)
        {
            return null;
        }

        var categoryCounts = await database.EmailLabels
            .AsNoTracking()
            .Where(label =>
                label.EmailMessage.MailboxId == mailbox.Id &&
                label.Category.CategoryGroup.MailboxId == mailboxId)
            .GroupBy(label => new
            {
                label.CategoryId,
                label.Category.Name,
            })
            .Select(group => new MailboxCategoryCount(
                group.Key.CategoryId,
                group.Key.Name,
                group.Count()))
            .ToListAsync(cancellationToken);
        var countsByCategoryId = categoryCounts.ToDictionary(category => category.CategoryId);
        var assignedCategories = await database.MailboxGroupAssignments
            .AsNoTracking()
            .Where(assignment =>
                assignment.MailboxId == mailbox.Id &&
                assignment.CategoryGroup.MailboxId == mailboxId)
            .SelectMany(assignment => assignment.CategoryGroup.Categories)
            .Select(category => new MailboxCategoryCount(category.Id, category.Name, 0))
            .ToListAsync(cancellationToken);
        foreach (var category in assignedCategories)
        {
            countsByCategoryId.TryAdd(category.CategoryId, category);
        }

        return new MailboxCategoryDashboardResponse(
            mailbox.Id,
            mailbox.TotalEmails,
            countsByCategoryId.Values
                .OrderBy(category => category.Name, StringComparer.OrdinalIgnoreCase)
                .ThenBy(category => category.CategoryId)
                .ToArray());
    }
}
