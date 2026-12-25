using System.Security.Cryptography;
using Microsoft.AspNetCore.DataProtection;

namespace Hintdesk.Siftly.Api.Services;

public sealed class MailboxSessionTokens(IDataProtectionProvider provider)
{
    private readonly ITimeLimitedDataProtector _protector = provider
        .CreateProtector("Hintdesk.Siftly.MailboxSession.v1")
        .ToTimeLimitedDataProtector();

    public string Issue(Guid mailboxId) =>
        _protector.Protect(mailboxId.ToString("D"), TimeSpan.FromHours(8));

    public bool TryValidate(string token, out Guid mailboxId)
    {
        mailboxId = Guid.Empty;
        try
        {
            return Guid.TryParse(_protector.Unprotect(token), out mailboxId);
        }
        catch (CryptographicException)
        {
            return false;
        }
    }
}
