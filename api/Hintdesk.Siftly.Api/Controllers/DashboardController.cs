using Hintdesk.Siftly.Api.Contracts;
using Hintdesk.Siftly.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using System.Security.Cryptography;

namespace Hintdesk.Siftly.Api.Controllers;

[ApiController]
[Authorize]
[Route("api/dashboard")]
public sealed class DashboardController(DashboardService dashboard) : ControllerBase
{
    [HttpGet("mailboxes/{mailboxId:guid}/categories")]
    public async Task<ActionResult<MailboxCategoryDashboardResponse>> GetMailboxCategories(
        Guid mailboxId,
        CancellationToken cancellationToken)
    {
        var result = await dashboard.GetMailboxCategoriesAsync(mailboxId, cancellationToken);
        return result is null ? NotFound() : Ok(result);
    }

    [HttpPost("mailboxes/{mailboxId:guid}/categories/{categoryId:guid}/emails")]
    public async Task<ActionResult<CategoryEmailPage>> GetCategoryEmails(
        Guid mailboxId,
        Guid categoryId,
        MailboxSyncRequest request,
        [FromQuery] int page = 1,
        CancellationToken cancellationToken = default)
    {
        if (page < 1 || page > (int.MaxValue / 10))
        {
            return BadRequest(new { error = "Page is out of range." });
        }

        try
        {
            var result = await dashboard.GetCategoryEmailsAsync(
                mailboxId, categoryId, page, request.Password, cancellationToken);
            return result is null ? NotFound() : Ok(result);
        }
        catch (CryptographicException)
        {
            return Conflict(new { error = "Unable to decrypt email bodies. Run Resync-all with the current mailbox password." });
        }
    }
}
