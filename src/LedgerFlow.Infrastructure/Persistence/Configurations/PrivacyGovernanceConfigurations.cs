using LedgerFlow.Domain.Entities;
using LedgerFlow.Domain.Privacy;
using LedgerFlow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace LedgerFlow.Infrastructure.Persistence.Configurations;

public sealed class PrivacyRetentionPolicyConfiguration : IEntityTypeConfiguration<PrivacyRetentionPolicy>
{
    public void Configure(EntityTypeBuilder<PrivacyRetentionPolicy> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("RetentionPolicy", "privacy", table =>
        {
            table.HasCheckConstraint(
                "CK_PrivacyRetentionPolicy_Classification",
                "[MinimumClassification] BETWEEN 0 AND 4");
            table.HasCheckConstraint(
                "CK_PrivacyRetentionPolicy_EffectiveDates",
                "[EffectiveTo] IS NULL OR [EffectiveTo] >= [EffectiveFrom]");
            table.HasCheckConstraint(
                "CK_PrivacyRetentionPolicy_Days",
                "[RetentionDays] BETWEEN 1 AND 36500");
        });
        builder.HasKey(x => x.Id);
        builder.HasAlternateKey(x => new { x.CompanyId, x.Id });
        builder.HasIndex(x => new { x.CompanyId, x.PolicyKey, x.EffectiveFrom }).IsUnique();
        builder.HasIndex(x => new { x.CompanyId, x.MinimumClassification, x.IsActive });
        builder.Property(x => x.PolicyKey).HasMaxLength(100).UseCollation(DatabaseTextSemantics.BusinessCodeCollation);
        builder.Property(x => x.EffectiveFrom).HasColumnType("date");
        builder.Property(x => x.EffectiveTo).HasColumnType("date");
        builder.Property(x => x.IsActive).HasDefaultValue(true);
        builder.Property(x => x.CreatedAtUtc).HasColumnType("datetime2(7)").HasDefaultValueSql("SYSUTCDATETIME()");
        builder.Property(x => x.UpdatedAtUtc).HasColumnType("datetime2(7)");
        builder.Property(x => x.RowVersion).IsRowVersion();

        builder.HasOne<Company>().WithMany()
            .HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<ApplicationUser>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.CreatedByUserId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<ApplicationUser>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.UpdatedByUserId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.NoAction);
    }
}

public sealed class PrivacyGovernedRecordConfiguration : IEntityTypeConfiguration<PrivacyGovernedRecord>
{
    public void Configure(EntityTypeBuilder<PrivacyGovernedRecord> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("GovernedRecord", "privacy", table =>
        {
            table.HasCheckConstraint(
                "CK_PrivacyGovernedRecord_Classification",
                "[Classification] BETWEEN 0 AND 4");
            table.HasCheckConstraint(
                "CK_PrivacyGovernedRecord_RecordId",
                "[RecordId] > 0");
            table.HasCheckConstraint(
                "CK_PrivacyGovernedRecord_RetentionWindow",
                "[RetentionUntil] >= [RecordDate]");
        });
        builder.HasKey(x => x.Id);
        builder.HasAlternateKey(x => new { x.CompanyId, x.Id });
        builder.HasIndex(x => new { x.CompanyId, x.RecordType, x.RecordId }).IsUnique();
        builder.HasIndex(x => new { x.CompanyId, x.Classification, x.RetentionUntil });
        builder.Property(x => x.RecordType).HasMaxLength(100).UseCollation(DatabaseTextSemantics.BusinessCodeCollation);
        builder.Property(x => x.RecordDate).HasColumnType("date");
        builder.Property(x => x.RetentionUntil).HasColumnType("date");
        builder.Property(x => x.CreatedAtUtc).HasColumnType("datetime2(7)").HasDefaultValueSql("SYSUTCDATETIME()");
        builder.Property(x => x.UpdatedAtUtc).HasColumnType("datetime2(7)");
        builder.Property(x => x.RowVersion).IsRowVersion();

        builder.HasOne<Company>().WithMany()
            .HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<PrivacyRetentionPolicy>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.RetentionPolicyId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<ApplicationUser>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.CreatedByUserId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<ApplicationUser>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.UpdatedByUserId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.NoAction);
    }
}

