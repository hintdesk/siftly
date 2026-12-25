using Hintdesk.Siftly.Api.Data;
using Hintdesk.Siftly.Api.Models;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Hintdesk.Siftly.Api.Tests.Data;

public sealed class DatabaseInitializerPostgresTests
{
    [PostgresFact]
    public async Task RemovesObsoleteBodyEncryptionColumnWithoutRemovingMessages()
    {
        var connectionString = Environment.GetEnvironmentVariable("SIFTLY_TEST_POSTGRES_CONNECTION")!;
        var schema = $"siftly_test_{Guid.NewGuid():N}";
        await using var admin = new NpgsqlConnection(connectionString);
        await admin.OpenAsync();
        await using (var command = new NpgsqlCommand($"""CREATE SCHEMA "{schema}" """, admin))
        {
            await command.ExecuteNonQueryAsync();
        }

        try
        {
            var builder = new NpgsqlConnectionStringBuilder(connectionString) { SearchPath = schema };
            var options = new DbContextOptionsBuilder<ApplicationDbContext>()
                .UseNpgsql(builder.ConnectionString)
                .Options;
            await using var database = new ApplicationDbContext(options);
            await DatabaseInitializer.InitializeAsync(database);
            await database.Database.ExecuteSqlRawAsync(
                """ALTER TABLE "EmailMessages" ADD COLUMN "IsBodyEncrypted" boolean NOT NULL DEFAULT false""");

            var mailbox = new Mailbox { Name = "Primary", Host = "imap.example.test", Port = 993, Username = "owner" };
            database.EmailMessages.Add(new EmailMessage
            {
                Mailbox = mailbox,
                UidValidity = 1,
                ImapUid = 1,
                Subject = "Subject",
                Sender = "sender@example.test",
                ReceivedAt = DateTimeOffset.UtcNow,
                TextBody = "encrypted body",
            });
            await database.SaveChangesAsync();

            await DatabaseInitializer.InitializeAsync(database);
            await DatabaseInitializer.InitializeAsync(database);

            await using var check = new NpgsqlCommand(
                """
                SELECT EXISTS (
                    SELECT 1 FROM information_schema.columns
                    WHERE table_schema = @schema AND table_name = 'EmailMessages'
                      AND column_name = 'IsBodyEncrypted')
                """, admin);
            check.Parameters.AddWithValue("schema", schema);
            Assert.False((bool)(await check.ExecuteScalarAsync())!);
            Assert.Equal("encrypted body", (await database.EmailMessages.AsNoTracking().SingleAsync()).TextBody);
        }
        finally
        {
            await using var cleanup = new NpgsqlCommand($"""DROP SCHEMA "{schema}" CASCADE""", admin);
            await cleanup.ExecuteNonQueryAsync();
        }
    }

    private sealed class PostgresFactAttribute : FactAttribute
    {
        public PostgresFactAttribute()
        {
            if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("SIFTLY_TEST_POSTGRES_CONNECTION")))
            {
                Skip = "Set SIFTLY_TEST_POSTGRES_CONNECTION to run PostgreSQL integration tests.";
            }
        }
    }
}
