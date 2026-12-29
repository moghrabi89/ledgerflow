using LedgerFlow.Domain.Entities;
using LedgerFlow.Domain.Payroll;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace LedgerFlow.Infrastructure.Persistence.Configurations;

public sealed class PayrollEmployeeConfiguration : IEntityTypeConfiguration<PayrollEmployee>
{
    public void Configure(EntityTypeBuilder<PayrollEmployee> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("PayrollEmployee", "acct", table =>
        {
            table.HasCheckConstraint(
                "CK_PayrollEmployee_Status",
                "[Status] IN (1,2,3)");
            table.HasCheckConstraint(
                "CK_PayrollEmployee_Amounts",
                "[BaseSalary] >= 0 AND [HousingAllowance] >= 0 AND [TransportAllowance] >= 0 AND [OtherFixedAllowance] >= 0 AND [AnnualPersonalExemption] >= 0");
            table.HasCheckConstraint(
                "CK_PayrollEmployee_Dates",
                "[TerminationDate] IS NULL OR [TerminationDate] >= [HireDate]");
        });

        builder.HasKey(x => x.Id);
        builder.HasAlternateKey(x => new { x.CompanyId, x.Id });
        builder.HasIndex(x => new { x.CompanyId, x.EmployeeCode })
            .HasDatabaseName("UX_PayrollEmployee_Company_EmployeeCode")
            .IsUnique();
        builder.HasIndex(x => new { x.CompanyId, x.NationalIdHash })
            .HasDatabaseName("UX_PayrollEmployee_Company_NationalIdHash")
            .IsUnique()
            .HasFilter("[NationalIdHash] IS NOT NULL");

        builder.Property(x => x.EmployeeCode)
            .IsRequired()
            .HasMaxLength(64)
            .UseCollation(DatabaseTextSemantics.BusinessCodeCollation);
        builder.Property(x => x.FullNameEn)
            .IsRequired()
            .HasMaxLength(200);
        builder.Property(x => x.FullNameAr)
            .IsRequired()
            .HasMaxLength(200);
        builder.Property(x => x.NationalIdMasked)
            .IsRequired()
            .HasMaxLength(64);
        builder.Property(x => x.NationalIdHash)
            .IsRequired()
            .HasColumnType("varbinary(32)")
            .HasMaxLength(32);
        builder.Property(x => x.IbanMasked).HasMaxLength(64);
        builder.Property(x => x.BankName).HasMaxLength(200);
        builder.Property(x => x.BaseSalary).HasPrecision(19, 3);
        builder.Property(x => x.HousingAllowance).HasPrecision(19, 3);
        builder.Property(x => x.TransportAllowance).HasPrecision(19, 3);
        builder.Property(x => x.OtherFixedAllowance).HasPrecision(19, 3);
        builder.Property(x => x.AnnualPersonalExemption).HasPrecision(19, 3);
        builder.Property(x => x.PrivacySubjectReference).HasMaxLength(200);
        builder.Property(x => x.RowVersion).IsRowVersion();

        builder.HasOne<Company>()
            .WithMany()
            .HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<Account>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.ExpenseAccountId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<Branch>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.BranchId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<Department>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.DepartmentId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<CostCenter>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.CostCenterId })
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
    }
}

public sealed class PayrollStatutoryRuleVersionConfiguration : IEntityTypeConfiguration<PayrollStatutoryRuleVersion>
{
    public void Configure(EntityTypeBuilder<PayrollStatutoryRuleVersion> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("PayrollStatutoryRuleVersion", "acct", table =>
        {
            table.HasCheckConstraint(
                "CK_PayrollStatutoryRuleVersion_Status",
                "[Status] IN (0,1,2)");
            table.HasCheckConstraint(
                "CK_PayrollStatutoryRuleVersion_VersionNumber",
                "[VersionNumber] >= 1");
            table.HasCheckConstraint(
                "CK_PayrollStatutoryRuleVersion_Dates",
                "[EffectiveTo] IS NULL OR [EffectiveTo] >= [EffectiveFrom]");
            table.HasCheckConstraint(
                "CK_PayrollStatutoryRuleVersion_Rates",
                "[EmployeeSscRate] >= 0 AND [EmployeeSscRate] <= 1 AND [EmployerSscRate] >= 0 AND [EmployerSscRate] <= 1");
            table.HasCheckConstraint(
                "CK_PayrollStatutoryRuleVersion_Amounts",
                "([SscMonthlySalaryCeiling] IS NULL OR [SscMonthlySalaryCeiling] >= 0) AND [StandardAnnualExemption] >= 0");
            table.HasTrigger("TR_PayrollStatutoryRuleVersion_ImmutableActive");
        });

        builder.HasKey(x => x.Id);
        builder.HasAlternateKey(x => new { x.CompanyId, x.Id });
        builder.HasIndex(x => new { x.CompanyId, x.RuleCode, x.VersionNumber })
            .HasDatabaseName("UX_PayrollStatutoryRuleVersion_Company_Code_Version")
            .IsUnique();

        builder.Property(x => x.RuleCode)
            .IsRequired()
            .HasMaxLength(64)
            .UseCollation(DatabaseTextSemantics.BusinessCodeCollation);
        builder.Property(x => x.EmployeeSscRate).HasPrecision(9, 6);
        builder.Property(x => x.EmployerSscRate).HasPrecision(9, 6);
        builder.Property(x => x.SscMonthlySalaryCeiling).HasPrecision(19, 3);
        builder.Property(x => x.StandardAnnualExemption).HasPrecision(19, 3);
        builder.Property(x => x.AuthorityReference)
            .IsRequired()
            .HasMaxLength(200);
        builder.Property(x => x.Notes).HasMaxLength(1000);
        builder.Property(x => x.RowVersion).IsRowVersion();

        builder.HasOne<Company>()
            .WithMany()
            .HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.NoAction);
    }
}

