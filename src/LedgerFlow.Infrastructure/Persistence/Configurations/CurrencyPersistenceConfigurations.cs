using LedgerFlow.Domain.Currencies;
using LedgerFlow.Domain.Entities;
using LedgerFlow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace LedgerFlow.Infrastructure.Persistence.Configurations;

public sealed class CurrencyMasterConfiguration : IEntityTypeConfiguration<CurrencyMaster>
{
    public void Configure(EntityTypeBuilder<CurrencyMaster> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.ToTable("Currency", "acct", table =>
        {
            table.HasCheckConstraint("CK_Currency_Code", "DATALENGTH([Code]) = 3 AND [Code] COLLATE Latin1_General_100_BIN2 NOT LIKE '%[^A-Z]%'");
            table.HasCheckConstraint("CK_Currency_Scale", "[Scale] BETWEEN 0 AND 6");
            table.HasCheckConstraint("CK_Currency_JodScale", "[Code] <> 'JOD' OR [Scale] = 3");
        });
        builder.HasKey(x => x.Id);
        builder.HasAlternateKey(x => new { x.CompanyId, x.Id });
        builder.HasAlternateKey(x => new { x.CompanyId, x.Code });
        builder.Property(x => x.Code).HasColumnType("char(3)").UseCollation(DatabaseTextSemantics.BusinessCodeCollation);
        builder.Property(x => x.IsActive).HasDefaultValue(true);
        builder.Property(x => x.CreatedAtUtc).HasColumnType("datetime2(7)").HasDefaultValueSql("SYSUTCDATETIME()");
        builder.Property(x => x.RowVersion).IsRowVersion();
        builder.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.NoAction);
    }
}

public sealed class ExchangeRateRecordConfiguration : IEntityTypeConfiguration<ExchangeRateRecord>
{
    public void Configure(EntityTypeBuilder<ExchangeRateRecord> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.ToTable("ExchangeRate", "acct", table =>
        {
            table.HasCheckConstraint("CK_ExchangeRate_CurrencyPair", "[TransactionCurrencyCode] <> [BaseCurrencyCode]");
            table.HasCheckConstraint("CK_ExchangeRate_Rate", "[Rate] > 0");
            table.HasCheckConstraint("CK_ExchangeRate_Source", "LEN(LTRIM(RTRIM([Source]))) > 0");
        });
        builder.HasKey(x => x.Id);
        builder.HasAlternateKey(x => new { x.CompanyId, x.Id });
        builder.HasIndex(x => new { x.CompanyId, x.TransactionCurrencyCode });
        builder.HasIndex(x => new { x.CompanyId, x.BaseCurrencyCode });
        builder.HasIndex(x => new { x.CompanyId, x.TransactionCurrencyCode, x.BaseCurrencyCode, x.EffectiveDate, x.Source, x.SourceReference }).IsUnique();
        builder.Property(x => x.TransactionCurrencyCode).HasColumnType("char(3)").UseCollation(DatabaseTextSemantics.BusinessCodeCollation);
        builder.Property(x => x.BaseCurrencyCode).HasColumnType("char(3)").UseCollation(DatabaseTextSemantics.BusinessCodeCollation);
        builder.Property(x => x.Rate).HasPrecision(28, 12);
        builder.Property(x => x.Source).HasMaxLength(100).UseCollation(DatabaseTextSemantics.BusinessCodeCollation);
        builder.Property(x => x.SourceReference).HasMaxLength(200).UseCollation(DatabaseTextSemantics.BusinessCodeCollation);
        builder.Property(x => x.CreatedAtUtc).HasColumnType("datetime2(7)").HasDefaultValueSql("SYSUTCDATETIME()");
        builder.Property(x => x.RowVersion).IsRowVersion();
        builder.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<CurrencyMaster>().WithMany().HasForeignKey(x => new { x.CompanyId, x.TransactionCurrencyCode }).HasPrincipalKey(x => new { x.CompanyId, x.Code }).OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<CurrencyMaster>().WithMany().HasForeignKey(x => new { x.CompanyId, x.BaseCurrencyCode }).HasPrincipalKey(x => new { x.CompanyId, x.Code }).OnDelete(DeleteBehavior.NoAction);
    }
}

