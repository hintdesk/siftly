using System.Collections.Concurrent;

namespace Hintdesk.Siftly.Api.Services;

public sealed class TransientJobCredentials
{
    private readonly ConcurrentDictionary<Guid, Entry> _entries = new();
    public Guid WorkerId { get; } = Guid.NewGuid();

    public void Add(Guid jobId, string password)
    {
        if (!_entries.TryAdd(jobId, new Entry(password, DateTimeOffset.UtcNow)))
        {
            throw new InvalidOperationException("Credentials already exist for this job.");
        }
    }

    public bool TryTake(Guid jobId, out string password)
    {
        if (_entries.TryRemove(jobId, out var entry))
        {
            password = entry.Password;
            return true;
        }
        password = string.Empty;
        return false;
    }

    public void Remove(Guid jobId) => _entries.TryRemove(jobId, out _);

    public Guid[] JobIds() => _entries.Keys.ToArray();

    public void Prune(IReadOnlySet<Guid> activeJobIds)
    {
        var cutoff = DateTimeOffset.UtcNow.AddMinutes(-5);
        foreach (var (jobId, entry) in _entries)
        {
            if (entry.CreatedAt < cutoff && !activeJobIds.Contains(jobId))
            {
                _entries.TryRemove(jobId, out _);
            }
        }
    }

    private sealed record Entry(string Password, DateTimeOffset CreatedAt);
}
