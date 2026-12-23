using Hintdesk.Siftly.Api.Contracts;
using Hintdesk.Siftly.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Hintdesk.Siftly.Api.Controllers;

[ApiController]
[Authorize(Roles = "User")]
[Route("api/category-groups")]
public sealed class CategoryGroupsController(CategoryGroupService categoryGroups) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<CategoryGroupResponse>>> GetGroups() =>
        Ok(await categoryGroups.GetGroupsAsync());

    [HttpPost]
    public async Task<ActionResult<CategoryGroupResponse>> CreateGroup(CategoryGroupRequest request)
    {
        var name = request.Name.Trim();
        if (name.Length == 0)
        {
            return BadRequest(new { error = "Group name is required." });
        }

        if (await categoryGroups.GroupNameExistsAsync(name))
        {
            return Conflict(new { error = "A group with this name already exists." });
        }

        var group = await categoryGroups.CreateGroupAsync(name);
        return CreatedAtAction(nameof(GetGroups), routeValues: null, value: group);
    }

    [HttpPut("{groupId:guid}")]
    public async Task<IActionResult> UpdateGroup(Guid groupId, CategoryGroupRequest request)
    {
        var name = request.Name.Trim();
        if (name.Length == 0)
        {
            return BadRequest(new { error = "Group name is required." });
        }

        if (await categoryGroups.GroupNameExistsAsync(name, groupId))
        {
            return Conflict(new { error = "A group with this name already exists." });
        }

        return await categoryGroups.UpdateGroupAsync(groupId, name)
            ? NoContent()
            : NotFound();
    }

    [HttpDelete("{groupId:guid}")]
    public async Task<IActionResult> DeleteGroup(Guid groupId) =>
        await categoryGroups.DeleteGroupAsync(groupId) ? NoContent() : NotFound();

    [HttpPost("{groupId:guid}/categories")]
    public async Task<ActionResult<CategoryResponse>> CreateCategory(
        Guid groupId,
        CategoryRequest request)
    {
        var name = request.Name.Trim();
        if (name.Length == 0)
        {
            return BadRequest(new { error = "Category name is required." });
        }

        if (await categoryGroups.GetGroupAsync(groupId) is null)
        {
            return NotFound();
        }

        if (await categoryGroups.CategoryNameExistsAsync(groupId, name))
        {
            return Conflict(new { error = "A category with this name already exists in the group." });
        }

        var category = await categoryGroups.CreateCategoryAsync(
            groupId,
            name,
            request.Description?.Trim());
        return category is null
            ? NotFound()
            : CreatedAtAction(nameof(GetGroups), routeValues: null, value: category);
    }

    [HttpPut("{groupId:guid}/categories/{categoryId:guid}")]
    public async Task<IActionResult> UpdateCategory(
        Guid groupId,
        Guid categoryId,
        CategoryRequest request)
    {
        var name = request.Name.Trim();
        if (name.Length == 0)
        {
            return BadRequest(new { error = "Category name is required." });
        }

        if (await categoryGroups.GetGroupAsync(groupId) is null)
        {
            return NotFound();
        }

        if (await categoryGroups.CategoryNameExistsAsync(groupId, name, categoryId))
        {
            return Conflict(new { error = "A category with this name already exists in the group." });
        }

        return await categoryGroups.UpdateCategoryAsync(
            groupId,
            categoryId,
            name,
            request.Description?.Trim())
            ? NoContent()
            : NotFound();
    }

    [HttpDelete("{groupId:guid}/categories/{categoryId:guid}")]
    public async Task<IActionResult> DeleteCategory(Guid groupId, Guid categoryId) =>
        await categoryGroups.DeleteCategoryAsync(groupId, categoryId) ? NoContent() : NotFound();

    [HttpPost("{groupId:guid}/mailboxes/{mailboxId:guid}")]
    public async Task<IActionResult> AssignGroupToMailbox(Guid groupId, Guid mailboxId) =>
        await categoryGroups.AssignGroupToMailboxAsync(groupId, mailboxId) ? NoContent() : NotFound();

    [HttpDelete("{groupId:guid}/mailboxes/{mailboxId:guid}")]
    public async Task<IActionResult> RemoveGroupFromMailbox(Guid groupId, Guid mailboxId) =>
        await categoryGroups.RemoveGroupFromMailboxAsync(groupId, mailboxId) ? NoContent() : NotFound();
}
