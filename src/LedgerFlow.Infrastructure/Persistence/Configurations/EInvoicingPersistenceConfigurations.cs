using LedgerFlow.Domain.EInvoicing;
using LedgerFlow.Domain.Entities;
using LedgerFlow.Domain.Integrations;
using LedgerFlow.Domain.Sales;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace LedgerFlow.Infrastructure.Persistence.Configurations;

public sealed class EInvoiceCompanyConfigurationRecordConfiguration
    : IEntityTypeConfiguration<EInvoiceCompanyConfigurationRecord>
{
    public void Configure(EntityTypeBuilder<EInvoiceCompanyConfigurationRecord> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("EInvoiceCompanyConfiguration", "integration", table =>
        {
            table.HasCheckConstraint(
                "CK_EInvoiceCompanyConfiguration_ProductionGate",
                "[ActivationState] <> 2 OR ([IsEnabled] = 1 AND [IsSandboxVerified] = 1 AND [IstdGuideReference] IS NOT NULL AND [ProfessionalReviewReference] IS NOT NULL)");
        });

        builder.HasKey(x => x.Id);
        builder.HasIndex(x => new { x.CompanyId, x.EnvironmentKey }).IsUnique();

        builder.Property(x => x.EnvironmentKey)
            .IsRequired()
            .HasMaxLength(32)
            .UseCollation(DatabaseTextSemantics.BusinessCodeCollation);
        builder.Property(x => x.EndpointUrl)
            .IsRequired()
            .HasMaxLength(512);
        builder.Property(x => x.CredentialKey)
            .IsRequired()
            .HasMaxLength(128)
            .UseCollation(DatabaseTextSemantics.BusinessCodeCollation);
        builder.Property(x => x.IstdGuideReference).HasMaxLength(128);
        builder.Property(x => x.ProfessionalReviewReference).HasMaxLength(128);
        builder.Property(x => x.RowVersion).IsRowVersion();

        builder.HasOne<Company>()
            .WithMany()
            .HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.NoAction);
    }
}

public sealed class EInvoiceSubmissionRecordConfiguration
    : IEntityTypeConfiguration<EInvoiceSubmissionRecord>
{
    public void Configure(EntityTypeBuilder<EInvoiceSubmissionRecord> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("EInvoiceSubmission", "integration", table =>
        {
            table.HasCheckConstraint(
                "CK_EInvoiceSubmission_VerifiedAccepted",
                "[Status] <> 2 OR ([QrCode] IS NOT NULL AND [SignedXmlSha256Hex] IS NOT NULL AND [AcceptedAtUtc] IS NOT NULL)");
            table.HasCheckConstraint(
                "CK_EInvoiceSubmission_CreditNoteRequirements",
                "[DocumentTypeCode] <> 381 OR ([OriginalInvoiceUuid] IS NOT NULL AND [CreditNoteReason] IS NOT NULL)");
            table.HasTrigger("TR_EInvoiceSubmission_ImmutableAccepted");
        });

        builder.HasKey(x => x.Id);
        builder.HasIndex(x => new { x.CompanyId, x.CustomerDocumentId }).IsUnique();
        builder.HasIndex(x => new { x.CompanyId, x.InvoiceUuid }).IsUnique();
        builder.HasIndex(x => new { x.CompanyId, x.Status, x.UpdatedAtUtc });

        builder.Property(x => x.SubtypeCode)
            .IsRequired()
            .HasMaxLength(16)
            .UseCollation(DatabaseTextSemantics.BusinessCodeCollation);
        builder.Property(x => x.PayloadSha256Hex)
            .IsRequired()
            .HasMaxLength(64)
            .UseCollation(DatabaseTextSemantics.BusinessCodeCollation);
        builder.Property(x => x.CreditNoteReason).HasMaxLength(500);
        builder.Property(x => x.SignedXmlSha256Hex)
            .HasMaxLength(64)
            .UseCollation(DatabaseTextSemantics.BusinessCodeCollation);
        builder.Property(x => x.LastErrorCode)
            .HasMaxLength(64)
            .UseCollation(DatabaseTextSemantics.BusinessCodeCollation);
        builder.Property(x => x.LastSafeMessage).HasMaxLength(1000);
        builder.Property(x => x.RowVersion).IsRowVersion();

        builder.HasOne<Company>()
            .WithMany()
            .HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<CustomerDocument>()
            .WithMany()
            .HasForeignKey(x => x.CustomerDocumentId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<IntegrationOutboxMessage>()
            .WithMany()
            .HasForeignKey(x => x.OutboxMessageId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
