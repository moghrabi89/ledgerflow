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
            table.HasTrigger("TR_PrivacyRetentionPolicy_ImmutableDeactivated");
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
            table.HasTrigger("TR_PrivacyGovernedRecord_ImmutableIdentity");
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
            table.HasTrigger("TR_PrivacyLegalHold_ImmutableReleased");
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
                "([Status] = 6 AND [CompletedByUserId] IS NOT NULL AND [CompletedAtUtc] IS NOT NULL AND [CompletionReference] IS NOT NULL " +
                "AND (([RequestKind] IN (1, 3) AND [CompletionArtifactHashSha256] IS NOT NULL) OR [RequestKind] NOT IN (1, 3))) OR " +
                "([Status] <> 6 AND [CompletedByUserId] IS NULL AND [CompletedAtUtc] IS NULL AND [CompletionReference] IS NULL AND [CompletionArtifactHashSha256] IS NULL)");
            table.HasCheckConstraint(
                "CK_PrivacySubjectRequest_CompletionHash",
                "[CompletionArtifactHashSha256] IS NULL OR LEN([CompletionArtifactHashSha256]) = 64");
            table.HasTrigger("TR_PrivacySubjectRequest_ImmutableFinalized");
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
        builder.Property(x => x.CompletionArtifactHashSha256)
            .HasMaxLength(64)
            .UseCollation(DatabaseTextSemantics.BusinessCodeCollation);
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

        builder.ToTable("SubjectRequestTarget", "privacy", table =>
            table.HasTrigger("TR_PrivacySubjectRequestTarget_AppendOnly"));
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


public sealed class PrivacyNoticeVersionConfiguration : IEntityTypeConfiguration<PrivacyNoticeVersion>
{
    public void Configure(EntityTypeBuilder<PrivacyNoticeVersion> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("NoticeVersion", "privacy", table =>
        {
            table.HasCheckConstraint(
                "CK_PrivacyNoticeVersion_Hash",
                "LEN([ContentHashSha256]) = 64");
            table.HasCheckConstraint(
                "CK_PrivacyNoticeVersion_EffectiveDates",
                "[EffectiveTo] IS NULL OR [EffectiveTo] >= [EffectiveFrom]");
            table.HasTrigger("TR_PrivacyNoticeVersion_AppendOnly");
        });
        builder.HasKey(x => x.Id);
        builder.HasAlternateKey(x => new { x.CompanyId, x.Id });
        builder.HasIndex(x => new { x.CompanyId, x.NoticeKey, x.Version }).IsUnique();
        builder.HasIndex(x => new { x.CompanyId, x.EffectiveFrom, x.EffectiveTo });
        builder.Property(x => x.NoticeKey).HasMaxLength(100).UseCollation(DatabaseTextSemantics.BusinessCodeCollation);
        builder.Property(x => x.Version).HasMaxLength(50).UseCollation(DatabaseTextSemantics.BusinessCodeCollation);
        builder.Property(x => x.ContentHashSha256).HasMaxLength(64).UseCollation(DatabaseTextSemantics.BusinessCodeCollation);
        builder.Property(x => x.PublishedAtUtc).HasColumnType("datetime2(7)");
        builder.Property(x => x.EffectiveFrom).HasColumnType("date");
        builder.Property(x => x.EffectiveTo).HasColumnType("date");
        builder.Property(x => x.CreatedAtUtc).HasColumnType("datetime2(7)").HasDefaultValueSql("SYSUTCDATETIME()");
        builder.Property(x => x.RowVersion).IsRowVersion();

        builder.HasOne<Company>().WithMany()
            .HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<ApplicationUser>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.CreatedByUserId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.NoAction);
    }
}

