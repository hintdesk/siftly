using System.Security.Claims;
using System.Text.Encodings.Web;
using Hintdesk.Siftly.Api.Data;
using Microsoft.AspNetCore.Authentication;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Hintdesk.Siftly.Api.Services;

public sealed class MailboxAuthenticationHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder,
    MailboxSessionTokens tokens,
    ApplicationDbContext database)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string SchemeName = "Mailbox";

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (!System.Net.Http.Headers.AuthenticationHeaderValue.TryParse(
                Request.Headers.Authorization.ToString(), out var authorization) ||
            !string.Equals(authorization.Scheme, "Bearer", StringComparison.OrdinalIgnoreCase) ||
            string.IsNullOrEmpty(authorization.Parameter))
        {
            return AuthenticateResult.NoResult();
        }

        if (!tokens.TryValidate(authorization.Parameter, out var mailboxId))
        {
            return AuthenticateResult.Fail("Invalid mailbox session.");
        }
        if (!await database.Mailboxes.AsNoTracking().AnyAsync(
            mailbox => mailbox.Id == mailboxId, Context.RequestAborted))
        {
            return AuthenticateResult.Fail("The mailbox no longer exists.");
        }

        var identity = new ClaimsIdentity(
            [new Claim(ClaimTypes.NameIdentifier, mailboxId.ToString("D"))],
            SchemeName);
        return AuthenticateResult.Success(
            new AuthenticationTicket(new ClaimsPrincipal(identity), SchemeName));
    }
}
