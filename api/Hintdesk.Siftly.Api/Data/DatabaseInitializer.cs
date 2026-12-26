using Microsoft.EntityFrameworkCore;

namespace Hintdesk.Siftly.Api.Data;

public static class DatabaseInitializer
{
    public static async Task InitializeAsync(ApplicationDbContext database, CancellationToken cancellationToken = default)
    {
        if (!database.Database.IsNpgsql())
        {
            await database.Database.EnsureCreatedAsync(cancellationToken);
            return;
        }

        await database.Database.OpenConnectionAsync(cancellationToken);
        try
        {
            await database.Database.ExecuteSqlRawAsync(
                "SELECT pg_advisory_lock(1752391275, 1936287340)", cancellationToken);
            try
            {
                await database.Database.EnsureCreatedAsync(cancellationToken);
                await using var command = database.Database.GetDbConnection().CreateCommand();
                command.CommandText = """
                    SELECT to_regclass('"Mailboxes"') IS NOT NULL
                       AND to_regclass('"CategoryGroups"') IS NOT NULL
                       AND to_regclass('"SyncJobs"') IS NOT NULL
                       AND to_regclass('"AspNetUsers"') IS NULL
                       AND EXISTS (
                           SELECT 1 FROM information_schema.columns
                           WHERE table_schema = current_schema()
                             AND table_name = 'CategoryGroups' AND column_name = 'MailboxId')
                       AND EXISTS (
                           SELECT 1 FROM information_schema.columns
                           WHERE table_schema = current_schema()
                             AND table_name = 'SyncJobs' AND column_name = 'WorkerId')
                       AND NOT EXISTS (
                           SELECT 1 FROM information_schema.columns
                           WHERE table_schema = current_schema()
                             AND table_name = 'Mailboxes' AND column_name = 'EncryptedPassword')
                    """;
                if (await command.ExecuteScalarAsync(cancellationToken) is not true)
                {
                    throw new InvalidOperationException(
                        "The database does not have the mailbox-only schema. Use a new, empty dedicated database.");
                }
                await database.Database.ExecuteSqlRawAsync(
                    """ALTER TABLE "Mailboxes" ADD COLUMN IF NOT EXISTS "BodyKeyVerifier" text""",
                    cancellationToken);
                await database.Database.ExecuteSqlRawAsync(
                    """ALTER TABLE "Mailboxes" ADD COLUMN IF NOT EXISTS "SyncFromDate" date NOT NULL DEFAULT (CURRENT_DATE - 7)""",
                    cancellationToken);
                await database.Database.ExecuteSqlRawAsync(
                    """ALTER TABLE "EmailMessages" DROP COLUMN IF EXISTS "IsBodyEncrypted" """,
                    cancellationToken);
                await database.Database.ExecuteSqlRawAsync(
                    """
                    CREATE TABLE IF NOT EXISTS "ResyncStagedBodies" (
                        "SyncJobId" uuid NOT NULL,
                        "EmailMessageId" uuid NOT NULL,
                        "EncryptedBody" text NOT NULL,
                        CONSTRAINT "PK_ResyncStagedBodies" PRIMARY KEY ("SyncJobId", "EmailMessageId"),
                        CONSTRAINT "FK_ResyncStagedBodies_EmailMessages_EmailMessageId"
                            FOREIGN KEY ("EmailMessageId") REFERENCES "EmailMessages" ("Id") ON DELETE CASCADE
                    )
                    """, cancellationToken);
                await database.Database.ExecuteSqlRawAsync(
                    """CREATE INDEX IF NOT EXISTS "IX_ResyncStagedBodies_EmailMessageId" ON "ResyncStagedBodies" ("EmailMessageId")""",
                    cancellationToken);
            }
            finally
            {
                await database.Database.ExecuteSqlRawAsync(
                    "SELECT pg_advisory_unlock(1752391275, 1936287340)", CancellationToken.None);
            }
        }
        finally
        {
            await database.Database.CloseConnectionAsync();
        }
    }
}
