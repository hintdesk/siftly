using Hintdesk.Siftly.Api.Models;
using Hintdesk.Siftly.Api.Services;

namespace Hintdesk.Siftly.Api.Tests.Mail;

public sealed class TestImapMailboxClient : IImapMailboxClient
{
    public ImapFetchResult LatestResult { get; set; } = new(1, []);
    public ImapFetchResult NewResult { get; set; } = new(1, []);
    public ImapFetchResult AllResult { get; set; } = new(1, []);
    public int? FailAllAfterBatches { get; set; }
    public List<int> AllBatchSizes { get; } = [];
    public bool BlockFetch { get; set; }
    public int? LastLatestLimit { get; private set; }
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

    public async Task<ImapFetchResult> FetchLatestAsync(
        ImapConnectionSettings connection,
        int limit,
        CancellationToken cancellationToken)
    {
        FetchedConnection = connection;
        LastLatestLimit = limit;
        FetchStarted.TrySetResult();
        if (BlockFetch)
        {
            await ReleaseFetch.Task.WaitAsync(cancellationToken);
        }

        return new ImapFetchResult(
            LatestResult.UidValidity,
            LatestResult.Messages.TakeLast(limit).ToArray());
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

    public async Task<long> FetchAllBatchesAsync(
        ImapConnectionSettings connection,
        int batchSize,
        Func<long, IReadOnlyList<ImapEmail>, CancellationToken, Task> processBatch,
        CancellationToken cancellationToken)
    {
        FetchedConnection = connection;
        foreach (var batch in AllResult.Messages.Chunk(batchSize))
        {
            if (AllBatchSizes.Count == FailAllAfterBatches)
            {
                throw new InvalidOperationException("IMAP fetch failed.");
            }
            AllBatchSizes.Add(batch.Length);
            await processBatch(AllResult.UidValidity, batch, cancellationToken);
        }
        return AllResult.UidValidity;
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
