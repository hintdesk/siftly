using Microsoft.AspNetCore.DataProtection;

namespace Hintdesk.Siftly.Api.Services;

public sealed class FoundrySecretProtector(IDataProtectionProvider provider)
{
    private readonly IDataProtector _protector = provider.CreateProtector("Hintdesk.Siftly.FoundryApiKey.v1");

    public string Protect(string key) => _protector.Protect(key);

    public string Unprotect(string key) => _protector.Unprotect(key);
}
