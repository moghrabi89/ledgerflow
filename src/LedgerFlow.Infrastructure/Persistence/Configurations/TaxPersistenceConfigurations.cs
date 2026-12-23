using LedgerFlow.Domain.Currencies;
using LedgerFlow.Domain.Entities;
using LedgerFlow.Domain.Taxes;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace LedgerFlow.Infrastructure.Persistence.Configurations;

public sealed class TaxCodeRecordConfiguration : IEntityTypeConfiguration<TaxCodeRecord>
{
    public void Configure(EntityTypeBuilder<TaxCodeRecord> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.ToTable("TaxCode", "acct", table =>
        {
            table.HasCheckConstraint("CK_TaxCode_Code", "LEN([Code]) BETWEEN 1 AND 20 AND REPLACE([Code], '-', '') COLLATE Latin1_General_100_BIN2 NOT LIKE '%[^A-Z0-9_]%'");
            table.HasCheckConstraint("CK_TaxCode_Direction", "[Direction] IN (1,2)");
            table.HasCheckConstraint("CK_TaxCode_SupplyLocation", "[SupplyLocation] IN (1,2,3)");
            table.HasCheckConstraint("CK_TaxCode_Treatment", "[Treatment] IN (1,2,3,4,5)");
        });
        builder.HasKey(x => x.Id);
        builder.HasAlternateKey(x => new { x.CompanyId, x.Id });
        builder.HasAlternateKey(x => new { x.CompanyId, x.Code });
        builder.HasIndex(x => new { x.CompanyId, x.TaxAccountId });
        builder.Property(x => x.Code).HasMaxLength(20).UseCollation(DatabaseTextSemantics.BusinessCodeCollation);
        builder.Property(x => x.NameEn).HasMaxLength(200);
        builder.Property(x => x.NameAr).HasMaxLength(200);
        builder.Property(x => x.IsActive).HasDefaultValue(true);
        builder.Property(x => x.CreatedAtUtc).HasColumnType("datetime2(7)").HasDefaultValueSql("SYSUTCDATETIME()");
        builder.Property(x => x.JoFotaraExemptionReasonCode).HasMaxLength(64);
        builder.Property(x => x.JoFotaraExemptionReasonText).HasMaxLength(500);
        builder.Property(x => x.RowVersion).IsRowVersion();
        builder.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<Account>().WithMany().HasForeignKey(x => new { x.CompanyId, x.TaxAccountId }).HasPrincipalKey(x => new { x.CompanyId, x.Id }).OnDelete(DeleteBehavior.NoAction);
    }
}

public sealed class TaxRateVersionRecordConfiguration : IEntityTypeConfiguration<TaxRateVersionRecord>
{
    public void Configure(EntityTypeBuilder<TaxRateVersionRecord> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.ToTable("TaxRateVersion", "acct", table =>
        {
            table.HasCheckConstraint("CK_TaxRateVersion_EffectiveInterval", "[EffectiveTo] IS NULL OR [EffectiveTo] >= [EffectiveFrom]");
            table.HasCheckConstraint("CK_TaxRateVersion_RatePercent", "[RatePercent] BETWEEN 0 AND 100");
            table.HasCheckConstraint("CK_TaxRateVersion_RecoverablePercent", "[RecoverablePercent] BETWEEN 0 AND 100");
            table.HasCheckConstraint("CK_TaxRateVersion_Source", "LEN(LTRIM(RTRIM([Source]))) > 0");
            table.HasCheckConstraint("CK_TaxRateVersion_Status", "[Status] IN (1,2,3)");
            table.HasCheckConstraint("CK_TaxRateVersion_Version", "[Version] > 0");
        });
        builder.HasKey(x => x.Id);
        builder.HasAlternateKey(x => new { x.CompanyId, x.Id });
        builder.HasAlternateKey(x => new { x.CompanyId, x.TaxCodeId, x.Id });
        builder.HasIndex(x => new { x.CompanyId, x.TaxCodeId, x.Version }).IsUnique();
        builder.Property(x => x.RatePercent).HasPrecision(7, 4);
        builder.Property(x => x.RecoverablePercent).HasPrecision(7, 4);
        builder.Property(x => x.Source).HasMaxLength(100).UseCollation(DatabaseTextSemantics.BusinessCodeCollation);
        builder.Property(x => x.SourceReference).HasMaxLength(200).UseCollation(DatabaseTextSemantics.BusinessCodeCollation);
        builder.Property(x => x.CreatedAtUtc).HasColumnType("datetime2(7)").HasDefaultValueSql("SYSUTCDATETIME()");
        builder.Property(x => x.RowVersion).IsRowVersion();
        builder.HasOne<TaxCodeRecord>().WithMany().HasForeignKey(x => new { x.CompanyId, x.TaxCodeId }).HasPrincipalKey(x => new { x.CompanyId, x.Id }).OnDelete(DeleteBehavior.NoAction);
    }
}

