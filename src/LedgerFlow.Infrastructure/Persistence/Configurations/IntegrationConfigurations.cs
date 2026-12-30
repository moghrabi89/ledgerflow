using LedgerFlow.Domain.Entities;
using LedgerFlow.Domain.Integrations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace LedgerFlow.Infrastructure.Persistence.Configurations;

public sealed class IntegrationInboxMessageConfiguration
    : IEntityTypeConfiguration<IntegrationInboxMessage>
{
    public void Configure(EntityTypeBuilder<IntegrationInboxMessage> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("InboxMessage", "integration", table =>
        {
            table.HasCheckConstraint(
                "CK_IntegrationInboxMessage_ContractVersion",
                "[ContractMajor] >= 0 AND [ContractMinor] >= 0");
            table.HasCheckConstraint(
                "CK_IntegrationInboxMessage_IdentityHash",
                "LEN([IdentityKeySha256]) = 64");
            table.HasCheckConstraint(
                "CK_IntegrationInboxMessage_Payload",
                "DATALENGTH([Payload]) > 0 AND LEN([PayloadHashSha256]) = 64");
            table.HasCheckConstraint(
                "CK_IntegrationInboxMessage_Status",
                "[Status] BETWEEN 0 AND 4");
            table.HasCheckConstraint(
                "CK_IntegrationInboxMessage_ProcessingState",
                "([Status] IN (0, 1) AND [ProcessedAtUtc] IS NULL) OR ([Status] IN (2, 3, 4) AND [ProcessedAtUtc] IS NOT NULL)");
            table.HasCheckConstraint(
                "CK_IntegrationInboxMessage_FailureState",
                "([Status] IN (0, 1, 2) AND [FailureCode] IS NULL) OR ([Status] IN (3, 4) AND [FailureCode] IS NOT NULL)");
        });

        builder.HasKey(x => x.Id);
        builder.HasIndex(x => new { x.CompanyId, x.SystemKey, x.IdentityKeySha256 }).IsUnique();
        builder.HasIndex(x => new { x.CompanyId, x.CorrelationId });
        builder.HasIndex(x => new { x.CompanyId, x.Status, x.ReceivedAtUtc });

        builder.Property(x => x.SystemKey)
            .HasMaxLength(64)
            .UseCollation(DatabaseTextSemantics.BusinessCodeCollation);
        builder.Property(x => x.ExternalId)
            .HasMaxLength(512)
            .UseCollation(DatabaseTextSemantics.BusinessCodeCollation);
        builder.Property(x => x.IdentityKeySha256)
            .HasMaxLength(64)
            .UseCollation(DatabaseTextSemantics.BusinessCodeCollation);
        builder.Property(x => x.Payload).HasColumnType("varbinary(max)");
        builder.Property(x => x.PayloadHashSha256)
            .HasMaxLength(64)
            .UseCollation(DatabaseTextSemantics.BusinessCodeCollation);
        builder.Property(x => x.FailureCode)
            .HasMaxLength(64)
            .UseCollation(DatabaseTextSemantics.BusinessCodeCollation);
        builder.Property(x => x.ReceivedAtUtc)
            .HasColumnType("datetime2(7)")
            .HasDefaultValueSql("SYSUTCDATETIME()");
        builder.Property(x => x.ProcessedAtUtc).HasColumnType("datetime2(7)");
        builder.Property(x => x.RowVersion).IsRowVersion();

        builder.HasOne<Company>()
            .WithMany()
            .HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.NoAction);
    }
}

