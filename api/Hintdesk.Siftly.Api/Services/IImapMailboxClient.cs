namespace Hintdesk.Siftly.Api.Services;

public sealed record ImapConnectionSettings(string Host, int Port, string Username, string Password);

public sealed record MailboxCursor(long? UidValidity, uint? LastUid);

public sealed record ImapEmail(
    uint Uid,
    string? MessageId,
    string Sender,
    string Subject,
    DateTimeOffset ReceivedAt,
    string TextBody);

public sealed record ImapFetchResult(long UidValidity, IReadOnlyList<ImapEmail> Messages);

public interface IImapMailboxClient
{
    Task TestConnectionAsync(ImapConnectionSettings connection, CancellationToken cancellationToken);

    Task<ImapFetchResult> FetchLatestAsync(
        ImapConnectionSettings connection,
        int limit,
        CancellationToken cancellationToken);

    Task<ImapFetchResult> FetchNewAsync(
        ImapConnectionSettings connection,
        MailboxCursor cursor,
        CancellationToken cancellationToken);

    Task<long> FetchAllBatchesAsync(
        ImapConnectionSettings connection,
        int batchSize,
        Func<long, IReadOnlyList<ImapEmail>, CancellationToken, Task> processBatch,
        CancellationToken cancellationToken);
}