public sealed class PrivacyProcessingActivityConfiguration : IEntityTypeConfiguration<PrivacyProcessingActivity>
{
    public void Configure(EntityTypeBuilder<PrivacyProcessingActivity> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("ProcessingActivity", "privacy", table =>
        {
            table.HasCheckConstraint(
                "CK_PrivacyProcessingActivity_Classification",
                "[Classification] BETWEEN 0 AND 4");
            table.HasCheckConstraint(
                "CK_PrivacyProcessingActivity_RiskLevel",
                "[RiskLevel] BETWEEN 1 AND 3");
            table.HasCheckConstraint(
                "CK_PrivacyProcessingActivity_DpiaStatus",
                "[DpiaStatus] BETWEEN 0 AND 3");
            table.HasCheckConstraint(
                "CK_PrivacyProcessingActivity_EffectiveDates",
                "[EffectiveTo] IS NULL OR [EffectiveTo] >= [EffectiveFrom]");
            table.HasCheckConstraint(
                "CK_PrivacyProcessingActivity_TransferState",
                "[CrossBorderTransfer] = 0 OR [TransferDestinationSummary] IS NOT NULL");
            table.HasCheckConstraint(
                "CK_PrivacyProcessingActivity_DpiaTrigger",
                "([RiskLevel] <> 3 AND [Classification] < 3 AND [CrossBorderTransfer] = 0) OR [DpiaStatus] <> 0");
            table.HasCheckConstraint(
                "CK_PrivacyProcessingActivity_DpiaCompletion",
                "[DpiaStatus] <> 3 OR [DpiaReference] IS NOT NULL");
            table.HasCheckConstraint(
                "CK_PrivacyProcessingActivity_ProcessorPair",
                "([ProcessorName] IS NULL AND [ProcessorContactReference] IS NULL) OR " +
                "([ProcessorName] IS NOT NULL AND [ProcessorContactReference] IS NOT NULL)");
            table.HasCheckConstraint(
                "CK_PrivacyProcessingActivity_DpoPair",
                "([DpoName] IS NULL AND [DpoContactReference] IS NULL) OR " +
                "([DpoName] IS NOT NULL AND [DpoContactReference] IS NOT NULL)");
            table.HasTrigger("TR_PrivacyProcessingActivity_AppendOnly");
        });
        builder.HasKey(x => x.Id);
        builder.HasAlternateKey(x => new { x.CompanyId, x.Id });
        builder.HasIndex(x => new { x.CompanyId, x.ActivityKey, x.EffectiveFrom }).IsUnique();
        builder.HasIndex(x => new { x.CompanyId, x.Classification, x.RiskLevel });
        builder.HasIndex(x => new { x.CompanyId, x.RetentionPolicyId });
        builder.HasIndex(x => new { x.CompanyId, x.PrivacyNoticeVersionId });
        builder.Property(x => x.ActivityKey).HasMaxLength(100).UseCollation(DatabaseTextSemantics.BusinessCodeCollation);
        builder.Property(x => x.ActivityName).HasMaxLength(200);
        builder.Property(x => x.Purpose).HasMaxLength(2000);
        builder.Property(x => x.LegalBasisKey).HasMaxLength(100).UseCollation(DatabaseTextSemantics.BusinessCodeCollation);
        builder.Property(x => x.DataCategorySummary).HasMaxLength(2000);
        builder.Property(x => x.DataSubjectCategorySummary).HasMaxLength(1000);
        builder.Property(x => x.RecipientSummary).HasMaxLength(1000);
        builder.Property(x => x.TransferDestinationSummary).HasMaxLength(1000);
        builder.Property(x => x.SecurityMeasureSummary).HasMaxLength(2000);
        builder.Property(x => x.ControllerName).HasMaxLength(200);
        builder.Property(x => x.ControllerContactReference).HasMaxLength(500);
        builder.Property(x => x.ProcessorName).HasMaxLength(200);
        builder.Property(x => x.ProcessorContactReference).HasMaxLength(500);
        builder.Property(x => x.DpoName).HasMaxLength(200);
        builder.Property(x => x.DpoContactReference).HasMaxLength(500);
        builder.Property(x => x.DpiaReference).HasMaxLength(500);
        builder.Property(x => x.EffectiveFrom).HasColumnType("date");
        builder.Property(x => x.EffectiveTo).HasColumnType("date");
        builder.Property(x => x.CreatedAtUtc).HasColumnType("datetime2(7)").HasDefaultValueSql("SYSUTCDATETIME()");
        builder.Property(x => x.RowVersion).IsRowVersion();

        builder.HasOne<Company>().WithMany()
            .HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<PrivacyRetentionPolicy>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.RetentionPolicyId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<PrivacyNoticeVersion>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.PrivacyNoticeVersionId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<ApplicationUser>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.CreatedByUserId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.NoAction);
    }
}

