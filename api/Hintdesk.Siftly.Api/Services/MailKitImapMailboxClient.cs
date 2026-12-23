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
        foreach (var summary in summaries.OrderBy(item => item.UniqueId.Id))
        {
            var message = await inbox.GetMessageAsync(summary.UniqueId, cancellationToken);
            messages.Add(ToImapEmail(summary.UniqueId.Id, message));
        }

        return messages;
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
