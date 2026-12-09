using LedgerFlow.Domain.Documents;
using LedgerFlow.Domain.Entities;
using LedgerFlow.Domain.Privacy;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace LedgerFlow.Infrastructure.Persistence.Configurations;

public sealed class DocumentEvidenceConfiguration
    : IEntityTypeConfiguration<DocumentEvidence>
{
    public void Configure(EntityTypeBuilder<DocumentEvidence> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("Evidence", "docs", table =>
        {
            table.HasCheckConstraint(
                "CK_DocumentEvidence_Classification",
                "[Classification] BETWEEN 0 AND 4");
            table.HasCheckConstraint(
                "CK_DocumentEvidence_CurrentVersion",
                "[CurrentVersionNumber] > 0");
        });
        builder.HasKey(x => x.Id);
        builder.HasAlternateKey(x => new { x.CompanyId, x.Id });
        builder.HasIndex(x => new { x.CompanyId, x.PrivacyGovernedRecordId });
        builder.HasIndex(x => new
        {
            x.CompanyId,
            x.PrivacyGovernedRecordId,
            x.DocumentType
        });
        builder.HasIndex(x => new { x.CompanyId, x.CreatedByUserId });

        builder.Property(x => x.DocumentType)
            .HasMaxLength(100)
            .UseCollation(DatabaseTextSemantics.BusinessCodeCollation);
        builder.Property(x => x.CreatedAtUtc)
            .HasColumnType("datetime2(7)")
            .HasDefaultValueSql("SYSUTCDATETIME()");
        builder.Property(x => x.RowVersion).IsRowVersion();

        builder.HasOne<Company>()
            .WithMany()
            .HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<PrivacyGovernedRecord>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.PrivacyGovernedRecordId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<ApplicationUser>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.CreatedByUserId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.NoAction);
    }
}

public sealed class DocumentEvidenceVersionConfiguration
    : IEntityTypeConfiguration<DocumentEvidenceVersion>
{
    public void Configure(EntityTypeBuilder<DocumentEvidenceVersion> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("EvidenceVersion", "docs", table =>
        {
            table.HasCheckConstraint(
                "CK_DocumentEvidenceVersion_Number",
                "[VersionNumber] > 0");
            table.HasCheckConstraint(
                "CK_DocumentEvidenceVersion_Length",
                "[ContentLengthBytes] > 0");
            table.HasCheckConstraint(
                "CK_DocumentEvidenceVersion_Hash",
                "LEN([ContentHashSha256]) = 64");
        });
        builder.HasKey(x => x.Id);
        builder.HasIndex(x => new { x.CompanyId, x.DocumentEvidenceId });
        builder.HasIndex(x => new
        {
            x.CompanyId,
            x.DocumentEvidenceId,
            x.VersionNumber
        }).IsUnique();
        builder.HasIndex(x => new { x.CompanyId, x.StorageKey }).IsUnique();
        builder.HasIndex(x => new { x.CompanyId, x.UploadedByUserId });

        builder.Property(x => x.FileName).HasMaxLength(255);
        builder.Property(x => x.ContentType).HasMaxLength(200);
        builder.Property(x => x.ContentHashSha256)
            .HasMaxLength(64)
            .UseCollation(DatabaseTextSemantics.BusinessCodeCollation);
        builder.Property(x => x.StorageKey)
            .HasMaxLength(200)
            .UseCollation(DatabaseTextSemantics.BusinessCodeCollation);
        builder.Property(x => x.UploadedAtUtc).HasColumnType("datetime2(7)");

        builder.HasOne<Company>()
            .WithMany()
            .HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<DocumentEvidence>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.DocumentEvidenceId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<ApplicationUser>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.UploadedByUserId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.NoAction);
    }
}
