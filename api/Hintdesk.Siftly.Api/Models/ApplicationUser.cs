using Microsoft.AspNetCore.Identity;

namespace Hintdesk.Siftly.Api.Models;

public sealed class ApplicationUser : IdentityUser
{
    public string DisplayName { get; set; } = string.Empty;
    public string? FoundryEndpoint { get; set; }
    public string? FoundryDeploymentName { get; set; }
    public string? FoundryEncryptedApiKey { get; set; }
    public ICollection<Mailbox> Mailboxes { get; set; } = new List<Mailbox>();
    public ICollection<CategoryGroup> CategoryGroups { get; set; } = new List<CategoryGroup>();
}
