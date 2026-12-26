using LedgerFlow.Domain.Entities;
using LedgerFlow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace LedgerFlow.Infrastructure.Persistence.Configurations;

public sealed class FiscalYearConfiguration : IEntityTypeConfiguration<FiscalYear>
{
    public void Configure(EntityTypeBuilder<FiscalYear> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("FiscalYear", "acct", table =>
        {
            table.HasCheckConstraint("CK_FiscalYear_Dates", "[EndDate] >= [StartDate]");
            table.HasCheckConstraint("CK_FiscalYear_Status", "[Status] IN (0,1)");
        });
        builder.HasKey(x => x.Id);
        builder.HasAlternateKey(x => new { x.CompanyId, x.Id });
        builder.HasIndex(x => new { x.CompanyId, x.Code }).IsUnique();
        builder.HasIndex(x => x.CompanyId).IsUnique().HasFilter("[IsCurrent] = 1");

        builder.Property(x => x.Code).HasMaxLength(20).UseCollation(DatabaseTextSemantics.BusinessCodeCollation);
        builder.Property(x => x.CreatedAtUtc).HasColumnType("datetime2(7)").HasDefaultValueSql("SYSUTCDATETIME()");
        builder.Property(x => x.ClosedAtUtc).HasColumnType("datetime2(7)");
        builder.Property(x => x.RowVersion).IsRowVersion();

        builder.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.NoAction);
    }
}

public sealed class AccountingPeriodConfiguration : IEntityTypeConfiguration<AccountingPeriod>
{
    public void Configure(EntityTypeBuilder<AccountingPeriod> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("AccountingPeriod", "acct", table =>
        {
            table.HasCheckConstraint("CK_AccountingPeriod_Dates", "[EndDate] >= [StartDate]");
            table.HasCheckConstraint("CK_AccountingPeriod_Status", "[Status] IN (0,1,2)");
        });
        builder.HasKey(x => x.Id);
        builder.HasAlternateKey(x => new { x.CompanyId, x.Id });
        builder.HasIndex(x => new { x.FiscalYearId, x.PeriodNo }).IsUnique();

        builder.Property(x => x.Name).HasMaxLength(50);
        builder.Property(x => x.LockedAtUtc).HasColumnType("datetime2(7)");
        builder.Property(x => x.LockReason).HasMaxLength(500);
        builder.Property(x => x.RowVersion).IsRowVersion();

        builder.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<FiscalYear>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.FiscalYearId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.NoAction);
    }
}

public sealed class AccountConfiguration : IEntityTypeConfiguration<Account>
{
    public void Configure(EntityTypeBuilder<Account> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("Account", "acct", table =>
        {
            table.HasCheckConstraint("CK_Account_Class", "[AccountClass] BETWEEN 1 AND 5");
            table.HasCheckConstraint("CK_Account_NormalBalance", "[NormalBalance] IN ('D','C')");
            table.HasCheckConstraint("CK_Account_PartyRole", "[PartyRoleRequirement] IN (0,1,2,3)");
            table.HasCheckConstraint("CK_Account_ControlType", "[ControlAccountType] IN (0,1,2)");
            table.HasCheckConstraint(
                "CK_Account_ControlConsistency",
                "([IsControlAccount] = 0 AND [ControlAccountType] = 0) OR ([IsControlAccount] = 1 AND [ControlAccountType] IN (1,2))");
        });
        builder.HasKey(x => x.Id);
        builder.HasAlternateKey(x => new { x.CompanyId, x.Id });
        builder.HasIndex(x => new { x.CompanyId, x.Code }).IsUnique();

        builder.Property(x => x.Code).HasMaxLength(50).UseCollation(DatabaseTextSemantics.BusinessCodeCollation);
        builder.Property(x => x.NameEn).HasMaxLength(200);
        builder.Property(x => x.NameAr).HasMaxLength(200);
        builder.Property(x => x.NormalBalance).HasColumnType("char(1)");
        builder.Property(x => x.IsActive).HasDefaultValue(true);
        builder.Property(x => x.CreatedAtUtc).HasColumnType("datetime2(7)").HasDefaultValueSql("SYSUTCDATETIME()");
        builder.Property(x => x.UpdatedAtUtc).HasColumnType("datetime2(7)");
        builder.Property(x => x.RowVersion).IsRowVersion();

        builder.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<Account>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.ParentAccountId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.NoAction);
    }
}

