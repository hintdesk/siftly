using System.Security.Claims;
using Microsoft.AspNetCore.Http;

namespace Hintdesk.Siftly.Api.Services;

public sealed class CurrentUser(IHttpContextAccessor httpContextAccessor)
{
    public string RequireUserId()
    {
        var principal = httpContextAccessor.HttpContext?.User;
        if (principal?.Identity?.IsAuthenticated != true)
        {
            throw new UnauthorizedAccessException("An authenticated user is required.");
        }

        return principal.FindFirstValue(ClaimTypes.NameIdentifier)
            ?? throw new UnauthorizedAccessException("The authenticated user has no identifier.");
    }
}
