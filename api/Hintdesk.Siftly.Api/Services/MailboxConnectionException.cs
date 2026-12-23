namespace Hintdesk.Siftly.Api.Services;

public sealed class MailboxConnectionException(string message, Exception innerException)
    : Exception(message, innerException)
{
}
