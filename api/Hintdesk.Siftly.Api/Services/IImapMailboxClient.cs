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

public sealed record ImapBatch(long UidValidity, int TotalCount, IReadOnlyList<ImapEmail> Messages);

public interface IImapMailboxClient
{
    Task TestConnectionAsync(ImapConnectionSettings connection, CancellationToken cancellationToken);

    Task<ImapFetchResult> FetchNewAsync(
        ImapConnectionSettings connection,
        MailboxCursor cursor,
        CancellationToken cancellationToken);

    /// <returns>The inbox UIDVALIDITY and the highest UID that existed when the download started.</returns>
    Task<MailboxCursor> FetchSinceBatchesAsync(
        ImapConnectionSettings connection,
        DateOnly since,
        int batchSize,
        Func<ImapBatch, CancellationToken, Task> processBatch,
        CancellationToken cancellationToken);
}
