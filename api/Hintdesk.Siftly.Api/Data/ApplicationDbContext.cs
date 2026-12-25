using Hintdesk.Siftly.Api.Models;
using Microsoft.EntityFrameworkCore;

namespace Hintdesk.Siftly.Api.Data;

public sealed class ApplicationDbContext(DbContextOptions<ApplicationDbContext> options)
    : DbContext(options)
{
    public DbSet<Mailbox> Mailboxes => Set<Mailbox>();
    public DbSet<CategoryGroup> CategoryGroups => Set<CategoryGroup>();
    public DbSet<Category> Categories => Set<Category>();
    public DbSet<MailboxGroupAssignment> MailboxGroupAssignments => Set<MailboxGroupAssignment>();
    public DbSet<EmailMessage> EmailMessages => Set<EmailMessage>();
    public DbSet<EmailLabel> EmailLabels => Set<EmailLabel>();
    public DbSet<SyncJob> SyncJobs => Set<SyncJob>();
    public DbSet<ResyncStagedLabel> ResyncStagedLabels => Set<ResyncStagedLabel>();
    public DbSet<ResyncStagedBody> ResyncStagedBodies => Set<ResyncStagedBody>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);

        builder.Entity<Mailbox>(entity =>
        {
            entity.Property(x => x.Name).HasMaxLength(120).IsRequired();
            entity.Property(x => x.Host).HasMaxLength(255).IsRequired();
            entity.Property(x => x.Username).HasMaxLength(320).IsRequired();
            entity.Property(x => x.FoundryEndpoint).HasMaxLength(2048);
            entity.Property(x => x.FoundryDeploymentName).HasMaxLength(128);
            entity.HasIndex(x => x.Name).IsUnique();
        });

        builder.Entity<CategoryGroup>(entity =>
        {
            entity.Property(x => x.Name).HasMaxLength(120).IsRequired();
            entity.HasIndex(x => new { x.MailboxId, x.Name }).IsUnique();
            entity.HasOne(x => x.Mailbox)
                .WithMany(x => x.CategoryGroups)
                .HasForeignKey(x => x.MailboxId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<Category>(entity =>
        {
            entity.Property(x => x.Name).HasMaxLength(120).IsRequired();
            entity.Property(x => x.Description).HasMaxLength(500);
            entity.HasIndex(x => new { x.CategoryGroupId, x.Name }).IsUnique();
            entity.HasOne(x => x.CategoryGroup)
                .WithMany(x => x.Categories)
                .HasForeignKey(x => x.CategoryGroupId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<MailboxGroupAssignment>(entity =>
        {
            entity.HasKey(x => new { x.MailboxId, x.CategoryGroupId });
            entity.HasOne(x => x.Mailbox)
                .WithMany(x => x.GroupAssignments)
                .HasForeignKey(x => x.MailboxId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(x => x.CategoryGroup)
                .WithMany(x => x.MailboxAssignments)
                .HasForeignKey(x => x.CategoryGroupId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<EmailMessage>(entity =>
        {
            entity.Property(x => x.Sender).HasMaxLength(320).IsRequired();
            entity.Property(x => x.Subject).HasMaxLength(998).IsRequired();
            entity.Property(x => x.MessageId).HasMaxLength(998);
            entity.Property(x => x.ClassificationError).HasMaxLength(1000);
            entity.HasIndex(x => new { x.MailboxId, x.UidValidity, x.ImapUid }).IsUnique();
            entity.HasOne(x => x.Mailbox)
                .WithMany(x => x.EmailMessages)
                .HasForeignKey(x => x.MailboxId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<EmailLabel>(entity =>
        {
            entity.HasKey(x => new { x.EmailMessageId, x.CategoryId });
            entity.Property(x => x.Probability).HasPrecision(9, 8);
            entity.Property(x => x.ModelName).HasMaxLength(120).IsRequired();
            entity.HasOne(x => x.EmailMessage)
                .WithMany(x => x.Labels)
                .HasForeignKey(x => x.EmailMessageId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(x => x.Category)
                .WithMany(x => x.EmailLabels)
                .HasForeignKey(x => x.CategoryId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<SyncJob>(entity =>
        {
            entity.Property(x => x.ErrorSummary).HasMaxLength(1000);
            entity.HasIndex(x => new { x.MailboxId, x.Status });
            entity.HasIndex(x => x.Status);
            entity.HasOne(x => x.Mailbox)
                .WithMany(x => x.SyncJobs)
                .HasForeignKey(x => x.MailboxId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<ResyncStagedLabel>(entity =>
        {
            entity.HasKey(x => new { x.SyncJobId, x.EmailMessageId, x.CategoryId });
            entity.Property(x => x.Probability).HasPrecision(9, 8);
            entity.Property(x => x.ModelName).HasMaxLength(120).IsRequired();
            entity.HasOne(x => x.EmailMessage)
                .WithMany()
                .HasForeignKey(x => x.EmailMessageId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<ResyncStagedBody>(entity =>
        {
            entity.HasKey(x => new { x.SyncJobId, x.EmailMessageId });
            entity.Property(x => x.EncryptedBody).IsRequired();
            entity.HasOne(x => x.EmailMessage)
                .WithMany()
                .HasForeignKey(x => x.EmailMessageId)
                .OnDelete(DeleteBehavior.Cascade);
        });
    }
}
