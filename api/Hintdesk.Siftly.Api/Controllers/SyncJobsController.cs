using Hintdesk.Siftly.Api.Contracts;
using Hintdesk.Siftly.Api.Data;
using Hintdesk.Siftly.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Hintdesk.Siftly.Api.Controllers;

[ApiController]
[Authorize]
[Route("api/sync-jobs")]
public sealed class SyncJobsController(
    ApplicationDbContext database,
    CurrentMailbox currentMailbox) : ControllerBase
{
    [HttpGet("{jobId:guid}")]
    public async Task<ActionResult<SyncJobResponse>> GetJob(Guid jobId)
    {
        var mailboxId = currentMailbox.RequireMailboxId();
        var job = await database.SyncJobs
            .Where(item => item.Id == jobId && item.MailboxId == mailboxId)
            .Select(item => new SyncJobResponse(
                item.Id,
                item.MailboxId,
                item.Type,
                item.Status,
                item.CompletedItems,
                item.TotalItems,
                item.CreatedAt,
                item.StartedAt,
                item.CompletedAt,
                item.ErrorSummary))
            .SingleOrDefaultAsync();

        return job is null ? NotFound() : Ok(job);
    }
}
