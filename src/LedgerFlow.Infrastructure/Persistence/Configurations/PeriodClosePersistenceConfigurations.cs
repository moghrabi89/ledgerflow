using LedgerFlow.Domain.Closing;
using LedgerFlow.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace LedgerFlow.Infrastructure.Persistence.Configurations;

public sealed class PeriodCloseRunRecordConfiguration : IEntityTypeConfiguration<PeriodCloseRunRecord>
{
    public void Configure(EntityTypeBuilder<PeriodCloseRunRecord> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("PeriodCloseRun", "acct", table =>
        {
            table.HasCheckConstraint(
                "CK_PeriodCloseRun_Mode",
                "[Mode] IN (1, 2)");
            table.HasCheckConstraint(
                "CK_PeriodCloseRun_Status",
                "[Status] IN (1, 2, 3, 4)");
            table.HasCheckConstraint(
                "CK_PeriodCloseRun_Counts",
                "[BlockingCount] >= 0 AND [WarningCount] >= 0");
            table.HasTrigger("TR_PeriodCloseRun_ImmutableFinalized");
        });

        builder.HasKey(x => x.Id);
        builder.HasAlternateKey(x => new { x.CompanyId, x.Id });
        builder.HasIndex(x => new { x.CompanyId, x.CommandId }).IsUnique();
        builder.HasIndex(x => new { x.CompanyId, x.FiscalYearId, x.AccountingPeriodId, x.InitiatedAtUtc });

        builder.Property(x => x.ReopenReason).HasMaxLength(500);
        builder.Property(x => x.Notes).HasMaxLength(1000);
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
        builder.HasOne<AccountingPeriod>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.AccountingPeriodId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class PeriodCloseChecklistItemRecordConfiguration : IEntityTypeConfiguration<PeriodCloseChecklistItemRecord>
{
    public void Configure(EntityTypeBuilder<PeriodCloseChecklistItemRecord> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("PeriodCloseChecklistItem", "acct", table =>
        {
            table.HasCheckConstraint(
                "CK_PeriodCloseChecklistItem_Category",
                "[Category] BETWEEN 1 AND 11");
            table.HasCheckConstraint(
                "CK_PeriodCloseChecklistItem_Status",
                "[Status] IN (1, 2, 3, 4, 5)");
            table.HasCheckConstraint(
                "CK_PeriodCloseChecklistItem_Exceptions",
                "[OpenExceptionCount] >= 0");
            table.HasTrigger("TR_PeriodCloseChecklistItem_ImmutableFinalized");
        });

        builder.HasKey(x => x.Id);
        builder.HasIndex(x => new { x.CompanyId, x.PeriodCloseRunId, x.Code }).IsUnique();

        builder.Property(x => x.Code)
            .IsRequired()
            .HasMaxLength(64)
            .UseCollation(DatabaseTextSemantics.BusinessCodeCollation);
        builder.Property(x => x.Name)
            .IsRequired()
            .HasMaxLength(200);
        builder.Property(x => x.VarianceAmount).HasPrecision(19, 4);
        builder.Property(x => x.Summary)
            .IsRequired()
            .HasMaxLength(1000);

        builder.HasOne<Company>()
            .WithMany()
            .HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<PeriodCloseRunRecord>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.PeriodCloseRunId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class YearEndCloseRunRecordConfiguration : IEntityTypeConfiguration<YearEndCloseRunRecord>
{
    public void Configure(EntityTypeBuilder<YearEndCloseRunRecord> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("YearEndCloseRun", "acct", table =>
        {
            table.HasCheckConstraint(
                "CK_YearEndCloseRun_Status",
                "[Status] IN (1, 2)");
            table.HasCheckConstraint(
                "CK_YearEndCloseRun_Totals",
                "[TotalDebit] >= 0 AND [TotalCredit] >= 0 AND [TotalDebit] = [TotalCredit]");
            table.HasTrigger("TR_YearEndCloseRun_ImmutableFinalized");
        });

        builder.HasKey(x => x.Id);
        builder.HasAlternateKey(x => new { x.CompanyId, x.Id });
        builder.HasIndex(x => new { x.CompanyId, x.CommandId }).IsUnique();
        builder.HasIndex(x => new { x.CompanyId, x.FiscalYearId })
            .HasDatabaseName("UX_YearEndCloseRun_Company_FiscalYear_Active")
            .IsUnique()
            .HasFilter("[Status] = 1");

        builder.Property(x => x.NetIncome).HasPrecision(19, 4);
        builder.Property(x => x.TotalDebit).HasPrecision(19, 4);
        builder.Property(x => x.TotalCredit).HasPrecision(19, 4);
        builder.Property(x => x.SnapshotSha256)
            .IsRequired()
            .HasMaxLength(64)
            .UseCollation(DatabaseTextSemantics.BusinessCodeCollation);
        builder.Property(x => x.ReversalReason).HasMaxLength(500);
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
        builder.HasOne<Account>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.RetainedEarningsAccountId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<JournalEntry>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.ClosingJournalEntryId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<JournalEntry>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.ReversalJournalEntryId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class FiscalYearOpeningBalanceSnapshotRecordConfiguration : IEntityTypeConfiguration<FiscalYearOpeningBalanceSnapshotRecord>
{
    public void Configure(EntityTypeBuilder<FiscalYearOpeningBalanceSnapshotRecord> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("FiscalYearOpeningBalanceSnapshot", "acct", table =>
        {
            table.HasCheckConstraint(
                "CK_FiscalYearOpeningBalanceSnapshot_AccountClass",
                "[AccountClass] IN (1, 2, 3)");
            table.HasCheckConstraint(
                "CK_FiscalYearOpeningBalanceSnapshot_Side",
                "[OpeningDebit] >= 0 AND [OpeningCredit] >= 0 AND ([OpeningDebit] = 0 OR [OpeningCredit] = 0) AND ([OpeningDebit] > 0 OR [OpeningCredit] > 0)");
            table.HasTrigger("TR_FiscalYearOpeningBalanceSnapshot_AppendOnly");
        });

        builder.HasKey(x => x.Id);
        builder.HasIndex(x => new { x.CompanyId, x.YearEndCloseRunId, x.AccountId }).IsUnique();
        builder.HasIndex(x => new { x.CompanyId, x.FiscalYearId, x.AccountCode });

        builder.Property(x => x.AccountCode)
            .IsRequired()
            .HasMaxLength(32)
            .UseCollation(DatabaseTextSemantics.BusinessCodeCollation);
        builder.Property(x => x.AccountName)
            .IsRequired()
            .HasMaxLength(200);
        builder.Property(x => x.OpeningDebit).HasPrecision(19, 4);
        builder.Property(x => x.OpeningCredit).HasPrecision(19, 4);

        builder.HasOne<Company>()
            .WithMany()
            .HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<YearEndCloseRunRecord>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.YearEndCloseRunId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<FiscalYear>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.FiscalYearId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Account>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.AccountId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class PeriodCloseAuditEvidenceRecordConfiguration : IEntityTypeConfiguration<PeriodCloseAuditEvidenceRecord>
{
    public void Configure(EntityTypeBuilder<PeriodCloseAuditEvidenceRecord> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("PeriodCloseAuditEvidence", "acct", table =>
        {
            table.HasCheckConstraint(
                "CK_PeriodCloseAuditEvidence_Type",
                "[EvidenceType] IN (1, 2, 3, 4, 5)");
            table.HasCheckConstraint(
                "CK_PeriodCloseAuditEvidence_Owner",
                "([PeriodCloseRunId] IS NOT NULL OR [YearEndCloseRunId] IS NOT NULL)");
            table.HasTrigger("TR_PeriodCloseAuditEvidence_AppendOnly");
        });

        builder.HasKey(x => x.Id);
        builder.HasIndex(x => new { x.CompanyId, x.PeriodCloseRunId, x.CapturedAtUtc });
        builder.HasIndex(x => new { x.CompanyId, x.YearEndCloseRunId, x.CapturedAtUtc });

        builder.Property(x => x.Summary)
            .IsRequired()
            .HasMaxLength(500);
        builder.Property(x => x.ContentSha256)
            .IsRequired()
            .HasMaxLength(64)
            .UseCollation(DatabaseTextSemantics.BusinessCodeCollation);
        builder.Property(x => x.PayloadJson)
            .IsRequired()
            .HasColumnType("nvarchar(max)");

        builder.HasOne<Company>()
            .WithMany()
            .HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<PeriodCloseRunRecord>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.PeriodCloseRunId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<YearEndCloseRunRecord>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.YearEndCloseRunId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
    }
}
