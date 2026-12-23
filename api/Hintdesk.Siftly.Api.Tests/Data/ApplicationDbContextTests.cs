using Hintdesk.Siftly.Api.Data;
using Hintdesk.Siftly.Api.Models;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Hintdesk.Siftly.Api.Tests.Data;

public class ApplicationDbContextTests
{
    [Fact]
    public async Task EnforcesUniqueImapUidPerMailbox()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlite(connection)
            .Options;
        await using var context = new ApplicationDbContext(options);
        await context.Database.EnsureCreatedAsync();

        var owner = new ApplicationUser { UserName = "owner", Email = "owner@example.test" };
        context.Users.Add(owner);
        await context.SaveChangesAsync();

        var mailbox = new Mailbox
        {
            OwnerUserId = owner.Id,
            Name = "Primary",
            Host = "imap.example.test",
            Port = 993,
            Username = "owner",
            EncryptedPassword = "ciphertext",
        };
        context.Mailboxes.Add(mailbox);
        await context.SaveChangesAsync();

        context.EmailMessages.Add(new EmailMessage
        {
            MailboxId = mailbox.Id,
            UidValidity = 7,
            ImapUid = 12,
            MessageId = "<first@example.test>",
            Subject = "First",
            Sender = "sender@example.test",
            ReceivedAt = DateTimeOffset.UtcNow,
            TextBody = "First message",
        });
        await context.SaveChangesAsync();

        context.EmailMessages.Add(new EmailMessage
        {
            MailboxId = mailbox.Id,
            UidValidity = 7,
            ImapUid = 12,
            MessageId = "<duplicate@example.test>",
            Subject = "Duplicate",
            Sender = "sender@example.test",
            ReceivedAt = DateTimeOffset.UtcNow,
            TextBody = "Duplicate message",
        });

        await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync());
    }

    [Fact]
    public async Task RelatesGroupsCategoriesAndLabels()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlite(connection)
            .Options;
        await using var context = new ApplicationDbContext(options);
        await context.Database.EnsureCreatedAsync();

        var owner = new ApplicationUser { UserName = "owner", Email = "owner@example.test" };
        context.Users.Add(owner);
        await context.SaveChangesAsync();

        var group = new CategoryGroup { OwnerUserId = owner.Id, Name = "Support" };
        var mailbox = new Mailbox
        {
            OwnerUserId = owner.Id,
            Name = "Primary",
            Host = "imap.example.test",
            Port = 993,
            Username = "owner",
            EncryptedPassword = "ciphertext",
        };
        context.AddRange(group, mailbox);
        await context.SaveChangesAsync();

        var category = new Category { CategoryGroupId = group.Id, Name = "Billing" };
        var email = new EmailMessage
        {
            MailboxId = mailbox.Id,
            UidValidity = 7,
            ImapUid = 12,
            MessageId = "<message@example.test>",
            Subject = "Invoice question",
            Sender = "sender@example.test",
            ReceivedAt = DateTimeOffset.UtcNow,
            TextBody = "Question about an invoice",
        };
        context.AddRange(category, email);
        await context.SaveChangesAsync();

        context.EmailLabels.Add(new EmailLabel
        {
            EmailMessageId = email.Id,
            CategoryId = category.Id,
            Probability = 0.82m,
            ModelName = "Microsoft-Decision-1.1",
        });
        await context.SaveChangesAsync();

        var label = await context.EmailLabels
            .Include(x => x.Category)
            .ThenInclude(x => x.CategoryGroup)
            .SingleAsync();

        Assert.Equal("Billing", label.Category.Name);
        Assert.Equal("Support", label.Category.CategoryGroup.Name);
        Assert.Equal(owner.Id, label.Category.CategoryGroup.OwnerUserId);
    }
}