public sealed class JournalLineTaxFactConfiguration : IEntityTypeConfiguration<JournalLineTaxFact>
{
    public void Configure(EntityTypeBuilder<JournalLineTaxFact> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.ToTable("JournalLineTaxFact", "acct", table =>
        {
            table.HasCheckConstraint("CK_JournalLineTaxFact_AdjustmentKind", "[AdjustmentKind] IN (1,2,3)");
            table.HasCheckConstraint("CK_JournalLineTaxFact_Amounts", "[NetAmount] > 0 AND [TaxAmount] >= 0 AND [RecoverableTaxAmount] >= 0 AND [NonRecoverableTaxAmount] >= 0 AND [RecoverableTaxAmount] + [NonRecoverableTaxAmount] = [TaxAmount]");
            table.HasCheckConstraint("CK_JournalLineTaxFact_Dates", "[RateDate] <= [TaxPointDate]");
            table.HasCheckConstraint("CK_JournalLineTaxFact_PricingBasis", "[PricingBasis] IN (1,2)");
            table.HasTrigger("TR_JournalLineTaxFact_AppendOnly");
        });
        builder.HasKey(x => x.Id);
        builder.HasAlternateKey(x => new { x.CompanyId, x.Id });
        builder.HasIndex(x => new { x.CompanyId, x.JournalEntryLineId }).IsUnique();
        builder.HasIndex(x => new { x.CompanyId, x.TaxCodeId, x.TaxRateVersionId });
        builder.HasIndex(x => new { x.CompanyId, x.CurrencyCode });
        builder.HasIndex(x => new { x.CompanyId, x.ReversalOfTaxFactId }).IsUnique().HasFilter("[ReversalOfTaxFactId] IS NOT NULL");
        builder.Property(x => x.CurrencyCode).HasColumnType("char(3)").UseCollation(DatabaseTextSemantics.BusinessCodeCollation);
        builder.Property(x => x.NetAmount).HasPrecision(19, 6);
        builder.Property(x => x.TaxAmount).HasPrecision(19, 6);
        builder.Property(x => x.RecoverableTaxAmount).HasPrecision(19, 6);
        builder.Property(x => x.NonRecoverableTaxAmount).HasPrecision(19, 6);
        builder.Property(x => x.CreatedAtUtc).HasColumnType("datetime2(7)").HasDefaultValueSql("SYSUTCDATETIME()");
        builder.Property(x => x.RowVersion).IsRowVersion();
        builder.HasOne<JournalEntryLine>().WithMany().HasForeignKey(x => new { x.CompanyId, x.JournalEntryLineId }).HasPrincipalKey(x => new { x.CompanyId, x.Id }).OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<TaxCodeRecord>().WithMany().HasForeignKey(x => new { x.CompanyId, x.TaxCodeId }).HasPrincipalKey(x => new { x.CompanyId, x.Id }).OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<TaxRateVersionRecord>().WithMany().HasForeignKey(x => new { x.CompanyId, x.TaxCodeId, x.TaxRateVersionId }).HasPrincipalKey(x => new { x.CompanyId, x.TaxCodeId, x.Id }).OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<CurrencyMaster>().WithMany().HasForeignKey(x => new { x.CompanyId, x.CurrencyCode }).HasPrincipalKey(x => new { x.CompanyId, x.Code }).OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<JournalLineTaxFact>().WithMany().HasForeignKey(x => new { x.CompanyId, x.ReversalOfTaxFactId }).HasPrincipalKey(x => new { x.CompanyId, x.Id }).OnDelete(DeleteBehavior.NoAction);
    }
}

public sealed class TaxPeriodRecordConfiguration : IEntityTypeConfiguration<TaxPeriodRecord>
{
    public void Configure(EntityTypeBuilder<TaxPeriodRecord> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.ToTable("TaxPeriod", "acct", table =>
        {
            table.HasCheckConstraint("CK_TaxPeriod_Interval", "[EndDate] >= [StartDate]");
            table.HasCheckConstraint("CK_TaxPeriod_Status", "[Status] IN (1,2,3)");
            table.HasCheckConstraint("CK_TaxPeriod_StatusChange", "([StatusChangedByUserId] IS NULL AND [StatusChangedAtUtc] IS NULL) OR ([StatusChangedByUserId] IS NOT NULL AND [StatusChangedAtUtc] IS NOT NULL)");
        });
        builder.HasKey(x => x.Id);
        builder.HasAlternateKey(x => new { x.CompanyId, x.Id });
        builder.HasIndex(x => new { x.CompanyId, x.StartDate }).IsUnique();
        builder.HasIndex(x => new { x.CompanyId, x.EndDate });
        builder.Property(x => x.CreatedAtUtc).HasColumnType("datetime2(7)");
        builder.Property(x => x.StatusChangedAtUtc).HasColumnType("datetime2(7)");
        builder.Property(x => x.StatusReason).HasMaxLength(500);
        builder.Property(x => x.RowVersion).IsRowVersion();
        builder.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.NoAction);
    }
}

public sealed class TaxRegimeActivationRecordConfiguration : IEntityTypeConfiguration<TaxRegimeActivationRecord>
{
    public void Configure(EntityTypeBuilder<TaxRegimeActivationRecord> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.ToTable("TaxRegimeActivation", "acct", table =>
        {
            table.HasCheckConstraint("CK_TaxRegimeActivation_AuthorityReference", "LEN(LTRIM(RTRIM([AuthorityReference]))) > 0");
            table.HasCheckConstraint("CK_TaxRegimeActivation_ReviewReference", "LEN(LTRIM(RTRIM([ProfessionalReviewReference]))) > 0");
            table.HasCheckConstraint("CK_TaxRegimeActivation_Validity", "[ReviewValidUntil] >= [AuthorityVerifiedOn] AND DATEDIFF(day, [AuthorityVerifiedOn], [ReviewValidUntil]) <= 366");
        });
        builder.HasKey(x => x.Id);
        builder.HasIndex(x => x.CompanyId).IsUnique();
        builder.Property(x => x.AuthorityReference).HasMaxLength(200);
        builder.Property(x => x.ProfessionalReviewReference).HasMaxLength(200);
        builder.Property(x => x.UpdatedAtUtc).HasColumnType("datetime2(7)");
        builder.Property(x => x.RowVersion).IsRowVersion();
        builder.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.NoAction);
    }
}
