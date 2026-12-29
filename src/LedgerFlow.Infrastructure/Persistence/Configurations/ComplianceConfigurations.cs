using LedgerFlow.Domain.Compliance;
using LedgerFlow.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace LedgerFlow.Infrastructure.Persistence.Configurations;

public sealed class AuditChainSealConfiguration : IEntityTypeConfiguration<AuditChainSeal>
{
    public void Configure(EntityTypeBuilder<AuditChainSeal> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("AuditChainSeal", "audit", table =>
        {
            table.HasCheckConstraint(
                "CK_AuditChainSeal_Range",
                "[SequenceNo] >= 1 AND [FromAuditEventId] >= 1 AND [ToAuditEventId] >= [FromAuditEventId] AND [EventCount] >= 1");
            table.HasTrigger("TR_AuditChainSeal_AppendOnly");
        });

        builder.HasKey(x => x.Id);
        builder.HasAlternateKey(x => new { x.CompanyId, x.Id });
        builder.HasIndex(x => new { x.CompanyId, x.SequenceNo })
            .HasDatabaseName("UX_AuditChainSeal_Company_SequenceNo")
            .IsUnique();
        builder.HasIndex(x => new { x.CompanyId, x.CommandId })
            .HasDatabaseName("UX_AuditChainSeal_Company_CommandId")
            .IsUnique();

        builder.Property(x => x.PreviousSealHashSha256)
            .IsRequired()
            .HasColumnType("varbinary(32)")
            .HasMaxLength(32);
        builder.Property(x => x.ChainRootSha256)
            .IsRequired()
            .HasColumnType("varbinary(32)")
            .HasMaxLength(32);
        builder.Property(x => x.SealHashSha256)
            .IsRequired()
            .HasColumnType("varbinary(32)")
            .HasMaxLength(32);
        builder.Property(x => x.Notes).HasMaxLength(1000);

        builder.HasOne<Company>()
            .WithMany()
            .HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<ApplicationUser>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.SealedByUserId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.NoAction);
    }
}

public sealed class AuditEvidencePackConfiguration : IEntityTypeConfiguration<AuditEvidencePack>
{
    public void Configure(EntityTypeBuilder<AuditEvidencePack> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("AuditEvidencePack", "audit", table =>
        {
            table.HasCheckConstraint(
                "CK_AuditEvidencePack_Window",
                "[ToUtc] >= [FromUtc] AND [AuditEventCount] >= 0 AND [SealCount] >= 0 AND [FindingCount] >= 0 AND [DocumentEvidenceCount] >= 0");
            table.HasTrigger("TR_AuditEvidencePack_AppendOnly");
        });

        builder.HasKey(x => x.Id);
        builder.HasAlternateKey(x => new { x.CompanyId, x.Id });
        builder.HasIndex(x => new { x.CompanyId, x.PackCode })
            .HasDatabaseName("UX_AuditEvidencePack_Company_PackCode")
            .IsUnique();
        builder.HasIndex(x => new { x.CompanyId, x.CommandId })
            .HasDatabaseName("UX_AuditEvidencePack_Company_CommandId")
            .IsUnique();

        builder.Property(x => x.PackCode)
            .IsRequired()
            .HasMaxLength(64)
            .UseCollation(DatabaseTextSemantics.BusinessCodeCollation);
        builder.Property(x => x.ManifestJson)
            .IsRequired()
            .HasColumnType("nvarchar(max)");
        builder.Property(x => x.ManifestSha256)
            .IsRequired()
            .HasColumnType("varbinary(32)")
            .HasMaxLength(32);
        builder.Property(x => x.Notes).HasMaxLength(1000);

        builder.HasOne<Company>()
            .WithMany()
            .HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<FiscalYear>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.FiscalYearId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<ApplicationUser>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.GeneratedByUserId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.NoAction);
    }
}