public sealed class PrivacyLegalHoldConfiguration : IEntityTypeConfiguration<PrivacyLegalHold>
{
    public void Configure(EntityTypeBuilder<PrivacyLegalHold> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("LegalHold", "privacy", table =>
        {
            table.HasCheckConstraint(
                "CK_PrivacyLegalHold_Timeline",
                "[ReleasedAtUtc] IS NULL OR [ReleasedAtUtc] >= [PlacedAtUtc]");
            table.HasCheckConstraint(
                "CK_PrivacyLegalHold_ReleaseState",
                "([ReleasedAtUtc] IS NULL AND [ReleasedByUserId] IS NULL AND [ReleaseReason] IS NULL) OR " +
                "([ReleasedAtUtc] IS NOT NULL AND [ReleasedByUserId] IS NOT NULL AND [ReleaseReason] IS NOT NULL)");
        });
        builder.HasKey(x => x.Id);
        builder.HasAlternateKey(x => new { x.CompanyId, x.Id });
        builder.HasIndex(x => new { x.CompanyId, x.HoldKey }).IsUnique();
        builder.HasIndex(x => new { x.CompanyId, x.PrivacyGovernedRecordId })
            .IsUnique()
            .HasFilter("[ReleasedAtUtc] IS NULL");
        builder.Property(x => x.HoldKey).HasMaxLength(100).UseCollation(DatabaseTextSemantics.BusinessCodeCollation);
        builder.Property(x => x.Reason).HasMaxLength(1000);
        builder.Property(x => x.PlacedAtUtc).HasColumnType("datetime2(7)");
        builder.Property(x => x.ReleasedAtUtc).HasColumnType("datetime2(7)");
        builder.Property(x => x.ReleaseReason).HasMaxLength(1000);
        builder.Property(x => x.RowVersion).IsRowVersion();

        builder.HasOne<Company>().WithMany()
            .HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<PrivacyGovernedRecord>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.PrivacyGovernedRecordId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<ApplicationUser>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.PlacedByUserId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<ApplicationUser>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.ReleasedByUserId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.NoAction);
    }
}


public sealed class PrivacySubjectRequestConfiguration : IEntityTypeConfiguration<PrivacySubjectRequest>
{
    public void Configure(EntityTypeBuilder<PrivacySubjectRequest> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("SubjectRequest", "privacy", table =>
        {
            table.HasCheckConstraint("CK_PrivacySubjectRequest_Kind", "[RequestKind] BETWEEN 1 AND 7");
            table.HasCheckConstraint("CK_PrivacySubjectRequest_Status", "[Status] BETWEEN 1 AND 6");
            table.HasCheckConstraint("CK_PrivacySubjectRequest_SubjectId", "[SubjectId] > 0");
            table.HasCheckConstraint("CK_PrivacySubjectRequest_DueDate", "[DueAtUtc] > [ReceivedAtUtc]");
            table.HasCheckConstraint(
                "CK_PrivacySubjectRequest_ReviewState",
                "([ReviewedByUserId] IS NULL AND [ReviewedAtUtc] IS NULL) OR " +
                "([ReviewedByUserId] IS NOT NULL AND [ReviewedAtUtc] IS NOT NULL)");
            table.HasCheckConstraint(
                "CK_PrivacySubjectRequest_CompletionState",
                "([Status] = 6 AND [CompletedByUserId] IS NOT NULL AND [CompletedAtUtc] IS NOT NULL AND [CompletionReference] IS NOT NULL) OR " +
                "([Status] <> 6 AND [CompletedByUserId] IS NULL AND [CompletedAtUtc] IS NULL AND [CompletionReference] IS NULL)");
        });
        builder.HasKey(x => x.Id);
        builder.HasAlternateKey(x => new { x.CompanyId, x.Id });
        builder.HasIndex(x => new { x.CompanyId, x.RequestKey }).IsUnique();
        builder.HasIndex(x => new { x.CompanyId, x.SubjectType, x.SubjectId, x.ReceivedAtUtc });
        builder.HasIndex(x => new { x.CompanyId, x.Status, x.DueAtUtc });
        builder.Property(x => x.RequestKey).HasMaxLength(64).UseCollation(DatabaseTextSemantics.BusinessCodeCollation);
        builder.Property(x => x.SubjectType).HasMaxLength(100).UseCollation(DatabaseTextSemantics.BusinessCodeCollation);
        builder.Property(x => x.RequestScope).HasMaxLength(2000);
        builder.Property(x => x.ReceivedAtUtc).HasColumnType("datetime2(7)");
        builder.Property(x => x.DueAtUtc).HasColumnType("datetime2(7)");
        builder.Property(x => x.DecisionReason).HasMaxLength(1000);
        builder.Property(x => x.CreatedAtUtc).HasColumnType("datetime2(7)").HasDefaultValueSql("SYSUTCDATETIME()");
        builder.Property(x => x.ReviewedAtUtc).HasColumnType("datetime2(7)");
        builder.Property(x => x.CompletedAtUtc).HasColumnType("datetime2(7)");
        builder.Property(x => x.CompletionReference).HasMaxLength(500);
        builder.Property(x => x.RowVersion).IsRowVersion();

        builder.HasOne<Company>().WithMany()
            .HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<ApplicationUser>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.CreatedByUserId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<ApplicationUser>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.ReviewedByUserId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<ApplicationUser>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.CompletedByUserId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.NoAction);
    }
}

public sealed class PrivacySubjectRequestTargetConfiguration : IEntityTypeConfiguration<PrivacySubjectRequestTarget>
{
    public void Configure(EntityTypeBuilder<PrivacySubjectRequestTarget> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("SubjectRequestTarget", "privacy");
        builder.HasKey(x => x.Id);
        builder.HasIndex(x => new { x.CompanyId, x.PrivacySubjectRequestId, x.PrivacyGovernedRecordId }).IsUnique();
        builder.HasIndex(x => new { x.CompanyId, x.PrivacyGovernedRecordId });

        builder.HasOne<PrivacySubjectRequest>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.PrivacySubjectRequestId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<PrivacyGovernedRecord>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.PrivacyGovernedRecordId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.NoAction);
    }
}