public sealed class JournalLineCurrencyFactConfiguration : IEntityTypeConfiguration<JournalLineCurrencyFact>
{
    public void Configure(EntityTypeBuilder<JournalLineCurrencyFact> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.ToTable("JournalLineCurrencyFact", "acct", table =>
        {
            table.HasCheckConstraint("CK_JournalLineCurrencyFact_CurrencyPair", "[TransactionCurrencyCode] <> [BaseCurrencyCode]");
            table.HasCheckConstraint("CK_JournalLineCurrencyFact_TransactionAmount", "[TransactionAmount] > 0");
            table.HasCheckConstraint("CK_JournalLineCurrencyFact_Rate", "[Rate] > 0");
            table.HasCheckConstraint("CK_JournalLineCurrencyFact_Source", "LEN(LTRIM(RTRIM([RateSource]))) > 0");
            table.HasTrigger("TR_JournalLineCurrencyFact_AppendOnly");
        });
        builder.HasKey(x => x.Id);
        builder.HasAlternateKey(x => new { x.CompanyId, x.Id });
        builder.HasIndex(x => new { x.CompanyId, x.JournalEntryLineId }).IsUnique();
        builder.HasIndex(x => new { x.CompanyId, x.TransactionCurrencyCode });
        builder.HasIndex(x => new { x.CompanyId, x.BaseCurrencyCode });
        builder.HasIndex(x => new { x.CompanyId, x.ExchangeRateRecordId });
        builder.Property(x => x.TransactionCurrencyCode).HasColumnType("char(3)").UseCollation(DatabaseTextSemantics.BusinessCodeCollation);
        builder.Property(x => x.TransactionAmount).HasPrecision(19, 6);
        builder.Property(x => x.BaseCurrencyCode).HasColumnType("char(3)").UseCollation(DatabaseTextSemantics.BusinessCodeCollation);
        builder.Property(x => x.Rate).HasPrecision(28, 12);
        builder.Property(x => x.RateSource).HasMaxLength(100).UseCollation(DatabaseTextSemantics.BusinessCodeCollation);
        builder.Property(x => x.RateSourceReference).HasMaxLength(200).UseCollation(DatabaseTextSemantics.BusinessCodeCollation);
        builder.Property(x => x.CreatedAtUtc).HasColumnType("datetime2(7)").HasDefaultValueSql("SYSUTCDATETIME()");
        builder.Property(x => x.RowVersion).IsRowVersion();
        builder.HasOne<JournalEntryLine>().WithMany().HasForeignKey(x => new { x.CompanyId, x.JournalEntryLineId }).HasPrincipalKey(x => new { x.CompanyId, x.Id }).OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<CurrencyMaster>().WithMany().HasForeignKey(x => new { x.CompanyId, x.TransactionCurrencyCode }).HasPrincipalKey(x => new { x.CompanyId, x.Code }).OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<CurrencyMaster>().WithMany().HasForeignKey(x => new { x.CompanyId, x.BaseCurrencyCode }).HasPrincipalKey(x => new { x.CompanyId, x.Code }).OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<ExchangeRateRecord>().WithMany().HasForeignKey(x => new { x.CompanyId, x.ExchangeRateRecordId }).HasPrincipalKey(x => new { x.CompanyId, x.Id }).OnDelete(DeleteBehavior.NoAction);
    }
}