public sealed class PartyConfiguration : IEntityTypeConfiguration<Party>
{
    public void Configure(EntityTypeBuilder<Party> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("Party", "acct", table =>
            table.HasCheckConstraint("CK_Party_Type", "[PartyType] IN (1,2,3)"));
        builder.HasKey(x => x.Id);
        builder.HasAlternateKey(x => new { x.CompanyId, x.Id });
        builder.HasIndex(x => new { x.CompanyId, x.PartyCode }).IsUnique();

        builder.Property(x => x.PartyCode).HasMaxLength(50).UseCollation(DatabaseTextSemantics.BusinessCodeCollation);
        builder.Property(x => x.NameEn).HasMaxLength(200);
        builder.Property(x => x.NameAr).HasMaxLength(200);
        builder.Property(x => x.TaxRegistrationNo).HasMaxLength(50);
        builder.Property(x => x.NationalOrCompanyNo).HasMaxLength(50);
        builder.Property(x => x.Address).HasMaxLength(500);
        builder.Property(x => x.Phone).HasMaxLength(50);
        builder.Property(x => x.Email).HasMaxLength(254);
        builder.Property(x => x.Notes).HasMaxLength(1000);
        builder.Property(x => x.IsActive).HasDefaultValue(true);
        builder.Property(x => x.IsPendingApproval).HasDefaultValue(false);
        builder.Property(x => x.CreatedAtUtc).HasColumnType("datetime2(7)").HasDefaultValueSql("SYSUTCDATETIME()");
        builder.Property(x => x.UpdatedAtUtc).HasColumnType("datetime2(7)");
        builder.Property(x => x.BuyerIdentifierValue).HasMaxLength(64);
        builder.Property(x => x.BuyerCity).HasMaxLength(128);
        builder.Property(x => x.BuyerPostalCode).HasMaxLength(32);
        builder.Property(x => x.BuyerGovernorate).HasMaxLength(128);
        builder.Property(x => x.BuyerCountryCode).HasMaxLength(2);
        builder.Property(x => x.RowVersion).IsRowVersion();

        builder.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<Account>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.DefaultReceivableAccountId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<Account>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.DefaultPayableAccountId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.NoAction);
    }
}

public sealed class JournalEntryConfiguration : IEntityTypeConfiguration<JournalEntry>
{
    public void Configure(EntityTypeBuilder<JournalEntry> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("JournalEntry", "acct", table =>
        {
            table.HasCheckConstraint("CK_JournalEntry_Type", "[JournalType] IN (1,2,3,4,5,6,7,8,9,10)");
            table.HasCheckConstraint("CK_JournalEntry_Status", "[Status] IN (0,1,2)");
            table.HasCheckConstraint("CK_JournalEntry_TotalsNonNegative", "[TotalDebit] >= 0 AND [TotalCredit] >= 0");
            table.HasCheckConstraint(
                "CK_JournalEntry_PostedBalance",
                "[Status] = 0 OR ([TotalDebit] = [TotalCredit] AND [TotalDebit] > 0 AND [JournalNo] IS NOT NULL AND [PostedAtUtc] IS NOT NULL)");
            table.HasTrigger("TR_JournalEntry_ImmutablePosted");
        });
        builder.HasKey(x => x.Id);
        builder.HasAlternateKey(x => new { x.CompanyId, x.Id });
        builder.HasIndex(x => new { x.CompanyId, x.JournalNo })
            .IsUnique()
            .HasFilter("[JournalNo] IS NOT NULL");
        builder.HasIndex(x => new { x.CompanyId, x.ReversalOfJournalEntryId })
            .IsUnique()
            .HasFilter("[ReversalOfJournalEntryId] IS NOT NULL");

        builder.Property(x => x.JournalNo).HasMaxLength(40).UseCollation(DatabaseTextSemantics.BusinessCodeCollation);
        builder.Property(x => x.ReferenceNo).HasMaxLength(100);
        builder.Property(x => x.ExternalReference).HasMaxLength(200);
        builder.Property(x => x.Description).HasMaxLength(1000);
        builder.Property(x => x.TotalDebit).HasPrecision(19, 4);
        builder.Property(x => x.TotalCredit).HasPrecision(19, 4);
        builder.Property(x => x.CreatedAtUtc).HasColumnType("datetime2(7)").HasDefaultValueSql("SYSUTCDATETIME()");
        builder.Property(x => x.UpdatedAtUtc).HasColumnType("datetime2(7)");
        builder.Property(x => x.PostedAtUtc).HasColumnType("datetime2(7)");
        builder.Property(x => x.ReversalReason).HasMaxLength(500);
        builder.Property(x => x.RowVersion).IsRowVersion();

        builder.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<FiscalYear>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.FiscalYearId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<AccountingPeriod>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.AccountingPeriodId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<JournalEntry>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.ReversalOfJournalEntryId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.NoAction);
    }
}