public sealed class PrivacyConsentRecordConfiguration : IEntityTypeConfiguration<PrivacyConsentRecord>
{
    public void Configure(EntityTypeBuilder<PrivacyConsentRecord> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("ConsentRecord", "privacy", table =>
        {
            table.HasCheckConstraint(
                "CK_PrivacyConsentRecord_SubjectId",
                "[SubjectId] > 0");
            table.HasCheckConstraint(
                "CK_PrivacyConsentRecord_WithdrawalState",
                "([WithdrawnAtUtc] IS NULL AND [WithdrawnByUserId] IS NULL AND [WithdrawalReason] IS NULL) OR " +
                "([WithdrawnAtUtc] IS NOT NULL AND [WithdrawnByUserId] IS NOT NULL AND [WithdrawalReason] IS NOT NULL AND [WithdrawnAtUtc] >= [GrantedAtUtc])");
            table.HasTrigger("TR_PrivacyConsentRecord_ImmutableWithdrawn");
        });
        builder.HasKey(x => x.Id);
        builder.HasIndex(x => new
        {
            x.CompanyId,
            x.SubjectType,
            x.SubjectId,
            x.ProcessingActivityId
        })
            .IsUnique()
            .HasFilter("[WithdrawnAtUtc] IS NULL");
        builder.HasIndex(x => new { x.CompanyId, x.ProcessingActivityId });
        builder.HasIndex(x => new { x.CompanyId, x.PrivacyNoticeVersionId });
        builder.Property(x => x.SubjectType).HasMaxLength(100).UseCollation(DatabaseTextSemantics.BusinessCodeCollation);
        builder.Property(x => x.EvidenceReference).HasMaxLength(500);
        builder.Property(x => x.GrantedAtUtc).HasColumnType("datetime2(7)");
        builder.Property(x => x.WithdrawnAtUtc).HasColumnType("datetime2(7)");
        builder.Property(x => x.WithdrawalReason).HasMaxLength(1000);
        builder.Property(x => x.RowVersion).IsRowVersion();

        builder.HasOne<Company>().WithMany()
            .HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<PrivacyProcessingActivity>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.ProcessingActivityId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<PrivacyNoticeVersion>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.PrivacyNoticeVersionId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<ApplicationUser>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.CreatedByUserId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<ApplicationUser>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.WithdrawnByUserId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.NoAction);
    }
}

