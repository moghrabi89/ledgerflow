using LedgerFlow.Domain.Entities;
using LedgerFlow.Domain.Ifrs;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace LedgerFlow.Infrastructure.Persistence.Configurations;

public sealed class AccountingPolicyVersionRecordConfiguration : IEntityTypeConfiguration<AccountingPolicyVersionRecord>
{
    public void Configure(EntityTypeBuilder<AccountingPolicyVersionRecord> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("AccountingPolicyVersion", "acct", table =>
        {
            table.HasCheckConstraint(
                "CK_AccountingPolicyVersion_Scope",
                "[Scope] BETWEEN 1 AND 8");
            table.HasCheckConstraint(
                "CK_AccountingPolicyVersion_EntityProfile",
                "[EntityProfile] BETWEEN 1 AND 4");
            table.HasCheckConstraint(
                "CK_AccountingPolicyVersion_Status",
                "[Status] IN (1, 2, 3, 4)");
            table.HasCheckConstraint(
                "CK_AccountingPolicyVersion_VersionNumber",
                "[VersionNumber] >= 1");
            table.HasCheckConstraint(
                "CK_AccountingPolicyVersion_EffectiveRange",
                "([EffectiveTo] IS NULL OR [EffectiveTo] >= [EffectiveFrom])");
            table.HasTrigger("TR_AccountingPolicyVersion_ImmutableApproved");
        });

        builder.HasKey(x => x.Id);
        builder.HasAlternateKey(x => new { x.CompanyId, x.Id });
        builder.HasIndex(x => new { x.CompanyId, x.PolicyCode, x.EntityProfile, x.VersionNumber }).IsUnique();

        builder.Property(x => x.PolicyCode)
            .IsRequired()
            .HasMaxLength(64)
            .UseCollation(DatabaseTextSemantics.BusinessCodeCollation);
        builder.Property(x => x.Title)
            .IsRequired()
            .HasMaxLength(200);
        builder.Property(x => x.StandardReference)
            .IsRequired()
            .HasMaxLength(100);
        builder.Property(x => x.StandardVersion)
            .IsRequired()
            .HasMaxLength(64);
        builder.Property(x => x.ApprovedTreatment)
            .IsRequired()
            .HasMaxLength(2000);
        builder.Property(x => x.ReportMappingImpact)
            .IsRequired()
            .HasMaxLength(1000);
        builder.Property(x => x.ReviewerReference)
            .HasMaxLength(200);
        builder.Property(x => x.RowVersion).IsRowVersion();

        builder.HasOne<Company>()
            .WithMany()
            .HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class ReportMappingVersionRecordConfiguration : IEntityTypeConfiguration<ReportMappingVersionRecord>
{
    public void Configure(EntityTypeBuilder<ReportMappingVersionRecord> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("ReportMappingVersion", "acct", table =>
        {
            table.HasCheckConstraint(
                "CK_ReportMappingVersion_EntityProfile",
                "[EntityProfile] BETWEEN 1 AND 4");
            table.HasCheckConstraint(
                "CK_ReportMappingVersion_Status",
                "[Status] IN (1, 2, 3, 4)");
            table.HasCheckConstraint(
                "CK_ReportMappingVersion_VersionNumber",
                "[VersionNumber] >= 1");
            table.HasCheckConstraint(
                "CK_ReportMappingVersion_EffectiveRange",
                "([EffectiveTo] IS NULL OR [EffectiveTo] >= [EffectiveFrom])");
            table.HasTrigger("TR_ReportMappingVersion_ImmutableApproved");
        });

        builder.HasKey(x => x.Id);
        builder.HasAlternateKey(x => new { x.CompanyId, x.Id });
        builder.HasIndex(x => new { x.CompanyId, x.MappingCode, x.VersionNumber }).IsUnique();

        builder.Property(x => x.MappingCode)
            .IsRequired()
            .HasMaxLength(64)
            .UseCollation(DatabaseTextSemantics.BusinessCodeCollation);
        builder.Property(x => x.NameEn)
            .IsRequired()
            .HasMaxLength(200);
        builder.Property(x => x.NameAr)
            .IsRequired()
            .HasMaxLength(200);
        builder.Property(x => x.CompletenessSha256)
            .HasMaxLength(64)
            .UseCollation(DatabaseTextSemantics.BusinessCodeCollation);
        builder.Property(x => x.ReviewerReference)
            .HasMaxLength(200);
        builder.Property(x => x.RowVersion).IsRowVersion();

        builder.HasOne<Company>()
            .WithMany()
            .HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class ReportMappingLineRecordConfiguration : IEntityTypeConfiguration<ReportMappingLineRecord>
{
    public void Configure(EntityTypeBuilder<ReportMappingLineRecord> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("ReportMappingLine", "acct", table =>
        {
            table.HasCheckConstraint(
                "CK_ReportMappingLine_StatementKind",
                "[StatementKind] BETWEEN 1 AND 4");
            table.HasCheckConstraint(
                "CK_ReportMappingLine_DisplayOrder",
                "[DisplayOrder] >= 1");
            table.HasCheckConstraint(
                "CK_ReportMappingLine_ExpectedAccountClass",
                "[ExpectedAccountClass] BETWEEN 1 AND 5");
            table.HasTrigger("TR_ReportMappingLine_ImmutableApproved");
        });

        builder.HasKey(x => x.Id);
        builder.HasAlternateKey(x => new { x.CompanyId, x.Id });
        builder.HasIndex(x => new { x.CompanyId, x.ReportMappingVersionId, x.LineCode }).IsUnique();

        builder.Property(x => x.LineCode)
            .IsRequired()
            .HasMaxLength(64)
            .UseCollation(DatabaseTextSemantics.BusinessCodeCollation);
        builder.Property(x => x.SectionCode)
            .IsRequired()
            .HasMaxLength(64)
            .UseCollation(DatabaseTextSemantics.BusinessCodeCollation);
        builder.Property(x => x.NameEn)
            .IsRequired()
            .HasMaxLength(200);
        builder.Property(x => x.NameAr)
            .IsRequired()
            .HasMaxLength(200);
        builder.Property(x => x.LinkedPolicyCode)
            .IsRequired()
            .HasMaxLength(64)
            .UseCollation(DatabaseTextSemantics.BusinessCodeCollation);

        builder.HasOne<Company>()
            .WithMany()
            .HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ReportMappingVersionRecord>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.ReportMappingVersionId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class ReportAccountMappingRecordConfiguration : IEntityTypeConfiguration<ReportAccountMappingRecord>
{
    public void Configure(EntityTypeBuilder<ReportAccountMappingRecord> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("ReportAccountMapping", "acct", table =>
        {
            table.HasTrigger("TR_ReportAccountMapping_ImmutableApproved");
        });

        builder.HasKey(x => x.Id);
        builder.HasIndex(x => new { x.CompanyId, x.ReportMappingVersionId, x.AccountId })
            .HasDatabaseName("UX_ReportAccountMapping_Company_Version_Account")
            .IsUnique();

        builder.HasOne<Company>()
            .WithMany()
            .HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ReportMappingVersionRecord>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.ReportMappingVersionId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ReportMappingLineRecord>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.ReportMappingLineId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Account>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.AccountId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class IfrsAuthorityVerificationRecordConfiguration : IEntityTypeConfiguration<IfrsAuthorityVerificationRecord>
{
    public void Configure(EntityTypeBuilder<IfrsAuthorityVerificationRecord> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("IfrsAuthorityVerification", "acct", table =>
        {
            table.HasTrigger("TR_IfrsAuthorityVerification_AppendOnly");
        });

        builder.HasKey(x => x.Id);
        builder.HasIndex(x => new { x.CompanyId, x.AuthorityCode, x.VerifiedAtUtc });

        builder.Property(x => x.AuthorityCode)
            .IsRequired()
            .HasMaxLength(64)
            .UseCollation(DatabaseTextSemantics.BusinessCodeCollation);
        builder.Property(x => x.SourceTitle)
            .IsRequired()
            .HasMaxLength(250);
        builder.Property(x => x.SourceReference)
            .IsRequired()
            .HasMaxLength(500);
        builder.Property(x => x.EvidenceReference)
            .IsRequired()
            .HasMaxLength(500);
        builder.Property(x => x.PrIfrsReviewerReference)
            .HasMaxLength(250);

        builder.HasOne<Company>()
            .WithMany()
            .HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class Ifrs18ReadinessAssessmentRecordConfiguration : IEntityTypeConfiguration<Ifrs18ReadinessAssessmentRecord>
{
    public void Configure(EntityTypeBuilder<Ifrs18ReadinessAssessmentRecord> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("Ifrs18ReadinessAssessment", "acct", table =>
        {
            table.HasCheckConstraint(
                "CK_Ifrs18ReadinessAssessment_EntityProfile",
                "[EntityProfile] BETWEEN 1 AND 4");
            table.HasCheckConstraint(
                "CK_Ifrs18ReadinessAssessment_Status",
                "[Status] IN (1, 2, 3, 4)");
        });

        builder.HasKey(x => x.Id);
        builder.HasIndex(x => new { x.CompanyId, x.FiscalYearId }).IsUnique();

        builder.Property(x => x.ReviewerReference)
            .HasMaxLength(250);
        builder.Property(x => x.Notes)
            .HasMaxLength(2000);
        builder.Property(x => x.RowVersion).IsRowVersion();

        builder.HasOne<Company>()
            .WithMany()
            .HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<FiscalYear>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.FiscalYearId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
    }
}
