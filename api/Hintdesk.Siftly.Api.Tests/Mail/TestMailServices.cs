using Hintdesk.Siftly.Api.Models;
using Hintdesk.Siftly.Api.Services;

namespace Hintdesk.Siftly.Api.Tests.Mail;

public sealed class TestImapMailboxClient : IImapMailboxClient
{
    public ImapFetchResult NewResult { get; set; } = new(1, []);
    public ImapFetchResult SinceResult { get; set; } = new(1, []);
    public int? FailSinceAfterBatches { get; set; }
    public List<int> SinceBatchSizes { get; } = [];
    public Func<ImapBatch, Task>? BeforeSinceBatch { get; set; }
    public bool BlockFetch { get; set; }
    public DateOnly? LastSince { get; private set; }
    public MailboxCursor? LastCursor { get; private set; }
    public ImapConnectionSettings? TestedConnection { get; private set; }
    public ImapConnectionSettings? FetchedConnection { get; private set; }
    public TaskCompletionSource FetchStarted { get; } =
        new(TaskCreationOptions.RunContinuationsAsynchronously);
    public TaskCompletionSource ReleaseFetch { get; } =
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    public Task TestConnectionAsync(
        ImapConnectionSettings connection,
        CancellationToken cancellationToken)
    {
        TestedConnection = connection;
        return Task.CompletedTask;
    }

    public Task<ImapFetchResult> FetchNewAsync(
        ImapConnectionSettings connection,
        MailboxCursor cursor,
        CancellationToken cancellationToken)
    {
        FetchedConnection = connection;
        LastCursor = cursor;
        return Task.FromResult(NewResult);
    }

    public async Task<MailboxCursor> FetchSinceBatchesAsync(
        ImapConnectionSettings connection,
        DateOnly since,
        int batchSize,
        Func<ImapBatch, CancellationToken, Task> processBatch,
        CancellationToken cancellationToken)
    {
        FetchedConnection = connection;
        LastSince = since;
        FetchStarted.TrySetResult();
        if (BlockFetch)
        {
            await ReleaseFetch.Task.WaitAsync(cancellationToken);
        }

        var messages = SinceResult.Messages
            .Where(message => DateOnly.FromDateTime(message.ReceivedAt.UtcDateTime) >= since)
            .OrderBy(message => message.Uid)
            .ToArray();
        foreach (var batch in messages.Chunk(batchSize))
        {
            if (SinceBatchSizes.Count == FailSinceAfterBatches)
            {
                throw new InvalidOperationException("IMAP fetch failed.");
            }
            SinceBatchSizes.Add(batch.Length);
            var imapBatch = new ImapBatch(SinceResult.UidValidity, messages.Length, batch);
            if (BeforeSinceBatch is not null)
            {
                await BeforeSinceBatch(imapBatch);
            }
            await processBatch(imapBatch, cancellationToken);
        }
        return new MailboxCursor(
            SinceResult.UidValidity,
            SinceResult.Messages.Count == 0 ? null : SinceResult.Messages.Max(message => message.Uid));
    }
}

public sealed class TestEmailClassifier(
    Func<EmailMessage, IReadOnlyList<Category>, CancellationToken, Task<IReadOnlyList<CategoryProbability>>> classify)
    : IEmailClassifier
{
    public async Task<IReadOnlyDictionary<Guid, IReadOnlyList<CategoryProbability>>> ClassifyBatchAsync(
        IReadOnlyList<EmailMessage> emails,
        IReadOnlyList<Category> categories,
        CancellationToken cancellationToken)
    {
        var results = new Dictionary<Guid, IReadOnlyList<CategoryProbability>>();
        foreach (var email in emails)
        {
            results.Add(email.Id, await classify(email, categories, cancellationToken));
        }

        return results;
    }

    public Task<IReadOnlyList<CategoryProbability>> ClassifyAsync(
        EmailMessage email,
        IReadOnlyList<Category> categories,
        CancellationToken cancellationToken) =>
        classify(email, categories, cancellationToken);
}
