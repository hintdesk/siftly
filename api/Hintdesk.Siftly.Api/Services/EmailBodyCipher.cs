using System.Security.Cryptography;
using System.Text;
using Hintdesk.Siftly.Api.Models;

namespace Hintdesk.Siftly.Api.Services;

public sealed class EmailBodyCipher : IDisposable
{
    private const int NonceLength = 12;
    private const int TagLength = 16;
    private const string VerifierText = "Hintdesk.Siftly.EmailBodyKey.v1";
    private readonly byte[] _key;
    private readonly Guid _mailboxId;

    public EmailBodyCipher(Guid mailboxId, string password)
    {
        ArgumentException.ThrowIfNullOrEmpty(password);
        _mailboxId = mailboxId;
        _key = Rfc2898DeriveBytes.Pbkdf2(
            password, mailboxId.ToByteArray(), 600_000, HashAlgorithmName.SHA256, 32);
    }

    public string Encrypt(Guid emailId, string body)
    {
        var plaintext = Encoding.UTF8.GetBytes(body);
        var data = new byte[NonceLength + TagLength + plaintext.Length];
        var nonce = data.AsSpan(0, NonceLength);
        var tag = data.AsSpan(NonceLength, TagLength);
        RandomNumberGenerator.Fill(nonce);
        try
        {
            using var aes = new AesGcm(_key, TagLength);
            aes.Encrypt(nonce, plaintext, data.AsSpan(NonceLength + TagLength), tag, emailId.ToByteArray());
            return Convert.ToBase64String(data);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plaintext);
        }
    }

    public string Decrypt(Guid emailId, string body)
    {
        byte[] data;
        try
        {
            data = Convert.FromBase64String(body);
        }

        catch (FormatException exception)
        {
            throw new CryptographicException("The encrypted email body is invalid.", exception);
        }
        if (data.Length < NonceLength + TagLength)
        {
            throw new CryptographicException("The encrypted email body is invalid.");
        }

        var plaintext = new byte[data.Length - NonceLength - TagLength];
        try
        {
            using var aes = new AesGcm(_key, TagLength);
            aes.Decrypt(
                data.AsSpan(0, NonceLength),
                data.AsSpan(NonceLength + TagLength),
                data.AsSpan(NonceLength, TagLength),
                plaintext,
                emailId.ToByteArray());
            return Encoding.UTF8.GetString(plaintext);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plaintext);
        }
    }

    public string CreateVerifier() => Encrypt(_mailboxId, VerifierText);

    public bool MatchesVerifier(string verifier)
    {
        try
        {
            return Decrypt(_mailboxId, verifier) == VerifierText;
        }
        catch (CryptographicException)
        {
            return false;
        }
    }

    public EmailMessage ForClassification(EmailMessage email) => new()
    {
        Id = email.Id,
        MailboxId = email.MailboxId,
        UidValidity = email.UidValidity,
        ImapUid = email.ImapUid,
        MessageId = email.MessageId,
        Sender = email.Sender,
        Subject = email.Subject,
        ReceivedAt = email.ReceivedAt,
        TextBody = Decrypt(email.Id, email.TextBody),
        ClassificationStatus = email.ClassificationStatus,
        ImportedAt = email.ImportedAt,
    };

    public void Dispose() => CryptographicOperations.ZeroMemory(_key);
}