public sealed class FxRevaluationRunConfiguration : IEntityTypeConfiguration<FxRevaluationRun>
{
    public void Configure(EntityTypeBuilder<FxRevaluationRun> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.ToTable("FxRevaluationRun", "acct", table =>
        {
            table.HasCheckConstraint("CK_FxRevaluationRun_CurrencyPair", "[TransactionCurrencyCode] <> [BaseCurrencyCode]");
            table.HasCheckConstraint("CK_FxRevaluationRun_Rate", "[Rate] > 0");
            table.HasCheckConstraint("CK_FxRevaluationRun_RequestHash", "DATALENGTH([RequestHash]) = 32");
            table.HasCheckConstraint("CK_FxRevaluationRun_Accounts", "[UnrealizedGainAccountId] <> [UnrealizedLossAccountId]");
            table.HasCheckConstraint("CK_FxRevaluationRun_Dates", "[PostingDate] = [RevaluationDate] AND [RateEffectiveDate] <= [RevaluationDate]");
            table.HasCheckConstraint("CK_FxRevaluationRun_Status", "[Status] IN (0,1,2)");
            table.HasCheckConstraint(
                "CK_FxRevaluationRun_Lifecycle",
                "([Status] = 0 AND [JournalEntryId] IS NULL AND [ReversalJournalEntryId] IS NULL AND [ReversedByUserId] IS NULL AND [ReversedAtUtc] IS NULL) OR " +
                "([Status] = 1 AND [JournalEntryId] IS NOT NULL AND [ReversalJournalEntryId] IS NULL AND [ReversedByUserId] IS NULL AND [ReversedAtUtc] IS NULL) OR " +
                "([Status] = 2 AND [JournalEntryId] IS NOT NULL AND [ReversalJournalEntryId] IS NOT NULL AND [ReversedByUserId] IS NOT NULL AND [ReversedAtUtc] IS NOT NULL)");
            table.HasTrigger("TR_FxRevaluationRun_ImmutablePosted");
        });
        builder.HasKey(x => x.Id);
        builder.HasAlternateKey(x => new { x.CompanyId, x.Id });
        builder.HasIndex(x => new { x.CompanyId, x.RunKey }).IsUnique();
        builder.HasIndex(x => new { x.CompanyId, x.JournalEntryId })
            .IsUnique()
            .HasFilter("[JournalEntryId] IS NOT NULL");
        builder.HasIndex(x => new { x.CompanyId, x.ReversalJournalEntryId })
            .IsUnique()
            .HasFilter("[ReversalJournalEntryId] IS NOT NULL");
        builder.HasIndex(x => new { x.CompanyId, x.RevaluationDate, x.TransactionCurrencyCode });

        builder.Property(x => x.RunKey).HasMaxLength(100).UseCollation(DatabaseTextSemantics.BusinessCodeCollation);
        builder.Property(x => x.TransactionCurrencyCode).HasColumnType("char(3)").UseCollation(DatabaseTextSemantics.BusinessCodeCollation);
        builder.Property(x => x.BaseCurrencyCode).HasColumnType("char(3)").UseCollation(DatabaseTextSemantics.BusinessCodeCollation);
        builder.Property(x => x.Rate).HasPrecision(28, 12);
        builder.Property(x => x.RateSource).HasMaxLength(100).UseCollation(DatabaseTextSemantics.BusinessCodeCollation);
        builder.Property(x => x.RateSourceReference).HasMaxLength(200).UseCollation(DatabaseTextSemantics.BusinessCodeCollation);
        builder.Property(x => x.RequestHash).HasColumnType("binary(32)").HasMaxLength(32);
        builder.Property(x => x.CreatedAtUtc).HasColumnType("datetime2(7)").HasDefaultValueSql("SYSUTCDATETIME()");
        builder.Property(x => x.ReversedAtUtc).HasColumnType("datetime2(7)");
        builder.Property(x => x.RowVersion).IsRowVersion();

        builder.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<CurrencyMaster>().WithMany().HasForeignKey(x => new { x.CompanyId, x.TransactionCurrencyCode }).HasPrincipalKey(x => new { x.CompanyId, x.Code }).OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<CurrencyMaster>().WithMany().HasForeignKey(x => new { x.CompanyId, x.BaseCurrencyCode }).HasPrincipalKey(x => new { x.CompanyId, x.Code }).OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<ExchangeRateRecord>().WithMany().HasForeignKey(x => new { x.CompanyId, x.ExchangeRateRecordId }).HasPrincipalKey(x => new { x.CompanyId, x.Id }).OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<Account>().WithMany().HasForeignKey(x => new { x.CompanyId, x.UnrealizedGainAccountId }).HasPrincipalKey(x => new { x.CompanyId, x.Id }).OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<Account>().WithMany().HasForeignKey(x => new { x.CompanyId, x.UnrealizedLossAccountId }).HasPrincipalKey(x => new { x.CompanyId, x.Id }).OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<JournalEntry>().WithMany().HasForeignKey(x => new { x.CompanyId, x.JournalEntryId }).HasPrincipalKey(x => new { x.CompanyId, x.Id }).OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<JournalEntry>().WithMany().HasForeignKey(x => new { x.CompanyId, x.ReversalJournalEntryId }).HasPrincipalKey(x => new { x.CompanyId, x.Id }).OnDelete(DeleteBehavior.NoAction);
    }
}