public sealed class PayrollStatutoryTaxBracketConfiguration : IEntityTypeConfiguration<PayrollStatutoryTaxBracket>
{
    public void Configure(EntityTypeBuilder<PayrollStatutoryTaxBracket> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("PayrollStatutoryTaxBracket", "acct", table =>
        {
            table.HasCheckConstraint(
                "CK_PayrollStatutoryTaxBracket_Order",
                "[BracketOrder] >= 1");
            table.HasCheckConstraint(
                "CK_PayrollStatutoryTaxBracket_Bounds",
                "[AnnualLowerBound] >= 0 AND ([AnnualUpperBound] IS NULL OR [AnnualUpperBound] > [AnnualLowerBound])");
            table.HasCheckConstraint(
                "CK_PayrollStatutoryTaxBracket_Rate",
                "[MarginalRate] >= 0 AND [MarginalRate] <= 1");
            table.HasTrigger("TR_PayrollStatutoryTaxBracket_ImmutableActive");
        });

        builder.HasKey(x => x.Id);
        builder.HasIndex(x => new { x.CompanyId, x.RuleVersionId, x.BracketOrder })
            .HasDatabaseName("UX_PayrollStatutoryTaxBracket_Company_Rule_Order")
            .IsUnique();

        builder.Property(x => x.AnnualLowerBound).HasPrecision(19, 3);
        builder.Property(x => x.AnnualUpperBound).HasPrecision(19, 3);
        builder.Property(x => x.MarginalRate).HasPrecision(9, 6);

        builder.HasOne<Company>()
            .WithMany()
            .HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<PayrollStatutoryRuleVersion>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.RuleVersionId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.NoAction);
    }
}

public sealed class PayrollRegimeActivationConfiguration : IEntityTypeConfiguration<PayrollRegimeActivation>
{
    public void Configure(EntityTypeBuilder<PayrollRegimeActivation> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("PayrollRegimeActivation", "acct", table =>
        {
            table.HasCheckConstraint(
                "CK_PayrollRegimeActivation_State",
                "[ActivationState] IN (0,1,2)");
            table.HasCheckConstraint(
                "CK_PayrollRegimeActivation_Validity",
                "[ReviewValidUntil] >= [AuthorityVerifiedOn]");
            table.HasTrigger("TR_PayrollRegimeActivation_ImmutableRevoked");
        });

        builder.HasKey(x => x.Id);
        builder.HasAlternateKey(x => new { x.CompanyId, x.Id });
        builder.HasIndex(x => new { x.CompanyId, x.ActivationState });

        builder.Property(x => x.AuthorityReference)
            .IsRequired()
            .HasMaxLength(200);
        builder.Property(x => x.ProfessionalReviewReference)
            .IsRequired()
            .HasMaxLength(200);
        builder.Property(x => x.ReviewedBy)
            .IsRequired()
            .HasMaxLength(200);
        builder.Property(x => x.PrivacyAssessmentReference)
            .IsRequired()
            .HasMaxLength(200);
        builder.Property(x => x.Notes).HasMaxLength(1000);
        builder.Property(x => x.RevocationReason).HasMaxLength(500);
        builder.Property(x => x.RowVersion).IsRowVersion();

        builder.HasOne<Company>()
            .WithMany()
            .HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.NoAction);
    }
}

