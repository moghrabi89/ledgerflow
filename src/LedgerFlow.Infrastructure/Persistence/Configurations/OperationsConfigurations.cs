using LedgerFlow.Domain.Entities;
using LedgerFlow.Domain.Operations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace LedgerFlow.Infrastructure.Persistence.Configurations;

public sealed class OperationalRehearsalRunConfiguration : IEntityTypeConfiguration<OperationalRehearsalRun>
{
    public void Configure(EntityTypeBuilder<OperationalRehearsalRun> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("OperationalRehearsalRun", "acct", table =>
        {
            table.HasCheckConstraint(
                "CK_OperationalRehearsalRun_Kind",
                "[Kind] IN (1,2,3,4)");
            table.HasCheckConstraint(
                "CK_OperationalRehearsalRun_Outcome",
                "[Outcome] IN (1,2)");
            table.HasCheckConstraint(
                "CK_OperationalRehearsalRun_Metrics",
                "[MeasuredRpoSeconds] >= 0 AND [MeasuredRtoSeconds] >= 0 AND [IntegrityIssueCount] >= 0");
            table.HasTrigger("TR_OperationalRehearsalRun_AppendOnly");
        });

        builder.HasKey(x => x.Id);
        builder.HasAlternateKey(x => new { x.CompanyId, x.Id });
        builder.HasIndex(x => new { x.CompanyId, x.RunCode })
            .HasDatabaseName("UX_OperationalRehearsalRun_Company_RunCode")
            .IsUnique();
        builder.HasIndex(x => new { x.CompanyId, x.CommandId })
            .HasDatabaseName("UX_OperationalRehearsalRun_Company_CommandId")
            .IsUnique();
        builder.HasIndex(x => new { x.CompanyId, x.RecordedAtUtc });

        builder.Property(x => x.RunCode)
            .IsRequired()
            .HasMaxLength(64)
            .UseCollation(DatabaseTextSemantics.BusinessCodeCollation);
        builder.Property(x => x.ApplicationVersion)
            .IsRequired()
            .HasMaxLength(64);
        builder.Property(x => x.SchemaVersion)
            .IsRequired()
            .HasMaxLength(128);
        builder.Property(x => x.GitCommitSha)
            .IsRequired()
            .HasColumnType("char(40)")
            .HasMaxLength(40)
            .UseCollation(DatabaseTextSemantics.BusinessCodeCollation);
        builder.Property(x => x.ArtifactSha256)
            .IsRequired()
            .HasColumnType("char(64)")
            .HasMaxLength(64)
            .UseCollation(DatabaseTextSemantics.BusinessCodeCollation);
        builder.Property(x => x.TrialBalanceDiff).HasPrecision(19, 3);
        builder.Property(x => x.ArReconciliationDiff).HasPrecision(19, 3);
        builder.Property(x => x.ApReconciliationDiff).HasPrecision(19, 3);
        builder.Property(x => x.EvidenceJson)
            .IsRequired()
            .HasColumnType("nvarchar(max)");
        builder.Property(x => x.EvidenceSha256)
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
            .HasForeignKey(x => new { x.CompanyId, x.RecordedByUserId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.NoAction);
    }
}

public sealed class OperationalSlaPolicyConfiguration : IEntityTypeConfiguration<OperationalSlaPolicy>
{
    public void Configure(EntityTypeBuilder<OperationalSlaPolicy> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("OperationalSlaPolicy", "acct", table =>
        {
            table.HasCheckConstraint(
                "CK_OperationalSlaPolicy_Status",
                "[Status] IN (1,2)");
            table.HasCheckConstraint(
                "CK_OperationalSlaPolicy_Bounds",
                "[TargetRpoSeconds] >= 60 AND [TargetRtoSeconds] >= 60 AND [MaxBackupAgeHours] >= 1 AND [RehearsalCadenceDays] >= 1 AND [MaxDatabaseSizeMb] >= 64 AND [MaxOutboxBacklogCount] >= 0");
            table.HasTrigger("TR_OperationalSlaPolicy_ImmutableArchived");
        });

        builder.HasKey(x => x.Id);
        builder.HasAlternateKey(x => new { x.CompanyId, x.Id });
        builder.HasIndex(x => new { x.CompanyId, x.PolicyCode })
            .HasDatabaseName("UX_OperationalSlaPolicy_Company_PolicyCode")
            .IsUnique();
        builder.HasIndex(x => x.CompanyId)
            .HasDatabaseName("UX_OperationalSlaPolicy_Company_Active")
            .IsUnique()
            .HasFilter("[Status] = 1");

        builder.Property(x => x.PolicyCode)
            .IsRequired()
            .HasMaxLength(64)
            .UseCollation(DatabaseTextSemantics.BusinessCodeCollation);
        builder.Property(x => x.Notes).HasMaxLength(1000);
        builder.Property(x => x.RowVersion).IsRowVersion();

        builder.HasOne<Company>()
            .WithMany()
            .HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<ApplicationUser>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.CreatedByUserId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<ApplicationUser>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.UpdatedByUserId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.NoAction);
    }
}

public sealed class OperationalDiagnosticsBundleConfiguration : IEntityTypeConfiguration<OperationalDiagnosticsBundle>
{
    public void Configure(EntityTypeBuilder<OperationalDiagnosticsBundle> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("OperationalDiagnosticsBundle", "acct", table =>
        {
            table.HasCheckConstraint(
                "CK_OperationalDiagnosticsBundle_ComplianceStatus",
                "[ComplianceStatus] IN (1,2,3,4)");
            table.HasTrigger("TR_OperationalDiagnosticsBundle_AppendOnly");
        });

        builder.HasKey(x => x.Id);
        builder.HasAlternateKey(x => new { x.CompanyId, x.Id });
        builder.HasIndex(x => new { x.CompanyId, x.BundleCode })
            .HasDatabaseName("UX_OperationalDiagnosticsBundle_Company_BundleCode")
            .IsUnique();
        builder.HasIndex(x => new { x.CompanyId, x.CommandId })
            .HasDatabaseName("UX_OperationalDiagnosticsBundle_Company_CommandId")
            .IsUnique();
        builder.HasIndex(x => new { x.CompanyId, x.GeneratedAtUtc });

        builder.Property(x => x.BundleCode)
            .IsRequired()
            .HasMaxLength(64)
            .UseCollation(DatabaseTextSemantics.BusinessCodeCollation);
        builder.Property(x => x.ApplicationVersion)
            .IsRequired()
            .HasMaxLength(64);
        builder.Property(x => x.SchemaVersion)
            .IsRequired()
            .HasMaxLength(128);
        builder.Property(x => x.GitCommitSha)
            .IsRequired()
            .HasColumnType("char(40)")
            .HasMaxLength(40)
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
        builder.HasOne<ApplicationUser>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.GeneratedByUserId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.NoAction);
    }
}
