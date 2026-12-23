using Hintdesk.Siftly.Api.Contracts;
using Hintdesk.Siftly.Api.Data;
using Hintdesk.Siftly.Api.Models;
using Hintdesk.Siftly.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Hintdesk.Siftly.Api.Controllers;

[ApiController]
[Authorize(Roles = "User")]
[Route("api/mailboxes")]
public sealed class MailboxesController(
    ApplicationDbContext database,
    CurrentUser currentUser,
    IImapMailboxClient imapClient,
    MailboxSecretProtector secretProtector,
    IJobQueue jobQueue) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<MailboxResponse>>> GetMailboxes(
        CancellationToken cancellationToken)
    {
        var ownerUserId = currentUser.RequireUserId();
        var mailboxes = await database.Mailboxes
            .AsNoTracking()
            .Where(mailbox => mailbox.OwnerUserId == ownerUserId)
            .Include(mailbox => mailbox.GroupAssignments)
            .OrderBy(mailbox => mailbox.Name)
            .ToListAsync(cancellationToken);

        return Ok(mailboxes.Select(ToResponse).ToArray());
    }

    [HttpPost]
    public async Task<ActionResult<MailboxCreatedResponse>> CreateMailbox(
        MailboxRequest request,
        CancellationToken cancellationToken)
    {
        var ownerUserId = currentUser.RequireUserId();
        var name = request.Name.Trim();
        var host = request.Host.Trim();
        var username = request.Username.Trim();
        var groupIds = request.CategoryGroupIds.Distinct().ToArray();
        if (name.Length == 0 || host.Length == 0 || username.Length == 0)
        {
            return BadRequest(new { error = "Mailbox name, host, and username are required." });
        }

        if (groupIds.Length != request.CategoryGroupIds.Length)
        {
            return BadRequest(new { error = "Category group IDs must be unique." });
        }

        if (await database.Mailboxes.AnyAsync(
            mailbox =>
                mailbox.OwnerUserId == ownerUserId &&
                mailbox.Name.ToUpper() == name.ToUpper(),
            cancellationToken))
        {
            return Conflict(new { error = "A mailbox with this name already exists." });
        }

        if (!await OwnsAllGroupsAsync(ownerUserId, groupIds, cancellationToken))
        {
            return NotFound();
        }

        try
        {
            await imapClient.TestConnectionAsync(
                new ImapConnectionSettings(host, request.Port, username, request.Password),
                cancellationToken);
        }
        catch (MailboxConnectionException)
        {
            return BadRequest(new { error = "Unable to connect to the mailbox using TLS." });
        }

        await using var transaction = await database.Database.BeginTransactionAsync(
            System.Data.IsolationLevel.Serializable,
            cancellationToken);
        var mailbox = new Mailbox
        {
            OwnerUserId = ownerUserId,
            Name = name,
            Host = host,
            Port = request.Port,
            Username = username,
            EncryptedPassword = secretProtector.Protect(request.Password),
        };
        mailbox.GroupAssignments = groupIds.Select(groupId => new MailboxGroupAssignment
        {
            Mailbox = mailbox,
            CategoryGroupId = groupId,
        }).ToList();
        database.Mailboxes.Add(mailbox);
        await database.SaveChangesAsync(cancellationToken);

        var initialJobId = await jobQueue.EnqueueAsync(
            mailbox.Id,
            ownerUserId,
            SyncJobType.InitialImport,
            cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return Accepted(new MailboxCreatedResponse(ToResponse(mailbox), initialJobId));
    }

    [HttpGet("{mailboxId:guid}")]
    public async Task<ActionResult<MailboxResponse>> GetMailbox(
        Guid mailboxId,
        CancellationToken cancellationToken)
    {
        var ownerUserId = currentUser.RequireUserId();
        var mailbox = await database.Mailboxes
            .AsNoTracking()
            .Where(item => item.Id == mailboxId && item.OwnerUserId == ownerUserId)
            .Include(item => item.GroupAssignments)
            .SingleOrDefaultAsync(cancellationToken);

        return mailbox is null ? NotFound() : Ok(ToResponse(mailbox));
    }

    [HttpPut("{mailboxId:guid}")]
    public async Task<IActionResult> UpdateMailbox(
        Guid mailboxId,
        MailboxRequest request,
        CancellationToken cancellationToken)
    {
        var ownerUserId = currentUser.RequireUserId();
        var mailbox = await database.Mailboxes
            .Where(item => item.Id == mailboxId && item.OwnerUserId == ownerUserId)
            .Include(item => item.GroupAssignments)
            .SingleOrDefaultAsync(cancellationToken);
        if (mailbox is null)
        {
            return NotFound();
        }

        var name = request.Name.Trim();
        var host = request.Host.Trim();
        var username = request.Username.Trim();
        var groupIds = request.CategoryGroupIds.Distinct().ToArray();
        if (name.Length == 0 || host.Length == 0 || username.Length == 0)
        {
            return BadRequest(new { error = "Mailbox name, host, and username are required." });
        }

        if (groupIds.Length != request.CategoryGroupIds.Length)
        {
            return BadRequest(new { error = "Category group IDs must be unique." });
        }

        if (await database.Mailboxes.AnyAsync(
            item =>
                item.OwnerUserId == ownerUserId &&
                item.Id != mailboxId &&
                item.Name.ToUpper() == name.ToUpper(),
            cancellationToken))
        {
            return Conflict(new { error = "A mailbox with this name already exists." });
        }

        if (!await OwnsAllGroupsAsync(ownerUserId, groupIds, cancellationToken))
        {
            return NotFound();
        }

        try
        {
            await imapClient.TestConnectionAsync(
                new ImapConnectionSettings(host, request.Port, username, request.Password),
                cancellationToken);
        }
        catch (MailboxConnectionException)
        {
            return BadRequest(new { error = "Unable to connect to the mailbox using TLS." });
        }

        await using var transaction = await database.Database.BeginTransactionAsync(
            System.Data.IsolationLevel.Serializable,
            cancellationToken);
        mailbox.Name = name;
        mailbox.Host = host;
        mailbox.Port = request.Port;
        mailbox.Username = username;
        mailbox.EncryptedPassword = secretProtector.Protect(request.Password);
        database.MailboxGroupAssignments.RemoveRange(mailbox.GroupAssignments);
        mailbox.GroupAssignments = groupIds.Select(groupId => new MailboxGroupAssignment
        {
            MailboxId = mailbox.Id,
            CategoryGroupId = groupId,
        }).ToList();
        await database.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return NoContent();
    }

    [HttpDelete("{mailboxId:guid}")]
    public async Task<IActionResult> DeleteMailbox(Guid mailboxId, CancellationToken cancellationToken)
    {
        var ownerUserId = currentUser.RequireUserId();
        var mailbox = await database.Mailboxes.SingleOrDefaultAsync(
            item => item.Id == mailboxId && item.OwnerUserId == ownerUserId,
            cancellationToken);
        if (mailbox is null)
        {
            return NotFound();
        }

        database.Mailboxes.Remove(mailbox);
        await database.SaveChangesAsync(cancellationToken);
        return NoContent();
    }

    [HttpPost("{mailboxId:guid}/sync")]
    public async Task<ActionResult<MailboxSyncResponse>> SyncMailbox(
        Guid mailboxId,
        CancellationToken cancellationToken)
    {
        var ownerUserId = currentUser.RequireUserId();
        var exists = await database.Mailboxes.AnyAsync(
            item => item.Id == mailboxId && item.OwnerUserId == ownerUserId,
            cancellationToken);
        if (!exists)
        {
            return NotFound();
        }

        Guid jobId;
        try
        {
            jobId = await jobQueue.EnqueueAsync(
                mailboxId,
                ownerUserId,
                SyncJobType.Sync,
                cancellationToken);
        }
        catch (ActiveMailboxJobException exception)
        {
            return Conflict(new { error = exception.Message, activeJobId = exception.ActiveJobId });
        }

        return Accepted($"/api/sync-jobs/{jobId}", new MailboxSyncResponse(jobId));
    }

    [HttpPost("{mailboxId:guid}/resync-all")]
    public async Task<ActionResult<MailboxSyncResponse>> ResyncAllMailbox(
        Guid mailboxId,
        CancellationToken cancellationToken)
    {
        var ownerUserId = currentUser.RequireUserId();
        var exists = await database.Mailboxes.AnyAsync(
            item => item.Id == mailboxId && item.OwnerUserId == ownerUserId,
            cancellationToken);
        if (!exists)
        {
            return NotFound();
        }

        Guid jobId;
        try
        {
            jobId = await jobQueue.EnqueueAsync(
                mailboxId,
                ownerUserId,
                SyncJobType.ResyncAll,
                cancellationToken);
        }
        catch (ActiveMailboxJobException exception)
        {
            return Conflict(new { error = exception.Message, activeJobId = exception.ActiveJobId });
        }

        return Accepted($"/api/sync-jobs/{jobId}", new MailboxSyncResponse(jobId));
    }

    private async Task<bool> OwnsAllGroupsAsync(
        string ownerUserId,
        IReadOnlyCollection<Guid> groupIds,
        CancellationToken cancellationToken)
    {
        if (groupIds.Count == 0)
        {
            return true;
        }

        var ownedGroupCount = await database.CategoryGroups.CountAsync(
            group => group.OwnerUserId == ownerUserId && groupIds.Contains(group.Id),
            cancellationToken);
        return ownedGroupCount == groupIds.Count;
    }

    private static MailboxResponse ToResponse(Mailbox mailbox) =>
        new(
            mailbox.Id,
            mailbox.Name,
            mailbox.Host,
            mailbox.Port,
            mailbox.Username,
            mailbox.GroupAssignments
                .Select(assignment => assignment.CategoryGroupId)
                .ToArray());
}
