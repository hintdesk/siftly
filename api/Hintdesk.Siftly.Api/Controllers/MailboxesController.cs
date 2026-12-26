using Hintdesk.Siftly.Api.Contracts;
using Hintdesk.Siftly.Api.Data;
using Hintdesk.Siftly.Api.Models;
using Hintdesk.Siftly.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;

namespace Hintdesk.Siftly.Api.Controllers;

[ApiController]
[Authorize]
[Route("api/mailboxes")]
public sealed class MailboxesController(
    ApplicationDbContext database,
    CurrentMailbox currentMailbox,
    IImapMailboxClient imapClient,
    IJobQueue jobQueue,
    TransientJobCredentials credentials,
    MailboxSessionTokens sessionTokens) : ControllerBase
{
    [AllowAnonymous]
    [HttpGet("public")]
    public async Task<ActionResult<IReadOnlyList<PublicMailboxResponse>>> GetPublicMailboxes(
        CancellationToken cancellationToken) =>
        Ok(await database.Mailboxes.AsNoTracking()
            .OrderBy(mailbox => mailbox.Name)
            .Select(mailbox => new PublicMailboxResponse(mailbox.Id, mailbox.Name))
            .ToListAsync(cancellationToken));

    [AllowAnonymous]
    [EnableRateLimiting("mailbox-unlock")]
    [HttpPost("{mailboxId:guid}/unlock")]
    public async Task<ActionResult<UnlockMailboxResponse>> UnlockMailbox(
        Guid mailboxId,
        UnlockMailboxRequest request,
        CancellationToken cancellationToken)
    {
        var mailbox = await database.Mailboxes.AsNoTracking().SingleOrDefaultAsync(
            item => item.Id == mailboxId, cancellationToken);
        if (mailbox is null)
        {
            return NotFound();
        }

        try
        {
            await imapClient.TestConnectionAsync(
                new ImapConnectionSettings(mailbox.Host, mailbox.Port, mailbox.Username, request.Password),
                cancellationToken);
        }
        catch (MailboxConnectionException)
        {
            return Unauthorized();
        }

        Response.Headers.CacheControl = "no-store";
        return Ok(new UnlockMailboxResponse(sessionTokens.Issue(mailbox.Id)));
    }

    [AllowAnonymous]
    [EnableRateLimiting("mailbox-create")]
    [HttpPost]
    public async Task<ActionResult<MailboxCreatedResponse>> CreateMailbox(
        MailboxRequest request,
        CancellationToken cancellationToken)
    {
        var name = request.Name.Trim();
        var host = request.Host.Trim();
        var username = request.Username.Trim();
        if (name.Length == 0 || host.Length == 0 || username.Length == 0)
        {
            return BadRequest(new { error = "Mailbox name, host, and username are required." });
        }
        if (request.CategoryGroupIds.Length != 0)
        {
            return BadRequest(new { error = "Create category groups after setting up the mailbox." });
        }
        if (IsInFuture(request.SyncFromDate))
        {
            return BadRequest(new { error = FutureSyncFromDateError });
        }
        if (await database.Mailboxes.AnyAsync(item => item.Name.ToUpper() == name.ToUpper(), cancellationToken))
        {
            return Conflict(new { error = "A mailbox with this name already exists." });
        }

        try
        {
            await imapClient.TestConnectionAsync(
                new ImapConnectionSettings(host, request.Port, username, request.Password), cancellationToken);
        }
        catch (MailboxConnectionException)
        {
            return BadRequest(new { error = "Unable to connect to the mailbox using TLS." });
        }

        await using var transaction = await database.Database.BeginTransactionAsync(
            System.Data.IsolationLevel.Serializable, cancellationToken);
        var mailbox = new Mailbox { Name = name, Host = host, Port = request.Port, Username = username };
        if (request.SyncFromDate is { } syncFromDate)
        {
            mailbox.SyncFromDate = syncFromDate;
        }
        database.Mailboxes.Add(mailbox);
        await database.SaveChangesAsync(cancellationToken);
        Guid jobId = Guid.Empty;
        try
        {
            jobId = await jobQueue.EnqueueAsync(mailbox.Id, request.Password, SyncJobType.InitialImport, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }
        catch
        {
            if (jobId != Guid.Empty)
            {
                credentials.Remove(jobId);
            }
            throw;
        }

        Response.Headers.CacheControl = "no-store";
        return Accepted(new MailboxCreatedResponse(ToResponse(mailbox), sessionTokens.Issue(mailbox.Id), jobId));
    }

    [HttpGet("{mailboxId:guid}")]
    public async Task<ActionResult<MailboxResponse>> GetMailbox(Guid mailboxId, CancellationToken cancellationToken)
    {
        if (mailboxId != currentMailbox.RequireMailboxId())
        {
            return NotFound();
        }
        var mailbox = await database.Mailboxes.AsNoTracking()
            .Include(item => item.GroupAssignments)
            .SingleOrDefaultAsync(item => item.Id == mailboxId, cancellationToken);
        return mailbox is null ? NotFound() : Ok(ToResponse(mailbox));
    }

    [HttpPut("{mailboxId:guid}")]
    public async Task<IActionResult> UpdateMailbox(
        Guid mailboxId, MailboxRequest request, CancellationToken cancellationToken)
    {
        if (mailboxId != currentMailbox.RequireMailboxId())
        {
            return NotFound();
        }
        var mailbox = await database.Mailboxes.Include(item => item.GroupAssignments)
            .SingleOrDefaultAsync(item => item.Id == mailboxId, cancellationToken);
        if (mailbox is null)
        {
            return NotFound();
        }

        var name = request.Name.Trim();
        var host = request.Host.Trim();
        var username = request.Username.Trim();
        var groupIds = request.CategoryGroupIds.Distinct().ToArray();
        if (name.Length == 0 || host.Length == 0 || username.Length == 0 ||
            groupIds.Length != request.CategoryGroupIds.Length)
        {
            return BadRequest(new { error = "Enter valid mailbox details and unique category groups." });
        }
        if (IsInFuture(request.SyncFromDate))
        {
            return BadRequest(new { error = FutureSyncFromDateError });
        }
        if (await database.Mailboxes.AnyAsync(
            item => item.Id != mailboxId && item.Name.ToUpper() == name.ToUpper(), cancellationToken))
        {
            return Conflict(new { error = "A mailbox with this name already exists." });
        }
        if (await database.CategoryGroups.CountAsync(
            group => group.MailboxId == mailboxId && groupIds.Contains(group.Id), cancellationToken) != groupIds.Length)
        {
            return NotFound();
        }
        try
        {
            await imapClient.TestConnectionAsync(
                new ImapConnectionSettings(host, request.Port, username, request.Password), cancellationToken);
        }
        catch (MailboxConnectionException)
        {
            return BadRequest(new { error = "Unable to connect to the mailbox using TLS." });
        }

        mailbox.Name = name;
        mailbox.Host = host;
        mailbox.Port = request.Port;
        mailbox.Username = username;
        mailbox.SyncFromDate = request.SyncFromDate ?? mailbox.SyncFromDate;
        database.MailboxGroupAssignments.RemoveRange(mailbox.GroupAssignments);
        mailbox.GroupAssignments = groupIds.Select(groupId => new MailboxGroupAssignment
        {
            MailboxId = mailboxId,
            CategoryGroupId = groupId,
        }).ToList();
        await database.SaveChangesAsync(cancellationToken);
        return NoContent();
    }

    [HttpDelete("{mailboxId:guid}")]
    public async Task<IActionResult> DeleteMailbox(Guid mailboxId, CancellationToken cancellationToken)
    {
        if (mailboxId != currentMailbox.RequireMailboxId())
        {
            return NotFound();
        }
        await using var transaction = await database.Database.BeginTransactionAsync(
            System.Data.IsolationLevel.Serializable, cancellationToken);
        if (!await database.Mailboxes.AnyAsync(item => item.Id == mailboxId, cancellationToken))
        {
            return NotFound();
        }
        if (await database.SyncJobs.AnyAsync(job => job.MailboxId == mailboxId &&
            (job.Status == SyncJobStatus.Queued || job.Status == SyncJobStatus.Running), cancellationToken))
        {
            return Conflict(new { error = "Wait for the mailbox job to finish before deleting it." });
        }
        await database.EmailLabels.Where(label =>
            label.EmailMessage.MailboxId == mailboxId ||
            label.Category.CategoryGroup.MailboxId == mailboxId).ExecuteDeleteAsync(cancellationToken);
        await database.Categories.Where(category =>
            category.CategoryGroup.MailboxId == mailboxId).ExecuteDeleteAsync(cancellationToken);
        await database.CategoryGroups.Where(group => group.MailboxId == mailboxId).ExecuteDeleteAsync(cancellationToken);
        await database.Mailboxes.Where(item => item.Id == mailboxId).ExecuteDeleteAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return NoContent();
    }

    [HttpPost("{mailboxId:guid}/sync")]
    public Task<ActionResult<MailboxSyncResponse>> SyncMailbox(
        Guid mailboxId, MailboxSyncRequest request, CancellationToken cancellationToken) =>
        EnqueueAsync(mailboxId, request.Password, SyncJobType.Sync, cancellationToken);

    [HttpPost("{mailboxId:guid}/resync-all")]
    public Task<ActionResult<MailboxSyncResponse>> ResyncAllMailbox(
        Guid mailboxId, MailboxSyncRequest request, CancellationToken cancellationToken) =>
        EnqueueAsync(mailboxId, request.Password, SyncJobType.ResyncAll, cancellationToken);

    private async Task<ActionResult<MailboxSyncResponse>> EnqueueAsync(
        Guid mailboxId, string password, SyncJobType type, CancellationToken cancellationToken)
    {
        if (mailboxId != currentMailbox.RequireMailboxId() ||
            !await database.Mailboxes.AnyAsync(item => item.Id == mailboxId, cancellationToken))
        {
            return NotFound();
        }
        try
        {
            var jobId = await jobQueue.EnqueueAsync(mailboxId, password, type, cancellationToken);
            return Accepted($"/api/sync-jobs/{jobId}", new MailboxSyncResponse(jobId));
        }
        catch (ActiveMailboxJobException exception)
        {
            return Conflict(new { error = exception.Message, activeJobId = exception.ActiveJobId });
        }
    }

    private const string FutureSyncFromDateError = "Sync from date cannot be in the future.";

    private static bool IsInFuture(DateOnly? date) =>
        date > DateOnly.FromDateTime(DateTime.UtcNow);

    private static MailboxResponse ToResponse(Mailbox mailbox) =>
        new(mailbox.Id, mailbox.Name, mailbox.Host, mailbox.Port, mailbox.Username,
            mailbox.GroupAssignments.Select(assignment => assignment.CategoryGroupId).ToArray(),
            mailbox.SyncFromDate);
}