public sealed class PrivacyIncidentConfiguration : IEntityTypeConfiguration<PrivacyIncident>
{
    public void Configure(EntityTypeBuilder<PrivacyIncident> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("Incident", "privacy", table =>
        {
            table.HasCheckConstraint(
                "CK_PrivacyIncident_Status",
                "[Status] BETWEEN 1 AND 4");
            table.HasCheckConstraint(
                "CK_PrivacyIncident_Severity",
                "[Severity] IS NULL OR [Severity] BETWEEN 1 AND 4");
            table.HasCheckConstraint(
                "CK_PrivacyIncident_AffectedCount",
                "[AffectedSubjectCount] IS NULL OR [AffectedSubjectCount] >= 0");
            table.HasCheckConstraint(
                "CK_PrivacyIncident_AssessmentState",
                "([Status] = 1 AND [Severity] IS NULL AND [SeriousHarmLikely] IS NULL AND [AssessedByUserId] IS NULL AND [AssessedAtUtc] IS NULL) OR " +
                "([Status] <> 1 AND [Severity] IS NOT NULL AND [SeriousHarmLikely] IS NOT NULL AND [AssessedByUserId] IS NOT NULL AND [AssessedAtUtc] IS NOT NULL)");
            table.HasCheckConstraint(
                "CK_PrivacyIncident_NotificationDueState",
                "[SeriousHarmLikely] IS NULL OR " +
                "([SeriousHarmLikely] = 0 AND [SubjectNotificationDueAtUtc] IS NULL AND [AuthorityNotificationDueAtUtc] IS NULL) OR " +
                "([SeriousHarmLikely] = 1 AND [SubjectNotificationDueAtUtc] IS NOT NULL AND [AuthorityNotificationDueAtUtc] IS NOT NULL)");
            table.HasCheckConstraint(
                "CK_PrivacyIncident_SubjectNotificationPair",
                "([SubjectsNotifiedAtUtc] IS NULL AND [SubjectNotificationReference] IS NULL) OR " +
                "([SubjectsNotifiedAtUtc] IS NOT NULL AND [SubjectNotificationReference] IS NOT NULL)");
            table.HasCheckConstraint(
                "CK_PrivacyIncident_AuthorityNotificationPair",
                "([AuthorityNotifiedAtUtc] IS NULL AND [AuthorityNotificationReference] IS NULL) OR " +
                "([AuthorityNotifiedAtUtc] IS NOT NULL AND [AuthorityNotificationReference] IS NOT NULL)");
            table.HasCheckConstraint(
                "CK_PrivacyIncident_NotificationTimeline",
                "([SubjectsNotifiedAtUtc] IS NULL OR [SubjectsNotifiedAtUtc] >= [DiscoveredAtUtc]) AND " +
                "([AuthorityNotifiedAtUtc] IS NULL OR [AuthorityNotifiedAtUtc] >= [DiscoveredAtUtc])");
            table.HasCheckConstraint(
                "CK_PrivacyIncident_CloseState",
                "([Status] = 4 AND [ClosedByUserId] IS NOT NULL AND [ClosedAtUtc] IS NOT NULL AND [ClosureReference] IS NOT NULL) OR " +
                "([Status] <> 4 AND [ClosedByUserId] IS NULL AND [ClosedAtUtc] IS NULL AND [ClosureReference] IS NULL)");
            table.HasCheckConstraint(
                "CK_PrivacyIncident_SeriousCloseEvidence",
                "[Status] <> 4 OR [SeriousHarmLikely] <> 1 OR " +
                "([SubjectsNotifiedAtUtc] IS NOT NULL AND [AuthorityNotifiedAtUtc] IS NOT NULL)");
            table.HasTrigger("TR_PrivacyIncident_ImmutableClosed");
        });

        builder.HasKey(x => x.Id);
        builder.HasAlternateKey(x => new { x.CompanyId, x.Id });
        builder.HasIndex(x => new { x.CompanyId, x.IncidentKey }).IsUnique();
        builder.HasIndex(x => new { x.CompanyId, x.Status, x.DiscoveredAtUtc });
        builder.HasIndex(x => new { x.CompanyId, x.SubjectNotificationDueAtUtc });
        builder.HasIndex(x => new { x.CompanyId, x.AuthorityNotificationDueAtUtc });
        builder.Property(x => x.IncidentKey).HasMaxLength(100)
            .UseCollation(DatabaseTextSemantics.BusinessCodeCollation);
        builder.Property(x => x.Summary).HasMaxLength(2000);
        builder.Property(x => x.DiscoveredAtUtc).HasColumnType("datetime2(7)");
        builder.Property(x => x.AffectedDataSummary).HasMaxLength(2000);
        builder.Property(x => x.MitigationSummary).HasMaxLength(2000);
        builder.Property(x => x.SubjectNotificationDueAtUtc).HasColumnType("datetime2(7)");
        builder.Property(x => x.AuthorityNotificationDueAtUtc).HasColumnType("datetime2(7)");
        builder.Property(x => x.SubjectsNotifiedAtUtc).HasColumnType("datetime2(7)");
        builder.Property(x => x.SubjectNotificationReference).HasMaxLength(500);
        builder.Property(x => x.AuthorityNotifiedAtUtc).HasColumnType("datetime2(7)");
        builder.Property(x => x.AuthorityNotificationReference).HasMaxLength(500);
        builder.Property(x => x.CreatedAtUtc).HasColumnType("datetime2(7)").HasDefaultValueSql("SYSUTCDATETIME()");
        builder.Property(x => x.AssessedAtUtc).HasColumnType("datetime2(7)");
        builder.Property(x => x.UpdatedAtUtc).HasColumnType("datetime2(7)");
        builder.Property(x => x.ClosedAtUtc).HasColumnType("datetime2(7)");
        builder.Property(x => x.ClosureReference).HasMaxLength(500);
        builder.Property(x => x.RowVersion).IsRowVersion();

        builder.HasOne<Company>().WithMany()
            .HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<ApplicationUser>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.CreatedByUserId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<ApplicationUser>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.AssessedByUserId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<ApplicationUser>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.UpdatedByUserId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<ApplicationUser>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.ClosedByUserId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.NoAction);
    }
}
