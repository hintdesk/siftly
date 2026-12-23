using Hintdesk.Siftly.Api.Contracts;
using Hintdesk.Siftly.Api.Data;
using Hintdesk.Siftly.Api.Models;
using Microsoft.EntityFrameworkCore;

namespace Hintdesk.Siftly.Api.Services;

public sealed class CategoryGroupService(
    ApplicationDbContext database,
    CurrentUser currentUser)
{
    public async Task<IReadOnlyList<CategoryGroupResponse>> GetGroupsAsync()
    {
        var ownerUserId = currentUser.RequireUserId();
        var groups = await database.CategoryGroups
            .Where(group => group.OwnerUserId == ownerUserId)
            .Include(group => group.Categories)
            .Include(group => group.MailboxAssignments)
            .OrderBy(group => group.Name)
            .ToListAsync();

        return groups.Select(ToResponse).ToArray();
    }

    public async Task<CategoryGroupResponse?> GetGroupAsync(Guid groupId)
    {
        var ownerUserId = currentUser.RequireUserId();
        var group = await database.CategoryGroups
            .Where(item => item.OwnerUserId == ownerUserId && item.Id == groupId)
            .Include(item => item.Categories)
            .Include(item => item.MailboxAssignments)
            .SingleOrDefaultAsync();

        return group is null ? null : ToResponse(group);
    }

    public async Task<bool> GroupNameExistsAsync(string name, Guid? exceptGroupId = null)
    {
        var ownerUserId = currentUser.RequireUserId();
        return await database.CategoryGroups.AnyAsync(group =>
            group.OwnerUserId == ownerUserId &&
            group.Name == name &&
            group.Id != exceptGroupId);
    }

    public async Task<CategoryGroupResponse> CreateGroupAsync(string name)
    {
        var group = new CategoryGroup
        {
            OwnerUserId = currentUser.RequireUserId(),
            Name = name,
        };
        database.CategoryGroups.Add(group);
        await database.SaveChangesAsync();
        return ToResponse(group);
    }

    public async Task<bool> UpdateGroupAsync(Guid groupId, string name)
    {
        var ownerUserId = currentUser.RequireUserId();
        var group = await database.CategoryGroups.SingleOrDefaultAsync(item =>
            item.OwnerUserId == ownerUserId && item.Id == groupId);
        if (group is null)
        {
            return false;
        }

        group.Name = name;
        await database.SaveChangesAsync();
        return true;
    }

    public async Task<bool> DeleteGroupAsync(Guid groupId)
    {
        var ownerUserId = currentUser.RequireUserId();
        var group = await database.CategoryGroups
            .Where(item => item.OwnerUserId == ownerUserId && item.Id == groupId)
            .Include(item => item.Categories)
            .ThenInclude(category => category.EmailLabels)
            .SingleOrDefaultAsync();
        if (group is null)
        {
            return false;
        }

        database.EmailLabels.RemoveRange(group.Categories.SelectMany(category => category.EmailLabels));
        database.Categories.RemoveRange(group.Categories);
        database.CategoryGroups.Remove(group);
        await database.SaveChangesAsync();
        return true;
    }

    public async Task<bool> CategoryNameExistsAsync(Guid groupId, string name, Guid? exceptCategoryId = null)
    {
        var ownerUserId = currentUser.RequireUserId();
        return await database.Categories.AnyAsync(category =>
            category.CategoryGroupId == groupId &&
            category.Name == name &&
            category.Id != exceptCategoryId &&
            category.CategoryGroup.OwnerUserId == ownerUserId);
    }

    public async Task<CategoryResponse?> CreateCategoryAsync(
        Guid groupId,
        string name,
        string? description)
    {
        var ownerUserId = currentUser.RequireUserId();
        var groupExists = await database.CategoryGroups.AnyAsync(group =>
            group.OwnerUserId == ownerUserId && group.Id == groupId);
        if (!groupExists)
        {
            return null;
        }

        var category = new Category
        {
            CategoryGroupId = groupId,
            Name = name,
            Description = description,
        };
        database.Categories.Add(category);
        await database.SaveChangesAsync();
        return ToResponse(category);
    }

    public async Task<bool> UpdateCategoryAsync(
        Guid groupId,
        Guid categoryId,
        string name,
        string? description)
    {
        var ownerUserId = currentUser.RequireUserId();
        var category = await database.Categories.SingleOrDefaultAsync(item =>
            item.Id == categoryId &&
            item.CategoryGroupId == groupId &&
            item.CategoryGroup.OwnerUserId == ownerUserId);
        if (category is null)
        {
            return false;
        }

        category.Name = name;
        category.Description = description;
        await database.SaveChangesAsync();
        return true;
    }

    public async Task<bool> DeleteCategoryAsync(Guid groupId, Guid categoryId)
    {
        var ownerUserId = currentUser.RequireUserId();
        var category = await database.Categories
            .Where(item =>
                item.Id == categoryId &&
                item.CategoryGroupId == groupId &&
                item.CategoryGroup.OwnerUserId == ownerUserId)
            .Include(item => item.EmailLabels)
            .SingleOrDefaultAsync();
        if (category is null)
        {
            return false;
        }

        database.EmailLabels.RemoveRange(category.EmailLabels);
        database.Categories.Remove(category);
        await database.SaveChangesAsync();
        return true;
    }

    public async Task<bool> AssignGroupToMailboxAsync(Guid groupId, Guid mailboxId)
    {
        var ownerUserId = currentUser.RequireUserId();
        var groupOwned = await database.CategoryGroups.AnyAsync(group =>
            group.Id == groupId && group.OwnerUserId == ownerUserId);
        var mailboxOwned = await database.Mailboxes.AnyAsync(mailbox =>
            mailbox.Id == mailboxId && mailbox.OwnerUserId == ownerUserId);
        if (!groupOwned || !mailboxOwned)
        {
            return false;
        }

        var assignment = await database.MailboxGroupAssignments.FindAsync(mailboxId, groupId);
        if (assignment is null)
        {
            database.MailboxGroupAssignments.Add(new MailboxGroupAssignment
            {
                MailboxId = mailboxId,
                CategoryGroupId = groupId,
            });
            await database.SaveChangesAsync();
        }

        return true;
    }

    public async Task<bool> RemoveGroupFromMailboxAsync(Guid groupId, Guid mailboxId)
    {
        var ownerUserId = currentUser.RequireUserId();
        var assignment = await database.MailboxGroupAssignments
            .Where(item =>
                item.MailboxId == mailboxId &&
                item.CategoryGroupId == groupId &&
                item.Mailbox.OwnerUserId == ownerUserId &&
                item.CategoryGroup.OwnerUserId == ownerUserId)
            .SingleOrDefaultAsync();
        if (assignment is null)
        {
            return false;
        }

        database.MailboxGroupAssignments.Remove(assignment);
        await database.SaveChangesAsync();
        return true;
    }

    private static CategoryGroupResponse ToResponse(CategoryGroup group) =>
        new(
            group.Id,
            group.Name,
            group.CreatedAt,
            group.Categories
                .OrderBy(category => category.Name)
                .Select(ToResponse)
                .ToArray(),
            group.MailboxAssignments
                .Select(assignment => assignment.MailboxId)
                .ToArray());

    private static CategoryResponse ToResponse(Category category) =>
        new(category.Id, category.Name, category.Description);
}
