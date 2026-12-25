namespace Hintdesk.Siftly.Api.Services;

public sealed class MailboxBodyPasswordException() : InvalidOperationException(
    "The mailbox password has changed. Run Resync-all to reload encrypted emails.");