public sealed class PayrollRunConfiguration : IEntityTypeConfiguration<PayrollRun>
{
    public void Configure(EntityTypeBuilder<PayrollRun> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("PayrollRun", "acct", table =>
        {
            table.HasCheckConstraint(
                "CK_PayrollRun_Kind",
                "[RunKind] IN (1,2)");
            table.HasCheckConstraint(
                "CK_PayrollRun_Status",
                "[Status] IN (0,1,2,3,4,5,6)");
            table.HasCheckConstraint(
                "CK_PayrollRun_Totals",
                "[EmployeeCount] >= 0 AND [TotalGrossSalary] >= 0 AND [TotalEmployeeSsc] >= 0 AND [TotalEmployerSsc] >= 0 AND [TotalIncomeTax] >= 0 AND [TotalOtherDeductions] >= 0 AND [TotalNetPay] >= 0");
            table.HasTrigger("TR_PayrollRun_ImmutablePosted");
        });

        builder.HasKey(x => x.Id);
        builder.HasAlternateKey(x => new { x.CompanyId, x.Id });
        builder.HasIndex(x => new { x.CompanyId, x.RunNo })
            .HasDatabaseName("UX_PayrollRun_Company_RunNo")
            .IsUnique();
        builder.HasIndex(x => new { x.CompanyId, x.AccountingPeriodId, x.RunKind })
            .HasDatabaseName("UX_PayrollRun_Company_Period_Kind_Active")
            .IsUnique()
            .HasFilter("[Status] <> 5 AND [Status] <> 6");
        builder.HasIndex(x => new { x.CompanyId, x.CommandId })
            .IsUnique();

        builder.Property(x => x.RunNo)
            .IsRequired()
            .HasMaxLength(64)
            .UseCollation(DatabaseTextSemantics.BusinessCodeCollation);
        builder.Property(x => x.CurrencyCode)
            .IsRequired()
            .HasColumnType("char(3)")
            .UseCollation(DatabaseTextSemantics.BusinessCodeCollation);
        builder.Property(x => x.TotalGrossSalary).HasPrecision(19, 3);
        builder.Property(x => x.TotalEmployeeSsc).HasPrecision(19, 3);
        builder.Property(x => x.TotalEmployerSsc).HasPrecision(19, 3);
        builder.Property(x => x.TotalIncomeTax).HasPrecision(19, 3);
        builder.Property(x => x.TotalOtherDeductions).HasPrecision(19, 3);
        builder.Property(x => x.TotalNetPay).HasPrecision(19, 3);
        builder.Property(x => x.ReversalReason).HasMaxLength(500);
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
        builder.HasOne<AccountingPeriod>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.AccountingPeriodId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<PayrollStatutoryRuleVersion>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.RuleVersionId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<PayrollRegimeActivation>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.ActivationId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<Account>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.EmployerSscExpenseAccountId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<Account>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.NetPayrollPayableAccountId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<Account>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.SscPayableAccountId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<Account>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.IncomeTaxPayableAccountId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<Account>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.OtherDeductionsPayableAccountId })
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
    }
}

public sealed class PayrollRunLineConfiguration : IEntityTypeConfiguration<PayrollRunLine>
{
    public void Configure(EntityTypeBuilder<PayrollRunLine> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("PayrollRunLine", "acct", table =>
        {
            table.HasCheckConstraint(
                "CK_PayrollRunLine_Amounts",
                "[BaseSalary] >= 0 AND [HousingAllowance] >= 0 AND [TransportAllowance] >= 0 AND [OtherFixedAllowance] >= 0 AND [GrossSalary] > 0 AND [InsurableSalary] >= 0 AND [EmployeeSscAmount] >= 0 AND [EmployerSscAmount] >= 0 AND [AnnualizedTaxableIncome] >= 0 AND [IncomeTaxAmount] >= 0 AND [OtherDeductionsAmount] >= 0 AND [NetPay] >= 0");
            table.HasTrigger("TR_PayrollRunLine_ImmutableFinalized");
        });

        builder.HasKey(x => x.Id);
        builder.HasIndex(x => new { x.CompanyId, x.PayrollRunId, x.EmployeeId })
            .HasDatabaseName("UX_PayrollRunLine_Company_Run_Employee")
            .IsUnique();

        builder.Property(x => x.BaseSalary).HasPrecision(19, 3);
        builder.Property(x => x.HousingAllowance).HasPrecision(19, 3);
        builder.Property(x => x.TransportAllowance).HasPrecision(19, 3);
        builder.Property(x => x.OtherFixedAllowance).HasPrecision(19, 3);
        builder.Property(x => x.GrossSalary).HasPrecision(19, 3);
        builder.Property(x => x.InsurableSalary).HasPrecision(19, 3);
        builder.Property(x => x.EmployeeSscAmount).HasPrecision(19, 3);
        builder.Property(x => x.EmployerSscAmount).HasPrecision(19, 3);
        builder.Property(x => x.AnnualizedTaxableIncome).HasPrecision(19, 3);
        builder.Property(x => x.IncomeTaxAmount).HasPrecision(19, 3);
        builder.Property(x => x.OtherDeductionsAmount).HasPrecision(19, 3);
        builder.Property(x => x.NetPay).HasPrecision(19, 3);

        builder.HasOne<Company>()
            .WithMany()
            .HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<PayrollRun>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.PayrollRunId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<PayrollEmployee>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.EmployeeId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<Account>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.ExpenseAccountId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<Branch>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.BranchId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<Department>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.DepartmentId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<CostCenter>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.CostCenterId })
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
    }
}
