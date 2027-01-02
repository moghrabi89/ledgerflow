using LedgerFlow.Domain.Entities;
using LedgerFlow.Domain.Purchasing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace LedgerFlow.Infrastructure.Persistence.Configurations;

public sealed class WithholdingTaxRuleConfiguration : IEntityTypeConfiguration<WithholdingTaxRule>
{
    public void Configure(EntityTypeBuilder<WithholdingTaxRule> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("WithholdingTaxRule", "acct", table =>
        {
            table.HasCheckConstraint(
                "CK_WithholdingTaxRule_Rate",
                "[RatePercent] > 0 AND [RatePercent] <= 100");
            table.HasCheckConstraint(
                "CK_WithholdingTaxRule_Dates",
                "[EffectiveTo] IS NULL OR [EffectiveTo] >= [EffectiveFrom]");
            table.HasTrigger("TR_WithholdingTaxRule_ImmutableDeactivated");
        });

        builder.HasKey(x => x.Id);
        builder.HasAlternateKey(x => new { x.CompanyId, x.Id });
        builder.HasIndex(x => new { x.CompanyId, x.Code, x.EffectiveFrom })
            .HasDatabaseName("UX_WithholdingTaxRule_Company_Code_EffectiveFrom")
            .IsUnique();

        builder.Property(x => x.Code)
            .IsRequired()
            .HasMaxLength(64)
            .UseCollation(DatabaseTextSemantics.BusinessCodeCollation);
        builder.Property(x => x.NameEn)
            .IsRequired()
            .HasMaxLength(200);
        builder.Property(x => x.NameAr)
            .IsRequired()
            .HasMaxLength(200);
        builder.Property(x => x.RatePercent).HasPrecision(9, 4);
        builder.Property(x => x.AuthorityReference)
            .IsRequired()
            .HasMaxLength(200);
        builder.Property(x => x.RowVersion).IsRowVersion();

        builder.HasOne<Company>()
            .WithMany()
            .HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<Account>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.TaxLiabilityAccountId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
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

public sealed class WithholdingTaxTransactionConfiguration : IEntityTypeConfiguration<WithholdingTaxTransaction>
{
    public void Configure(EntityTypeBuilder<WithholdingTaxTransaction> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("WithholdingTaxTransaction", "acct", table =>
        {
            table.HasCheckConstraint(
                "CK_WithholdingTaxTransaction_Status",
                "[Status] IN (1, 2, 3)");
            table.HasCheckConstraint(
                "CK_WithholdingTaxTransaction_Amounts",
                "[GrossAmount] > 0 AND [RatePercent] > 0 AND [RatePercent] <= 100 AND [WithheldAmount] >= 0 AND [NetPayableAmount] >= 0 AND [WithheldAmount] + [NetPayableAmount] = [GrossAmount]");
            table.HasCheckConstraint(
                "CK_WithholdingTaxTransaction_Lifecycle",
                "([Status] = 1 AND [ReversalJournalEntryId] IS NULL AND [ReversedByUserId] IS NULL AND [ReversedAtUtc] IS NULL AND [RemittanceReference] IS NULL AND [RemittedAtUtc] IS NULL) OR " +
                "([Status] = 2 AND [ReversalJournalEntryId] IS NOT NULL AND [ReversalJournalEntryId] <> [JournalEntryId] AND [ReversedByUserId] IS NOT NULL AND [ReversedAtUtc] IS NOT NULL AND [RemittanceReference] IS NULL AND [RemittedAtUtc] IS NULL) OR " +
                "([Status] = 3 AND [ReversalJournalEntryId] IS NULL AND [ReversedByUserId] IS NULL AND [ReversedAtUtc] IS NULL AND [RemittanceReference] IS NOT NULL AND [RemittedAtUtc] IS NOT NULL)");
            table.HasTrigger("TR_WithholdingTaxTransaction_ImmutablePosted");
        });

        builder.HasKey(x => x.Id);
        builder.HasAlternateKey(x => new { x.CompanyId, x.Id });
        builder.HasIndex(x => new { x.CompanyId, x.TransactionNo })
            .HasDatabaseName("UX_WithholdingTaxTransaction_Company_TransactionNo")
            .IsUnique();
        builder.HasIndex(x => new { x.CompanyId, x.CommandId })
            .HasDatabaseName("UX_WithholdingTaxTransaction_Company_CommandId")
            .IsUnique();
        builder.HasIndex(x => new { x.CompanyId, x.SupplierPartyId, x.TransactionDate });

        builder.Property(x => x.TransactionNo)
            .IsRequired()
            .HasMaxLength(64)
            .UseCollation(DatabaseTextSemantics.BusinessCodeCollation);
        builder.Property(x => x.GrossAmount).HasPrecision(18, 4);
        builder.Property(x => x.RatePercent).HasPrecision(9, 4);
        builder.Property(x => x.WithheldAmount).HasPrecision(18, 4);
        builder.Property(x => x.NetPayableAmount).HasPrecision(18, 4);
        builder.Property(x => x.RemittanceReference).HasMaxLength(120);
        builder.Property(x => x.Notes).HasMaxLength(1000);
        builder.Property(x => x.RowVersion).IsRowVersion();

        builder.HasOne<Company>()
            .WithMany()
            .HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<WithholdingTaxRule>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.WithholdingTaxRuleId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<Party>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.SupplierPartyId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<SupplierDocumentRecord>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.SupplierDocumentId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<Account>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.ExpenseOrPayableAccountId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<Account>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.TaxLiabilityAccountId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<JournalEntry>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.JournalEntryId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<JournalEntry>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.ReversalJournalEntryId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<ApplicationUser>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.CreatedByUserId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<ApplicationUser>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.ReversedByUserId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.NoAction);
    }
}

public sealed class CorporateTaxRuleConfiguration : IEntityTypeConfiguration<CorporateTaxRule>
{
    public void Configure(EntityTypeBuilder<CorporateTaxRule> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("CorporateTaxRule", "acct", table =>
        {
            table.HasCheckConstraint(
                "CK_CorporateTaxRule_Rates",
                "[TaxRatePercent] >= 0 AND [TaxRatePercent] <= 100 AND [NationalContributionRatePercent] >= 0 AND [NationalContributionRatePercent] <= 100");
            table.HasCheckConstraint(
                "CK_CorporateTaxRule_LossCarryforward",
                "[LossCarryforwardLimitYears] >= 0");
            table.HasCheckConstraint(
                "CK_CorporateTaxRule_Dates",
                "[EffectiveTo] IS NULL OR [EffectiveTo] >= [EffectiveFrom]");
            table.HasTrigger("TR_CorporateTaxRule_ImmutableDeactivated");
        });

        builder.HasKey(x => x.Id);
        builder.HasAlternateKey(x => new { x.CompanyId, x.Id });
        builder.HasIndex(x => new { x.CompanyId, x.Code, x.EffectiveFrom })
            .HasDatabaseName("UX_CorporateTaxRule_Company_Code_EffectiveFrom")
            .IsUnique();

        builder.Property(x => x.Code)
            .IsRequired()
            .HasMaxLength(64)
            .UseCollation(DatabaseTextSemantics.BusinessCodeCollation);
        builder.Property(x => x.SectorName)
            .IsRequired()
            .HasMaxLength(200);
        builder.Property(x => x.TaxRatePercent).HasPrecision(9, 4);
        builder.Property(x => x.NationalContributionRatePercent).HasPrecision(9, 4);
        builder.Property(x => x.AuthorityReference)
            .IsRequired()
            .HasMaxLength(200);
        builder.Property(x => x.RowVersion).IsRowVersion();

        builder.HasOne<Company>()
            .WithMany()
            .HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<Account>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.TaxExpenseAccountId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<Account>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.TaxPayableAccountId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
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

public sealed class CorporateTaxProvisionConfiguration : IEntityTypeConfiguration<CorporateTaxProvision>
{
    public void Configure(EntityTypeBuilder<CorporateTaxProvision> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("CorporateTaxProvision", "acct", table =>
        {
            table.HasCheckConstraint(
                "CK_CorporateTaxProvision_Status",
                "[Status] IN (1, 2, 3, 4)");
            table.HasCheckConstraint(
                "CK_CorporateTaxProvision_Amounts",
                "[NonDeductibleExpenses] >= 0 AND [TaxExemptIncome] >= 0 AND [PriorLossCarryforwardApplied] >= 0 AND [TaxableIncome] >= 0 AND [CorporateTaxAmount] >= 0 AND [NationalContributionAmount] >= 0 AND [TotalTaxProvision] >= 0 AND [AdvanceTaxPayments] >= 0 AND [WithholdingTaxCredits] >= 0 AND [TotalTaxProvision] = [CorporateTaxAmount] + [NationalContributionAmount]");
            table.HasCheckConstraint(
                "CK_CorporateTaxProvision_Lifecycle",
                "([Status] = 1 AND [JournalEntryId] IS NULL AND [ReversalJournalEntryId] IS NULL AND [PostedByUserId] IS NULL AND [PostedAtUtc] IS NULL AND [ReversedByUserId] IS NULL AND [ReversedAtUtc] IS NULL AND [FilingReference] IS NULL AND [FiledAtUtc] IS NULL) OR " +
                "([Status] = 2 AND [PostedByUserId] IS NOT NULL AND [PostedAtUtc] IS NOT NULL AND [ReversalJournalEntryId] IS NULL AND [ReversedByUserId] IS NULL AND [ReversedAtUtc] IS NULL AND [FilingReference] IS NULL AND [FiledAtUtc] IS NULL AND ([TotalTaxProvision] = 0 OR [JournalEntryId] IS NOT NULL)) OR " +
                "([Status] = 3 AND [PostedByUserId] IS NOT NULL AND [PostedAtUtc] IS NOT NULL AND [ReversedByUserId] IS NOT NULL AND [ReversedAtUtc] IS NOT NULL AND [FilingReference] IS NULL AND [FiledAtUtc] IS NULL AND ([JournalEntryId] IS NULL OR ([ReversalJournalEntryId] IS NOT NULL AND [ReversalJournalEntryId] <> [JournalEntryId]))) OR " +
                "([Status] = 4 AND [PostedByUserId] IS NOT NULL AND [PostedAtUtc] IS NOT NULL AND [ReversalJournalEntryId] IS NULL AND [ReversedByUserId] IS NULL AND [ReversedAtUtc] IS NULL AND [FilingReference] IS NOT NULL AND [FiledAtUtc] IS NOT NULL AND ([TotalTaxProvision] = 0 OR [JournalEntryId] IS NOT NULL))");
            table.HasTrigger("TR_CorporateTaxProvision_ImmutableFinalized");
        });

        builder.HasKey(x => x.Id);
        builder.HasAlternateKey(x => new { x.CompanyId, x.Id });
        builder.HasIndex(x => new { x.CompanyId, x.ProvisionNo })
            .HasDatabaseName("UX_CorporateTaxProvision_Company_ProvisionNo")
            .IsUnique();
        builder.HasIndex(x => new { x.CompanyId, x.CommandId })
            .HasDatabaseName("UX_CorporateTaxProvision_Company_CommandId")
            .IsUnique();
        builder.HasIndex(x => new { x.CompanyId, x.FiscalYearId })
            .HasDatabaseName("UX_CorporateTaxProvision_Company_FiscalYear_Active")
            .IsUnique()
            .HasFilter("[Status] IN (1, 2, 4)");
        builder.HasIndex(x => new { x.CompanyId, x.FiscalYearId, x.AssessmentDate });

        builder.Property(x => x.ProvisionNo)
            .IsRequired()
            .HasMaxLength(64)
            .UseCollation(DatabaseTextSemantics.BusinessCodeCollation);
        builder.Property(x => x.AccountingProfitBeforeTax).HasPrecision(18, 4);
        builder.Property(x => x.NonDeductibleExpenses).HasPrecision(18, 4);
        builder.Property(x => x.TaxExemptIncome).HasPrecision(18, 4);
        builder.Property(x => x.PriorLossCarryforwardApplied).HasPrecision(18, 4);
        builder.Property(x => x.TaxableIncome).HasPrecision(18, 4);
        builder.Property(x => x.CorporateTaxAmount).HasPrecision(18, 4);
        builder.Property(x => x.NationalContributionAmount).HasPrecision(18, 4);
        builder.Property(x => x.TotalTaxProvision).HasPrecision(18, 4);
        builder.Property(x => x.AdvanceTaxPayments).HasPrecision(18, 4);
        builder.Property(x => x.WithholdingTaxCredits).HasPrecision(18, 4);
        builder.Property(x => x.NetTaxPayable).HasPrecision(18, 4);
        builder.Property(x => x.FilingReference).HasMaxLength(120);
        builder.Property(x => x.Notes).HasMaxLength(1000);
        builder.Property(x => x.RowVersion).IsRowVersion();

        builder.HasOne<Company>()
            .WithMany()
            .HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<FiscalYear>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.FiscalYearId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<CorporateTaxRule>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.CorporateTaxRuleId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<JournalEntry>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.JournalEntryId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<JournalEntry>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.ReversalJournalEntryId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<ApplicationUser>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.CreatedByUserId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<ApplicationUser>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.PostedByUserId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<ApplicationUser>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.ReversedByUserId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.NoAction);
    }
}
