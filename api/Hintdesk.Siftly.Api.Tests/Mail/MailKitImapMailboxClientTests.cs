using Hintdesk.Siftly.Api.Services;

namespace Hintdesk.Siftly.Api.Tests.Mail;

public class MailKitImapMailboxClientTests
{
    [Fact]
    public void DownloadedBatchSkipsMessagesExpungedDuringDownload()
    {
        var downloaded = new[] { Email(3), Email(1) };

        var result = MailKitImapMailboxClient.CheckDownloadedBatch([1, 2, 3], downloaded);

        Assert.Equal([1u, 3u], result.Select(message => message.Uid));
    }

    [Fact]
    public void DownloadedBatchRejectsUnrequestedMessages()
    {
        Assert.Throws<InvalidOperationException>(() =>
            MailKitImapMailboxClient.CheckDownloadedBatch([1, 2], [Email(1), Email(9)]));
    }

    private static ImapEmail Email(uint uid) =>
        new(uid, null, "sender@example.test", "Subject", DateTimeOffset.UtcNow, "Body");
}