public sealed class ComplianceFindingConfiguration : IEntityTypeConfiguration<ComplianceFinding>
{
    public void Configure(EntityTypeBuilder<ComplianceFinding> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("ComplianceFinding", "acct", table =>
        {
            table.HasCheckConstraint(
                "CK_ComplianceFinding_Category",
                "[Category] IN (1,2,3,4,5,6)");
            table.HasCheckConstraint(
                "CK_ComplianceFinding_Severity",
                "[Severity] IN (1,2,3,4)");
            table.HasCheckConstraint(
                "CK_ComplianceFinding_Status",
                "[Status] IN (1,2,3)");
            table.HasTrigger("TR_ComplianceFinding_ImmutableResolved");
        });

        builder.HasKey(x => x.Id);
        builder.HasAlternateKey(x => new { x.CompanyId, x.Id });
        builder.HasIndex(x => new { x.CompanyId, x.FindingCode })
            .HasDatabaseName("UX_ComplianceFinding_Company_FindingCode")
            .IsUnique();
        builder.HasIndex(x => new { x.CompanyId, x.Status, x.Severity });
        builder.HasIndex(x => new { x.CompanyId, x.FingerprintSha256 });

        builder.Property(x => x.FindingCode)
            .IsRequired()
            .HasMaxLength(64)
            .UseCollation(DatabaseTextSemantics.BusinessCodeCollation);
        builder.Property(x => x.SubjectType)
            .IsRequired()
            .HasMaxLength(80)
            .UseCollation(DatabaseTextSemantics.BusinessCodeCollation);
        builder.Property(x => x.Title)
            .IsRequired()
            .HasMaxLength(200);
        builder.Property(x => x.Details)
            .IsRequired()
            .HasMaxLength(2000);
        builder.Property(x => x.FingerprintSha256)
            .IsRequired()
            .HasColumnType("varbinary(32)")
            .HasMaxLength(32);
        builder.Property(x => x.ResolutionNotes).HasMaxLength(1000);
        builder.Property(x => x.RowVersion).IsRowVersion();

        builder.HasOne<Company>()
            .WithMany()
            .HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<ApplicationUser>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.DetectedByUserId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<ApplicationUser>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.AcknowledgedByUserId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<ApplicationUser>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.ResolvedByUserId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.NoAction);
    }
}

public sealed class ComplianceAttestationConfiguration : IEntityTypeConfiguration<ComplianceAttestation>
{
    public void Configure(EntityTypeBuilder<ComplianceAttestation> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("ComplianceAttestation", "acct", table =>
        {
            table.HasCheckConstraint(
                "CK_ComplianceAttestation_Status",
                "[Status] IN (1,2)");
            table.HasCheckConstraint(
                "CK_ComplianceAttestation_Validity",
                "[ValidUntil] >= [AttestedOn]");
            table.HasTrigger("TR_ComplianceAttestation_ImmutableRevoked");
        });

        builder.HasKey(x => x.Id);
        builder.HasAlternateKey(x => new { x.CompanyId, x.Id });
        builder.HasIndex(x => new { x.CompanyId, x.AttestationCode })
            .HasDatabaseName("UX_ComplianceAttestation_Company_AttestationCode")
            .IsUnique();
        builder.HasIndex(x => new { x.CompanyId, x.CheckpointKey, x.Status });

        builder.Property(x => x.AttestationCode)
            .IsRequired()
            .HasMaxLength(64)
            .UseCollation(DatabaseTextSemantics.BusinessCodeCollation);
        builder.Property(x => x.CheckpointKey)
            .IsRequired()
            .HasMaxLength(64)
            .UseCollation(DatabaseTextSemantics.BusinessCodeCollation);
        builder.Property(x => x.ScopeDescription)
            .IsRequired()
            .HasMaxLength(500);
        builder.Property(x => x.AuthorityReference)
            .IsRequired()
            .HasMaxLength(200);
        builder.Property(x => x.AttestedBy)
            .IsRequired()
            .HasMaxLength(200);
        builder.Property(x => x.ResidualRisks).HasMaxLength(1000);
        builder.Property(x => x.RevocationReason).HasMaxLength(500);
        builder.Property(x => x.RowVersion).IsRowVersion();

        builder.HasOne<Company>()
            .WithMany()
            .HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<ApplicationUser>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.RecordedByUserId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<ApplicationUser>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.RevokedByUserId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.NoAction);
    }
}
