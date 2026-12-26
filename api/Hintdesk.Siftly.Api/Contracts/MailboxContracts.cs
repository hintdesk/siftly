using System.ComponentModel.DataAnnotations;

namespace Hintdesk.Siftly.Api.Contracts;

public sealed record PublicMailboxResponse(Guid Id, string Name);

public sealed record UnlockMailboxRequest(
    [param: Required, StringLength(1024, MinimumLength = 1)] string Password);

public sealed record UnlockMailboxResponse(string Token);

public sealed record MailboxRequest(
    [param: Required, StringLength(120, MinimumLength = 1)] string Name,
    [param: Required, StringLength(255, MinimumLength = 1)] string Host,
    [param: Range(1, 65535)] int Port,
    [param: Required, StringLength(320, MinimumLength = 1)] string Username,
    [param: Required, StringLength(1024, MinimumLength = 1)] string Password,
    [param: Required] Guid[] CategoryGroupIds,
    DateOnly? SyncFromDate = null);

public sealed record MailboxResponse(
    Guid Id,
    string Name,
    string Host,
    int Port,
    string Username,
    IReadOnlyList<Guid> CategoryGroupIds,
    DateOnly SyncFromDate);

public sealed record MailboxCreatedResponse(MailboxResponse Mailbox, string Token, Guid InitialJobId);

public sealed record MailboxSyncResponse(Guid JobId);

public sealed record MailboxSyncRequest(
    [param: Required, StringLength(1024, MinimumLength = 1)] string Password);