public sealed class FxRevaluationLineConfiguration : IEntityTypeConfiguration<FxRevaluationLine>
{
    public void Configure(EntityTypeBuilder<FxRevaluationLine> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.ToTable("FxRevaluationLine", "acct", table =>
        {
            table.HasCheckConstraint("CK_FxRevaluationLine_ExposureKind", "[ExposureKind] IN (1,2,3,4)");
            table.HasCheckConstraint("CK_FxRevaluationLine_OpenAmount", "[OpenTransactionAmount] > 0");
            table.HasCheckConstraint("CK_FxRevaluationLine_CarryingAmount", "[PriorBaseCarryingAmount] > 0");
            table.HasCheckConstraint("CK_FxRevaluationLine_RevaluedAmount", "[RevaluedBaseAmount] > 0");
            table.HasCheckConstraint("CK_FxRevaluationLine_ActiveEffect", "[IsActiveEffect] = 0 OR [SignedGainLossAmount] <> 0");
            table.HasTrigger("TR_FxRevaluationLine_ImmutablePosted");
        });
        builder.HasKey(x => x.Id);
        builder.HasAlternateKey(x => new { x.CompanyId, x.Id });
        builder.HasIndex(x => new { x.CompanyId, x.FxRevaluationRunId, x.SourceJournalLineCurrencyFactId }).IsUnique();
        builder.HasIndex(x => new { x.CompanyId, x.SourceJournalLineCurrencyFactId })
            .IsUnique()
            .HasFilter("[IsActiveEffect] = 1");

        builder.Property(x => x.OpenTransactionAmount).HasPrecision(19, 6);
        builder.Property(x => x.PriorBaseCarryingAmount).HasPrecision(19, 6);
        builder.Property(x => x.RevaluedBaseAmount).HasPrecision(19, 6);
        builder.Property(x => x.SignedGainLossAmount).HasPrecision(19, 6);
        builder.Property(x => x.CreatedAtUtc).HasColumnType("datetime2(7)").HasDefaultValueSql("SYSUTCDATETIME()");

        builder.HasOne<FxRevaluationRun>().WithMany().HasForeignKey(x => new { x.CompanyId, x.FxRevaluationRunId }).HasPrincipalKey(x => new { x.CompanyId, x.Id }).OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<JournalLineCurrencyFact>().WithMany().HasForeignKey(x => new { x.CompanyId, x.SourceJournalLineCurrencyFactId }).HasPrincipalKey(x => new { x.CompanyId, x.Id }).OnDelete(DeleteBehavior.NoAction);
    }
}
