using Microsoft.AspNetCore.DataProtection;

namespace Hintdesk.Siftly.Api.Services;

public sealed class MailboxSecretProtector
{
    private readonly IDataProtector _protector;

    public MailboxSecretProtector(IDataProtectionProvider provider)
    {
        _protector = provider.CreateProtector("Hintdesk.Siftly.MailboxPassword.v1");
    }

    public string Protect(string password) => _protector.Protect(password);

    public string Unprotect(string password) => _protector.Unprotect(password);
}