public sealed class IntegrationOutboxMessageConfiguration
    : IEntityTypeConfiguration<IntegrationOutboxMessage>
{
    public void Configure(EntityTypeBuilder<IntegrationOutboxMessage> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("OutboxMessage", "integration", table =>
        {
            table.HasCheckConstraint(
                "CK_IntegrationOutboxMessage_ContractVersion",
                "[ContractMajor] >= 0 AND [ContractMinor] >= 0");
            table.HasCheckConstraint(
                "CK_IntegrationOutboxMessage_IdempotencyHash",
                "LEN([IdempotencyKeySha256]) = 64");
            table.HasCheckConstraint(
                "CK_IntegrationOutboxMessage_Payload",
                "DATALENGTH([Payload]) > 0 AND LEN([PayloadHashSha256]) = 64");
            table.HasCheckConstraint(
                "CK_IntegrationOutboxMessage_Status",
                "[Status] BETWEEN 0 AND 3");
            table.HasCheckConstraint(
                "CK_IntegrationOutboxMessage_Attempts",
                "[MaxAttempts] BETWEEN 1 AND 10 AND [AttemptCount] BETWEEN 0 AND [MaxAttempts]");
            table.HasCheckConstraint(
                "CK_IntegrationOutboxMessage_State",
                "([Status] IN (0, 1) AND [CompletedAtUtc] IS NULL AND [DeadLetteredAtUtc] IS NULL) OR " +
                "([Status] = 2 AND [CompletedAtUtc] IS NOT NULL AND [DeadLetteredAtUtc] IS NULL AND [RemoteAcknowledged] = 1) OR " +
                "([Status] = 3 AND [CompletedAtUtc] IS NULL AND [DeadLetteredAtUtc] IS NOT NULL AND [LastFailureKind] IS NOT NULL)");
        });

        builder.HasKey(x => x.Id);
        builder.HasAlternateKey(x => new { x.CompanyId, x.Id });
        builder.HasIndex(x => new { x.CompanyId, x.SystemKey, x.IdempotencyKeySha256 }).IsUnique();
        builder.HasIndex(x => new { x.CompanyId, x.Status, x.NextAttemptAtUtc });
        builder.HasIndex(x => new { x.CompanyId, x.CorrelationId });
        builder.HasIndex(x => new { x.CompanyId, x.SystemKey, x.RemoteExternalId });

        builder.Property(x => x.SystemKey)
            .HasMaxLength(64)
            .UseCollation(DatabaseTextSemantics.BusinessCodeCollation);
        builder.Property(x => x.Operation)
            .HasMaxLength(64)
            .UseCollation(DatabaseTextSemantics.BusinessCodeCollation);
        builder.Property(x => x.IdempotencyKeySha256)
            .HasMaxLength(64)
            .UseCollation(DatabaseTextSemantics.BusinessCodeCollation);
        builder.Property(x => x.Payload).HasColumnType("varbinary(max)");
        builder.Property(x => x.PayloadHashSha256)
            .HasMaxLength(64)
            .UseCollation(DatabaseTextSemantics.BusinessCodeCollation);
        builder.Property(x => x.RemoteExternalId)
            .HasMaxLength(512)
            .UseCollation(DatabaseTextSemantics.BusinessCodeCollation);
        builder.Property(x => x.LastFailureCode)
            .HasMaxLength(64)
            .UseCollation(DatabaseTextSemantics.BusinessCodeCollation);
        builder.Property(x => x.CreatedAtUtc)
            .HasColumnType("datetime2(7)")
            .HasDefaultValueSql("SYSUTCDATETIME()");
        builder.Property(x => x.NextAttemptAtUtc).HasColumnType("datetime2(7)");
        builder.Property(x => x.LastAttemptAtUtc).HasColumnType("datetime2(7)");
        builder.Property(x => x.CompletedAtUtc).HasColumnType("datetime2(7)");
        builder.Property(x => x.DeadLetteredAtUtc).HasColumnType("datetime2(7)");
        builder.Property(x => x.RowVersion).IsRowVersion();

        builder.HasOne<Company>()
            .WithMany()
            .HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.NoAction);
    }
}