public sealed class VoucherConfiguration : IEntityTypeConfiguration<Voucher>
{
    public void Configure(EntityTypeBuilder<Voucher> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("Voucher", "acct", table =>
        {
            table.HasCheckConstraint("CK_Voucher_Type", "[VoucherType] IN ('R','P')");
            table.HasCheckConstraint("CK_Voucher_Status", "[Status] IN (0,1,2)");
            table.HasCheckConstraint("CK_Voucher_Amount", "[Amount] >= 0");
            table.HasCheckConstraint("CK_Voucher_PaymentMethod", "[PaymentMethod] IN (1,2,3,4)");
            table.HasTrigger("TR_Voucher_ImmutablePosted");
        });
        builder.HasKey(x => x.Id);
        builder.HasAlternateKey(x => new { x.CompanyId, x.Id });
        builder.HasIndex(x => new { x.CompanyId, x.VoucherType, x.VoucherNo })
            .IsUnique()
            .HasFilter("[VoucherNo] IS NOT NULL");
        builder.HasIndex(x => new { x.CompanyId, x.JournalEntryId })
            .IsUnique()
            .HasFilter("[JournalEntryId] IS NOT NULL");

        builder.Property(x => x.VoucherType).HasColumnType("char(1)");
        builder.Property(x => x.VoucherNo).HasMaxLength(40).UseCollation(DatabaseTextSemantics.BusinessCodeCollation);
        builder.Property(x => x.CounterpartyName).HasMaxLength(200);
        builder.Property(x => x.ReferenceNo).HasMaxLength(100);
        builder.Property(x => x.Description).HasMaxLength(1000);
        builder.Property(x => x.Amount).HasPrecision(19, 4);
        builder.Property(x => x.CreatedAtUtc).HasColumnType("datetime2(7)").HasDefaultValueSql("SYSUTCDATETIME()");
        builder.Property(x => x.UpdatedAtUtc).HasColumnType("datetime2(7)");
        builder.Property(x => x.PostedAtUtc).HasColumnType("datetime2(7)");
        builder.Property(x => x.RowVersion).IsRowVersion();

        builder.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<Account>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.CashBankAccountId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<Party>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.PrimaryPartyId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<JournalEntry>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.JournalEntryId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.NoAction);
    }
}

public sealed class VoucherLineConfiguration : IEntityTypeConfiguration<VoucherLine>
{
    public void Configure(EntityTypeBuilder<VoucherLine> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("VoucherLine", "acct", table =>
        {
            table.HasCheckConstraint("CK_VoucherLine_Amount", "[Amount] > 0");
            table.HasTrigger("TR_VoucherLine_ImmutablePosted");
        });
        builder.HasKey(x => x.Id);
        builder.HasAlternateKey(x => new { x.CompanyId, x.Id });
        builder.HasIndex(x => new { x.VoucherId, x.LineNo }).IsUnique();

        builder.Property(x => x.Amount).HasPrecision(19, 4);
        builder.Property(x => x.Description).HasMaxLength(500);
        builder.Property(x => x.ReferenceNo).HasMaxLength(100);
        builder.Property(x => x.CreatedAtUtc).HasColumnType("datetime2(7)").HasDefaultValueSql("SYSUTCDATETIME()");

        builder.HasOne<Voucher>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.VoucherId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<Account>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.AccountId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<Party>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.PartyId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.NoAction);
    }
}

