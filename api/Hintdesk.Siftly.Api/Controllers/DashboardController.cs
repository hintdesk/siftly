using Hintdesk.Siftly.Api.Contracts;
using Hintdesk.Siftly.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Hintdesk.Siftly.Api.Controllers;

[ApiController]
[Authorize(Roles = "User")]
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
}
