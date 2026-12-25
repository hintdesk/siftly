using System.Security.Claims;

namespace Hintdesk.Siftly.Api.Services;

public sealed class CurrentMailbox(IHttpContextAccessor accessor)
{
    public Guid RequireMailboxId()
    {
        var user = accessor.HttpContext?.User;
        if (user?.Identity?.IsAuthenticated != true ||
            !Guid.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier), out var mailboxId))
        {
            throw new UnauthorizedAccessException("An authenticated mailbox session is required.");
        }
        return mailboxId;
    }
}
