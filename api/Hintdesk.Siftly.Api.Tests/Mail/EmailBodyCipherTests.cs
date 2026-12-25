using System.Security.Cryptography;
using Hintdesk.Siftly.Api.Models;
using Hintdesk.Siftly.Api.Services;

namespace Hintdesk.Siftly.Api.Tests.Mail;

public sealed class EmailBodyCipherTests
{
    [Fact]
    public void ClassificationRejectsUnencryptedBody()
    {
        using var cipher = new EmailBodyCipher(Guid.NewGuid(), "mailbox-password");
        var email = new EmailMessage { TextBody = "not encrypted" };

        Assert.ThrowsAny<CryptographicException>(() => cipher.ForClassification(email));
    }

    [Fact]
    public void EncryptsAndAuthenticatesBodyForMailboxAndEmail()
    {
        var mailboxId = Guid.NewGuid();
        var emailId = Guid.NewGuid();
        using var cipher = new EmailBodyCipher(mailboxId, "mailbox-password");
        var first = cipher.Encrypt(emailId, "A private email");
        var second = cipher.Encrypt(emailId, "A private email");

        Assert.DoesNotContain("A private email", first);
        Assert.NotEqual(first, second);
        Assert.Equal("A private email", cipher.Decrypt(emailId, first));
        Assert.ThrowsAny<CryptographicException>(() => cipher.Decrypt(Guid.NewGuid(), first));
        using var wrongPassword = new EmailBodyCipher(mailboxId, "different-password");
        Assert.ThrowsAny<CryptographicException>(() => wrongPassword.Decrypt(emailId, first));
    }
}