public sealed class JournalEntryLineConfiguration : IEntityTypeConfiguration<JournalEntryLine>
{
    public void Configure(EntityTypeBuilder<JournalEntryLine> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("JournalEntryLine", "acct", table =>
        {
            table.HasCheckConstraint(
                "CK_JournalEntryLine_Side",
                "([Debit] > 0 AND [Credit] = 0) OR ([Credit] > 0 AND [Debit] = 0)");
            table.HasTrigger("TR_JournalEntryLine_ImmutablePosted");
        });
        builder.HasKey(x => x.Id);
        builder.HasAlternateKey(x => new { x.CompanyId, x.Id });
        builder.HasIndex(x => new { x.JournalEntryId, x.LineNo }).IsUnique();
        builder.HasIndex(x => new { x.CompanyId, x.SourceVoucherLineId })
            .IsUnique()
            .HasFilter("[SourceVoucherLineId] IS NOT NULL");

        builder.Property(x => x.Debit).HasPrecision(19, 4);
        builder.Property(x => x.Credit).HasPrecision(19, 4);
        builder.Property(x => x.Description).HasMaxLength(500);
        builder.Property(x => x.ReferenceNo).HasMaxLength(100);
        builder.Property(x => x.CreatedAtUtc).HasColumnType("datetime2(7)").HasDefaultValueSql("SYSUTCDATETIME()");

        builder.HasOne<JournalEntry>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.JournalEntryId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<Account>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.AccountId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<Party>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.PartyId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<CostCenter>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.CostCenterId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<Department>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.DepartmentId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<Branch>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.BranchId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<ProjectDimension>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.ProjectId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<ProfitCenter>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.ProfitCenterId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<VoucherLine>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.SourceVoucherLineId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.NoAction);
    }
}

public sealed class DocumentSequenceConfiguration : IEntityTypeConfiguration<DocumentSequence>
{
    public void Configure(EntityTypeBuilder<DocumentSequence> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("DocumentSequence", "acct", table =>
        {
            table.HasCheckConstraint("CK_DocumentSequence_Type", "[DocumentType] IN (1,2,3,4,5,6,7,8,9,10)");
            table.HasCheckConstraint("CK_DocumentSequence_Next", "[NextValue] > 0");
            table.HasCheckConstraint("CK_DocumentSequence_Padding", "[Padding] BETWEEN 1 AND 12");
        });
        builder.HasKey(x => x.Id);
        builder.HasIndex(x => new { x.CompanyId, x.FiscalYearId, x.DocumentType }).IsUnique();

        builder.Property(x => x.Prefix).HasMaxLength(10).UseCollation(DatabaseTextSemantics.BusinessCodeCollation);
        builder.Property(x => x.RowVersion).IsRowVersion();

        builder.HasOne<FiscalYear>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.FiscalYearId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.NoAction);
    }
}

public sealed class SourceDocumentReferenceConfiguration : IEntityTypeConfiguration<SourceDocumentReference>
{
    public void Configure(EntityTypeBuilder<SourceDocumentReference> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("SourceDocumentReference", "acct", table =>
            table.HasCheckConstraint(
                "CK_SourceDocumentReference_OneOwner",
                "([VoucherId] IS NOT NULL AND [JournalEntryId] IS NULL) OR ([VoucherId] IS NULL AND [JournalEntryId] IS NOT NULL)"));
        builder.HasKey(x => x.Id);

        builder.Property(x => x.ExternalDocumentType).HasMaxLength(50);
        builder.Property(x => x.ExternalDocumentNo).HasMaxLength(100);
        builder.Property(x => x.SourceSystem).HasMaxLength(100);
        builder.Property(x => x.ExternalId).HasMaxLength(200);
        builder.Property(x => x.NationalEInvoiceId).HasMaxLength(200);
        builder.Property(x => x.ExternalHash).HasColumnType("varbinary(32)").HasMaxLength(32);
        builder.Property(x => x.Notes).HasMaxLength(1000);
        builder.Property(x => x.CreatedAtUtc).HasColumnType("datetime2(7)").HasDefaultValueSql("SYSUTCDATETIME()");

        builder.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<Voucher>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.VoucherId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<JournalEntry>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.JournalEntryId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.NoAction);
    }
}
