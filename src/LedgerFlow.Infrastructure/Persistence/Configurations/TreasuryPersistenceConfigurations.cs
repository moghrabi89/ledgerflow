using LedgerFlow.Domain.Entities;
using LedgerFlow.Domain.Treasury;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace LedgerFlow.Infrastructure.Persistence.Configurations;

public sealed class TreasuryAccountRecordConfiguration : IEntityTypeConfiguration<TreasuryAccountRecord>
{
    public void Configure(EntityTypeBuilder<TreasuryAccountRecord> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("TreasuryAccount", "acct");
        builder.HasKey(x => x.Id);
        builder.HasIndex(x => new { x.CompanyId, x.Code }).IsUnique();
        builder.HasIndex(x => new { x.CompanyId, x.GlAccountId }).IsUnique();

        builder.Property(x => x.Code)
            .IsRequired()
            .HasMaxLength(32)
            .UseCollation(DatabaseTextSemantics.BusinessCodeCollation);
        builder.Property(x => x.Name)
            .IsRequired()
            .HasMaxLength(200);
        builder.Property(x => x.CurrencyCode)
            .IsRequired()
            .HasMaxLength(3)
            .UseCollation(DatabaseTextSemantics.BusinessCodeCollation);
        builder.Property(x => x.BankName).HasMaxLength(200);
        builder.Property(x => x.AccountNumberOrIban)
            .HasMaxLength(64)
            .UseCollation(DatabaseTextSemantics.BusinessCodeCollation);
        builder.Property(x => x.SwiftBic)
            .HasMaxLength(32)
            .UseCollation(DatabaseTextSemantics.BusinessCodeCollation);
        builder.Property(x => x.OverdraftLimit).HasPrecision(19, 4);
        builder.Property(x => x.ImprestLimit).HasPrecision(19, 4);
        builder.Property(x => x.RowVersion).IsRowVersion();

        builder.HasOne<Company>()
            .WithMany()
            .HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Account>()
            .WithMany()
            .HasForeignKey(x => x.GlAccountId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class BankStatementImportRecordConfiguration : IEntityTypeConfiguration<BankStatementImportRecord>
{
    public void Configure(EntityTypeBuilder<BankStatementImportRecord> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("BankStatementImport", "acct", table =>
        {
            table.HasTrigger("TR_BankStatementImport_AppendOnly");
        });
        builder.HasKey(x => x.Id);
        builder.HasIndex(x => new { x.CompanyId, x.TreasuryAccountId, x.FingerprintSha256 }).IsUnique();

        builder.Property(x => x.StatementReference)
            .IsRequired()
            .HasMaxLength(128);
        builder.Property(x => x.FingerprintSha256)
            .IsRequired()
            .HasMaxLength(64)
            .UseCollation(DatabaseTextSemantics.BusinessCodeCollation);
        builder.Property(x => x.OpeningBalance).HasPrecision(19, 4);
        builder.Property(x => x.ClosingBalance).HasPrecision(19, 4);
        builder.Property(x => x.RowVersion).IsRowVersion();

        builder.HasOne<Company>()
            .WithMany()
            .HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<TreasuryAccountRecord>()
            .WithMany()
            .HasForeignKey(x => x.TreasuryAccountId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class BankStatementLineRecordConfiguration : IEntityTypeConfiguration<BankStatementLineRecord>
{
    public void Configure(EntityTypeBuilder<BankStatementLineRecord> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("BankStatementLine", "acct", table =>
        {
            table.HasTrigger("TR_BankStatementLine_ImmutableMatched");
        });
        builder.HasKey(x => x.Id);
        builder.HasIndex(x => new { x.CompanyId, x.BankStatementImportId, x.LineNumber }).IsUnique();

        builder.Property(x => x.Description)
            .IsRequired()
            .HasMaxLength(500);
        builder.Property(x => x.Reference).HasMaxLength(128);
        builder.Property(x => x.DebitAmount).HasPrecision(19, 4);
        builder.Property(x => x.CreditAmount).HasPrecision(19, 4);
        builder.Property(x => x.SignedAmount).HasPrecision(19, 4);
        builder.Property(x => x.RunningBalance).HasPrecision(19, 4);
        builder.Property(x => x.RowVersion).IsRowVersion();

        builder.HasOne<Company>()
            .WithMany()
            .HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<BankStatementImportRecord>()
            .WithMany()
            .HasForeignKey(x => x.BankStatementImportId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class BankReconciliationRecordConfiguration : IEntityTypeConfiguration<BankReconciliationRecord>
{
    public void Configure(EntityTypeBuilder<BankReconciliationRecord> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("BankReconciliation", "acct", table =>
        {
            table.HasCheckConstraint(
                "CK_BankReconciliation_FinalizedBalanced",
                "[Status] <> 2 OR ([Difference] = 0 AND [FinalizedAtUtc] IS NOT NULL)");
            table.HasTrigger("TR_BankReconciliation_ImmutableFinalized");
        });

        builder.HasKey(x => x.Id);
        builder.HasIndex(x => new { x.CompanyId, x.TreasuryAccountId, x.StatementDate });

        builder.Property(x => x.BookBalance).HasPrecision(19, 4);
        builder.Property(x => x.StatementClosingBalance).HasPrecision(19, 4);
        builder.Property(x => x.OutstandingDepositsTotal).HasPrecision(19, 4);
        builder.Property(x => x.UnpresentedChequesTotal).HasPrecision(19, 4);
        builder.Property(x => x.Difference).HasPrecision(19, 4);
        builder.Property(x => x.RowVersion).IsRowVersion();

        builder.HasOne<Company>()
            .WithMany()
            .HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<TreasuryAccountRecord>()
            .WithMany()
            .HasForeignKey(x => x.TreasuryAccountId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<BankStatementImportRecord>()
            .WithMany()
            .HasForeignKey(x => x.BankStatementImportId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class BankReconciliationMatchRecordConfiguration : IEntityTypeConfiguration<BankReconciliationMatchRecord>
{
    public void Configure(EntityTypeBuilder<BankReconciliationMatchRecord> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("BankReconciliationMatch", "acct", table =>
        {
            table.HasTrigger("TR_BankReconciliationMatch_ImmutableFinalized");
        });

        builder.HasKey(x => x.Id);
        builder.HasIndex(x => new { x.CompanyId, x.JournalEntryLineId }).IsUnique();

        builder.Property(x => x.MatchedAmount).HasPrecision(19, 4);
        builder.Property(x => x.MatchEvidence)
            .IsRequired()
            .HasMaxLength(500);

        builder.HasOne<Company>()
            .WithMany()
            .HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<BankReconciliationRecord>()
            .WithMany()
            .HasForeignKey(x => x.BankReconciliationId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<BankStatementLineRecord>()
            .WithMany()
            .HasForeignKey(x => x.BankStatementLineId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<JournalEntryLine>()
            .WithMany()
            .HasForeignKey(x => x.JournalEntryLineId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class ChequeRegisterRecordConfiguration : IEntityTypeConfiguration<ChequeRegisterRecord>
{
    public void Configure(EntityTypeBuilder<ChequeRegisterRecord> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("ChequeRegister", "acct", table =>
        {
            table.HasCheckConstraint(
                "CK_ChequeRegister_Dates",
                "[MaturityDate] >= [IssueDate]");
        });

        builder.HasKey(x => x.Id);
        builder.HasIndex(x => new { x.CompanyId, x.TreasuryAccountId, x.Direction, x.ChequeNumber }).IsUnique();

        builder.Property(x => x.ChequeNumber)
            .IsRequired()
            .HasMaxLength(64)
            .UseCollation(DatabaseTextSemantics.BusinessCodeCollation);
        builder.Property(x => x.Amount).HasPrecision(19, 4);
        builder.Property(x => x.CurrencyCode)
            .IsRequired()
            .HasMaxLength(3)
            .UseCollation(DatabaseTextSemantics.BusinessCodeCollation);
        builder.Property(x => x.BounceReason).HasMaxLength(500);
        builder.Property(x => x.RowVersion).IsRowVersion();

        builder.HasOne<Company>()
            .WithMany()
            .HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<TreasuryAccountRecord>()
            .WithMany()
            .HasForeignKey(x => x.TreasuryAccountId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class TreasuryTransferRecordConfiguration : IEntityTypeConfiguration<TreasuryTransferRecord>
{
    public void Configure(EntityTypeBuilder<TreasuryTransferRecord> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("TreasuryTransfer", "acct", table =>
        {
            table.HasCheckConstraint(
                "CK_TreasuryTransfer_DistinctAccounts",
                "[SourceTreasuryAccountId] <> [DestinationTreasuryAccountId]");
            table.HasTrigger("TR_TreasuryTransfer_ImmutablePosted");
        });

        builder.HasKey(x => x.Id);
        builder.HasIndex(x => new { x.CompanyId, x.TransferNumber }).IsUnique();

        builder.Property(x => x.TransferNumber)
            .IsRequired()
            .HasMaxLength(64)
            .UseCollation(DatabaseTextSemantics.BusinessCodeCollation);
        builder.Property(x => x.SourceAmount).HasPrecision(19, 4);
        builder.Property(x => x.SourceCurrencyCode)
            .IsRequired()
            .HasMaxLength(3)
            .UseCollation(DatabaseTextSemantics.BusinessCodeCollation);
        builder.Property(x => x.ExchangeRate).HasPrecision(19, 12);
        builder.Property(x => x.BaseAmount).HasPrecision(19, 4);
        builder.Property(x => x.Description)
            .IsRequired()
            .HasMaxLength(500);
        builder.Property(x => x.RowVersion).IsRowVersion();

        builder.HasOne<Company>()
            .WithMany()
            .HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<TreasuryAccountRecord>()
            .WithMany()
            .HasForeignKey(x => x.SourceTreasuryAccountId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<TreasuryAccountRecord>()
            .WithMany()
            .HasForeignKey(x => x.DestinationTreasuryAccountId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class TreasuryAdjustmentRecordConfiguration : IEntityTypeConfiguration<TreasuryAdjustmentRecord>
{
    public void Configure(EntityTypeBuilder<TreasuryAdjustmentRecord> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("TreasuryAdjustment", "acct", table =>
        {
            table.HasTrigger("TR_TreasuryAdjustment_ImmutablePosted");
        });
        builder.HasKey(x => x.Id);
        builder.HasIndex(x => new { x.CompanyId, x.AdjustmentNumber }).IsUnique();

        builder.Property(x => x.AdjustmentNumber)
            .IsRequired()
            .HasMaxLength(64)
            .UseCollation(DatabaseTextSemantics.BusinessCodeCollation);
        builder.Property(x => x.Amount).HasPrecision(19, 4);
        builder.Property(x => x.CurrencyCode)
            .IsRequired()
            .HasMaxLength(3)
            .UseCollation(DatabaseTextSemantics.BusinessCodeCollation);
        builder.Property(x => x.ExchangeRate).HasPrecision(19, 12);
        builder.Property(x => x.BaseAmount).HasPrecision(19, 4);
        builder.Property(x => x.Description)
            .IsRequired()
            .HasMaxLength(500);
        builder.Property(x => x.RowVersion).IsRowVersion();

        builder.HasOne<Company>()
            .WithMany()
            .HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<TreasuryAccountRecord>()
            .WithMany()
            .HasForeignKey(x => x.TreasuryAccountId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Account>()
            .WithMany()
            .HasForeignKey(x => x.OffsetAccountId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
