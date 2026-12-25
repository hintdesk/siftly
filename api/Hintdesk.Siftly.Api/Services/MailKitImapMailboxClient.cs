using System.Net.Sockets;
using MailKit;
using MailKit.Net.Imap;
using MailKit.Search;
using MailKit.Security;
using MimeKit;

namespace Hintdesk.Siftly.Api.Services;

public sealed class MailKitImapMailboxClient : IImapMailboxClient
{
    public async Task TestConnectionAsync(
        ImapConnectionSettings connection,
        CancellationToken cancellationToken)
    {
        using var client = await ConnectAsync(connection, cancellationToken);
        await DisconnectAsync(client, cancellationToken);
    }

    public async Task<ImapFetchResult> FetchLatestAsync(
        ImapConnectionSettings connection,
        int limit,
        CancellationToken cancellationToken)
    {
        if (limit < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(limit));
        }

        using var client = await ConnectAsync(connection, cancellationToken);
        try
        {
            var inbox = client.Inbox;
            if (limit == 0 || inbox.Count == 0)
            {
                return new ImapFetchResult(inbox.UidValidity, []);
            }

            var startIndex = Math.Max(0, inbox.Count - limit);
            var summaries = await inbox.FetchAsync(
                startIndex,
                inbox.Count - 1,
                MessageSummaryItems.UniqueId,
                cancellationToken);
            var messages = await DownloadMessagesAsync(inbox, summaries, cancellationToken);
            return new ImapFetchResult(inbox.UidValidity, messages);
        }
        finally
        {
            await DisconnectAsync(client, cancellationToken);
        }
    }

    public async Task<ImapFetchResult> FetchNewAsync(
        ImapConnectionSettings connection,
        MailboxCursor cursor,
        CancellationToken cancellationToken)
    {
        using var client = await ConnectAsync(connection, cancellationToken);
        try
        {
            var inbox = client.Inbox;
            if (inbox.Count == 0)
            {
                return new ImapFetchResult(inbox.UidValidity, []);
            }

            IList<IMessageSummary> summaries;
            if (cursor.UidValidity != inbox.UidValidity || cursor.LastUid is null)
            {
                summaries = await FetchAllSummariesAsync(inbox, cancellationToken);
            }
            else if (cursor.LastUid == uint.MaxValue)
            {
                summaries = [];
            }
            else
            {
                var firstUid = new UniqueId(cursor.LastUid.Value + 1);
                var uniqueIds = await inbox.SearchAsync(
                    SearchQuery.Uids(new UniqueIdRange(firstUid, UniqueId.MaxValue)),
                    cancellationToken);
                summaries = uniqueIds.Count == 0
                    ? []
                    : await inbox.FetchAsync(uniqueIds, MessageSummaryItems.UniqueId, cancellationToken);
            }

            return new ImapFetchResult(
                inbox.UidValidity,
                await DownloadMessagesAsync(inbox, summaries, cancellationToken));
        }
        finally
        {
            await DisconnectAsync(client, cancellationToken);
        }
    }

    public async Task<long> FetchAllBatchesAsync(
        ImapConnectionSettings connection,
        int batchSize,
        Func<long, IReadOnlyList<ImapEmail>, CancellationToken, Task> processBatch,
        CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(batchSize);
        ArgumentNullException.ThrowIfNull(processBatch);
        using var client = await ConnectAsync(connection, cancellationToken);
        try
        {
            var inbox = client.Inbox;
            var uidValidity = inbox.UidValidity;
            var uids = await inbox.SearchAsync(SearchQuery.All, cancellationToken);
            foreach (var batch in uids.OrderBy(uid => uid.Id).Chunk(batchSize))
            {
                var messages = await DownloadBatchAsync((IImapFolder)inbox, batch, cancellationToken);
                await processBatch(uidValidity, messages, cancellationToken);
            }
            var currentUids = await inbox.SearchAsync(SearchQuery.All, cancellationToken);
            if (inbox.UidValidity != uidValidity || !uids.ToHashSet().SetEquals(currentUids))
            {
                throw new InvalidOperationException("The mailbox changed during download.");
            }
            return uidValidity;
        }
        finally
        {
            await DisconnectAsync(client, cancellationToken);
        }
    }

    private static async Task<ImapClient> ConnectAsync(
        ImapConnectionSettings connection,
        CancellationToken cancellationToken)
    {
        var client = new ImapClient();
        try
        {
            var socketOptions = connection.Port == 993
                ? SecureSocketOptions.SslOnConnect
                : SecureSocketOptions.StartTls;
            await client.ConnectAsync(
                connection.Host,
                connection.Port,
                socketOptions,
                cancellationToken);
            await client.AuthenticateAsync(
                connection.Username,
                connection.Password,
                cancellationToken);
            await client.Inbox.OpenAsync(FolderAccess.ReadOnly, cancellationToken);
            return client;
        }
        catch (OperationCanceledException)
        {
            client.Dispose();
            throw;
        }
        catch (Exception exception) when (
            exception is ProtocolException or CommandException or IOException or SocketException or
                System.Security.Authentication.AuthenticationException or
                MailKit.Security.AuthenticationException)
        {
            client.Dispose();
            throw new MailboxConnectionException("Unable to connect to the mailbox using TLS.", exception);
        }
    }

    private static async Task DisconnectAsync(ImapClient client, CancellationToken cancellationToken)
    {
        if (client.IsConnected)
        {
            await client.DisconnectAsync(true, cancellationToken);
        }
    }

    private static async Task<IList<IMessageSummary>> FetchAllSummariesAsync(
        IMailFolder inbox,
        CancellationToken cancellationToken) =>
        inbox.Count == 0
            ? []
            : await inbox.FetchAsync(
                0,
                inbox.Count - 1,
                MessageSummaryItems.UniqueId,
                cancellationToken);

    private static async Task<IReadOnlyList<ImapEmail>> DownloadMessagesAsync(
        IMailFolder inbox,
        IEnumerable<IMessageSummary> summaries,
        CancellationToken cancellationToken)
    {
        var messages = new List<ImapEmail>();
        foreach (var batch in summaries.OrderBy(item => item.UniqueId.Id).Chunk(100))
        {
            messages.AddRange(await DownloadBatchAsync(
                (IImapFolder)inbox, batch.Select(summary => summary.UniqueId).ToArray(), cancellationToken));
        }

        return messages;
    }

    private static async Task<IReadOnlyList<ImapEmail>> DownloadBatchAsync(
        IImapFolder inbox,
        IReadOnlyList<UniqueId> uids,
        CancellationToken cancellationToken)
    {
        var messages = new List<ImapEmail>(uids.Count);
        await inbox.GetStreamsAsync(uids.ToArray(), async (_, _, uid, stream, token) =>
        {
            var message = await MimeMessage.LoadAsync(stream, token);
            messages.Add(ToImapEmail(uid.Id, message));
        }, cancellationToken);
        if (messages.Count != uids.Count ||
            !messages.Select(message => message.Uid).ToHashSet().SetEquals(uids.Select(uid => uid.Id)))
        {
            throw new InvalidOperationException("The mailbox changed while messages were being downloaded.");
        }
        return messages.OrderBy(message => message.Uid).ToArray();
    }

    private static ImapEmail ToImapEmail(uint uid, MimeMessage message) =>
        new(
            uid,
            message.MessageId,
            message.From.Mailboxes.FirstOrDefault()?.Address ?? message.From.ToString(),
            message.Subject ?? string.Empty,
            message.Date,
            message.TextBody ?? message.HtmlBody ?? string.Empty);
}