public sealed class IntegrationDeliveryAttemptConfiguration
    : IEntityTypeConfiguration<IntegrationDeliveryAttempt>
{
    public void Configure(EntityTypeBuilder<IntegrationDeliveryAttempt> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("DeliveryAttempt", "integration", table =>
        {
            table.HasCheckConstraint(
                "CK_IntegrationDeliveryAttempt_Number",
                "[AttemptNumber] > 0");
            table.HasCheckConstraint(
                "CK_IntegrationDeliveryAttempt_Outcome",
                "[Outcome] BETWEEN 0 AND 3");
            table.HasCheckConstraint(
                "CK_IntegrationDeliveryAttempt_Timeline",
                "[CompletedAtUtc] IS NULL OR [CompletedAtUtc] >= [StartedAtUtc]");
            table.HasCheckConstraint(
                "CK_IntegrationDeliveryAttempt_State",
                "([Outcome] = 0 AND [CompletedAtUtc] IS NULL AND [FailureKind] IS NULL AND [FailureCode] IS NULL AND [RemoteAcknowledged] = 0) OR " +
                "([Outcome] = 1 AND [CompletedAtUtc] IS NOT NULL AND [FailureKind] IS NULL AND [FailureCode] IS NULL AND [RemoteAcknowledged] = 1) OR " +
                "([Outcome] IN (2, 3) AND [CompletedAtUtc] IS NOT NULL AND [FailureKind] IS NOT NULL AND [RemoteAcknowledged] = 0)");
            table.HasCheckConstraint(
                "CK_IntegrationDeliveryAttempt_ResponseHash",
                "[ResponseHashSha256] IS NULL OR LEN([ResponseHashSha256]) = 64");
        });

        builder.HasKey(x => x.Id);
        builder.HasIndex(x => new { x.CompanyId, x.OutboxMessageId, x.AttemptNumber }).IsUnique();
        builder.HasIndex(x => new { x.CompanyId, x.Outcome, x.StartedAtUtc });

        builder.Property(x => x.StartedAtUtc).HasColumnType("datetime2(7)");
        builder.Property(x => x.CompletedAtUtc).HasColumnType("datetime2(7)");
        builder.Property(x => x.FailureCode)
            .HasMaxLength(64)
            .UseCollation(DatabaseTextSemantics.BusinessCodeCollation);
        builder.Property(x => x.ResponseHashSha256)
            .HasMaxLength(64)
            .UseCollation(DatabaseTextSemantics.BusinessCodeCollation);
        builder.Property(x => x.RemoteExternalId)
            .HasMaxLength(512)
            .UseCollation(DatabaseTextSemantics.BusinessCodeCollation);

        builder.HasOne<Company>()
            .WithMany()
            .HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<IntegrationOutboxMessage>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.OutboxMessageId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.NoAction);
    }
}

public sealed class IntegrationAuditRecordConfiguration
    : IEntityTypeConfiguration<IntegrationAuditRecord>
{
    public void Configure(EntityTypeBuilder<IntegrationAuditRecord> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("AuditRecord", "integration", table =>
        {
            table.HasCheckConstraint(
                "CK_IntegrationAuditRecord_DetailHash",
                "[DetailHashSha256] IS NULL OR LEN([DetailHashSha256]) = 64");
            table.HasTrigger("TR_IntegrationAuditRecord_AppendOnly");
        });

        builder.HasKey(x => x.Id);
        builder.HasIndex(x => new { x.CompanyId, x.CorrelationId, x.OccurredAtUtc });
        builder.HasIndex(x => new { x.CompanyId, x.SystemKey, x.EventType, x.OccurredAtUtc });
        builder.HasIndex(x => new { x.CompanyId, x.ActorUserId });

        builder.Property(x => x.SystemKey)
            .HasMaxLength(64)
            .UseCollation(DatabaseTextSemantics.BusinessCodeCollation);
        builder.Property(x => x.EventType)
            .HasMaxLength(100)
            .UseCollation(DatabaseTextSemantics.BusinessCodeCollation);
        builder.Property(x => x.SubjectType)
            .HasMaxLength(100)
            .UseCollation(DatabaseTextSemantics.BusinessCodeCollation);
        builder.Property(x => x.DetailHashSha256)
            .HasMaxLength(64)
            .UseCollation(DatabaseTextSemantics.BusinessCodeCollation);
        builder.Property(x => x.OccurredAtUtc)
            .HasColumnType("datetime2(7)")
            .HasDefaultValueSql("SYSUTCDATETIME()");

        builder.HasOne<Company>()
            .WithMany()
            .HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<ApplicationUser>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.ActorUserId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.NoAction);
    }
}
