using Hintdesk.Siftly.Api.Contracts;
using Hintdesk.Siftly.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace Hintdesk.Siftly.Api.Services;

public sealed class DashboardService(
    ApplicationDbContext database,
    CurrentUser currentUser)
{
    public async Task<MailboxCategoryDashboardResponse?> GetMailboxCategoriesAsync(
        Guid mailboxId,
        CancellationToken cancellationToken)
    {
        var ownerUserId = currentUser.RequireUserId();
        var mailbox = await database.Mailboxes
            .AsNoTracking()
            .Where(item => item.Id == mailboxId && item.OwnerUserId == ownerUserId)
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
                label.EmailMessage.Mailbox.OwnerUserId == ownerUserId &&
                label.Category.CategoryGroup.OwnerUserId == ownerUserId)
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
                assignment.Mailbox.OwnerUserId == ownerUserId &&
                assignment.CategoryGroup.OwnerUserId == ownerUserId)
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
