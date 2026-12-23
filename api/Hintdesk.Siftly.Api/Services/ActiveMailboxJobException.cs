using Hintdesk.Siftly.Api.Models;

namespace Hintdesk.Siftly.Api.Services;

public sealed class ActiveMailboxJobException(Guid activeJobId, SyncJobType activeJobType)
    : InvalidOperationException($"A {activeJobType} job is already active for this mailbox.")
{
    public Guid ActiveJobId { get; } = activeJobId;

    public SyncJobType ActiveJobType { get; } = activeJobType;
}
