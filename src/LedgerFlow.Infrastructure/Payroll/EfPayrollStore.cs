using System.Data;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using LedgerFlow.Application.FinancialCommands;
using LedgerFlow.Application.Payroll;
using LedgerFlow.Domain.Accounting;
using LedgerFlow.Domain.Dimensions;
using LedgerFlow.Domain.Entities;
using LedgerFlow.Domain.FiscalPeriods;
using LedgerFlow.Domain.Journals;
using LedgerFlow.Domain.Payroll;
using LedgerFlow.Infrastructure.FinancialCommands;
using LedgerFlow.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace LedgerFlow.Infrastructure.Payroll;

public sealed partial class EfPayrollStore : IPayrollStore
{
    private const string CommandTypeCreateRun = "CreateAndCalculatePayrollRun";
    private const string CommandTypePostRun = "PostPayrollRun";
    private const string CommandTypeReverseRun = "ReversePayrollRun";

    private const string TargetTypeEmployee = "PayrollEmployee";
    private const string TargetTypeStatutoryRule = "PayrollStatutoryRuleVersion";
    private const string TargetTypeRegimeActivation = "PayrollRegimeActivation";
    private const string TargetTypePayrollRun = "PayrollRun";

    private static readonly JsonSerializerOptions PayloadJsonOptions = new(JsonSerializerDefaults.Web);

    private readonly Func<LedgerFlowDbContext> _contextFactory;
    private readonly IFinancialTransactionFaultInjector _faultInjector;

    public EfPayrollStore(
        string? connectionString,
        IFinancialTransactionFaultInjector? faultInjector = null)
        : this(BuildOptions(connectionString), faultInjector)
    {
    }

    public EfPayrollStore(
        DbContextOptions<LedgerFlowDbContext> options,
        IFinancialTransactionFaultInjector? faultInjector = null)
        : this(() => new LedgerFlowDbContext(options), faultInjector)
    {
        ArgumentNullException.ThrowIfNull(options);
    }

    private EfPayrollStore(
        Func<LedgerFlowDbContext> contextFactory,
        IFinancialTransactionFaultInjector? faultInjector)
    {
        _contextFactory = contextFactory ?? throw new ArgumentNullException(nameof(contextFactory));
        _faultInjector = faultInjector ?? NoOpFinancialTransactionFaultInjector.Instance;
    }

    private static DbContextOptions<LedgerFlowDbContext> BuildOptions(string? connectionString)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        return new DbContextOptionsBuilder<LedgerFlowDbContext>()
            .UseSqlServer(connectionString)
            .Options;
    }

    public async Task<IReadOnlyList<PayrollEmployeeSnapshot>> ListEmployeesAsync(
        long companyId,
        PayrollEmployeeStatus? status,
        CancellationToken cancellationToken)
    {
        await using var context = _contextFactory();
        var query = context.PayrollEmployees
            .AsNoTracking()
            .Where(e => e.CompanyId == companyId);

        if (status.HasValue)
        {
            var statusByte = (byte)status.Value;
            query = query.Where(e => e.Status == statusByte);
        }

        var rows = await query
            .OrderBy(e => e.EmployeeCode)
            .ThenBy(e => e.Id)
            .ToArrayAsync(cancellationToken);

        return rows.Select(MapEmployee).ToArray();
    }

    public async Task<PayrollResult<PayrollEmployeeSnapshot>> CreateEmployeeAsync(
        PayrollActor actor,
        CreatePayrollEmployeeCommand command,
        string nationalIdMasked,
        byte[] nationalIdHash,
        string? ibanMasked,
        CancellationToken cancellationToken)
    {
        await using var context = _contextFactory();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);

        var accountIssue = await ValidatePostingAccountAsync(
            context,
            actor.CompanyId,
            command.ExpenseAccountId,
            "ExpenseAccountId",
            cancellationToken);
        if (accountIssue is not null)
        {
            await transaction.RollbackAsync(cancellationToken);
            return ValidationFailed<PayrollEmployeeSnapshot>(accountIssue);
        }

        var dimensionIssue = await ValidateDimensionsAsync(
            context,
            actor.CompanyId,
            command.Dimensions,
            cancellationToken);
        if (dimensionIssue is not null)
        {
            await transaction.RollbackAsync(cancellationToken);
            return ValidationFailed<PayrollEmployeeSnapshot>(dimensionIssue);
        }

        var normalizedCode = command.EmployeeCode.Trim();
        var codeExists = await context.PayrollEmployees
            .AsNoTracking()
            .AnyAsync(
                e => e.CompanyId == actor.CompanyId && e.EmployeeCode == normalizedCode,
                cancellationToken);
        if (codeExists)
        {
            await transaction.RollbackAsync(cancellationToken);
            return Conflict<PayrollEmployeeSnapshot>(
                PayrollIssueCodes.DuplicateEmployeeCode,
                $"Employee code '{normalizedCode}' already exists in this company.");
        }

        var hashExists = await context.PayrollEmployees
            .AsNoTracking()
            .AnyAsync(
                e => e.CompanyId == actor.CompanyId && e.NationalIdHash == nationalIdHash,
                cancellationToken);
        if (hashExists)
        {
            await transaction.RollbackAsync(cancellationToken);
            return Conflict<PayrollEmployeeSnapshot>(
                PayrollIssueCodes.DuplicateNationalId,
                "An employee with the same National ID already exists in this company.");
        }

        var entity = new PayrollEmployee
        {
            CompanyId = actor.CompanyId,
            EmployeeCode = normalizedCode,
            FullNameEn = command.FullNameEn.Trim(),
            FullNameAr = command.FullNameAr.Trim(),
            NationalIdMasked = nationalIdMasked,
            NationalIdHash = nationalIdHash,
            IbanMasked = ibanMasked,
            BankName = NormalizeOptional(command.BankName),
            Status = (byte)PayrollEmployeeStatus.Active,
            HireDate = command.HireDate,
            TerminationDate = null,
            BaseSalary = PayrollRules.RoundCurrency(command.BaseSalary),
            HousingAllowance = PayrollRules.RoundCurrency(command.HousingAllowance),
            TransportAllowance = PayrollRules.RoundCurrency(command.TransportAllowance),
            OtherFixedAllowance = PayrollRules.RoundCurrency(command.OtherFixedAllowance),
            IsSocialSecurityEligible = command.IsSocialSecurityEligible,
            IsIncomeTaxExempt = command.IsIncomeTaxExempt,
            AnnualPersonalExemption = PayrollRules.RoundCurrency(command.AnnualPersonalExemption),
            ExpenseAccountId = command.ExpenseAccountId,
            BranchId = command.Dimensions?.BranchId,
            DepartmentId = command.Dimensions?.DepartmentId,
            CostCenterId = command.Dimensions?.CostCenterId,
            ProjectId = command.Dimensions?.ProjectId,
            ProfitCenterId = command.Dimensions?.ProfitCenterId,
            PrivacySubjectReference = NormalizeOptional(command.PrivacySubjectReference),
            CreatedByUserId = actor.UserId,
            CreatedAtUtc = actor.OccurredAtUtc
        };

        context.PayrollEmployees.Add(entity);
        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (IsUniqueViolation(ex))
        {
            await transaction.RollbackAsync(cancellationToken);
            return Conflict<PayrollEmployeeSnapshot>(
                PayrollIssueCodes.Conflict,
                "Employee code or National ID conflicts with an existing employee record.");
        }

        // PDPL-compliant redacted audit payload: surrogate IDs, employee code, status, and eligibility flags only.
        AddAuditEvent(
            context,
            actor,
            "PAYROLL_EMPLOYEE_CREATED",
            TargetTypeEmployee,
            entity.Id,
            reason: null,
            before: null,
            after: new
            {
                entity.Id,
                entity.EmployeeCode,
                Status = PayrollEmployeeStatus.Active.ToString(),
                entity.ExpenseAccountId,
                entity.IsSocialSecurityEligible,
                entity.IsIncomeTaxExempt
            });

        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return Success(MapEmployee(entity));
    }

    public async Task<PayrollResult<PayrollEmployeeSnapshot>> UpdateEmployeeAsync(
        PayrollActor actor,
        long employeeId,
        UpdatePayrollEmployeeCommand command,
        string? ibanMasked,
        CancellationToken cancellationToken)
    {
        await using var context = _contextFactory();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);

        var entity = await context.PayrollEmployees
            .SingleOrDefaultAsync(
                e => e.CompanyId == actor.CompanyId && e.Id == employeeId,
                cancellationToken);
        if (entity is null)
        {
            await transaction.RollbackAsync(cancellationToken);
            return NotFound<PayrollEmployeeSnapshot>();
        }

        if (!entity.RowVersion.SequenceEqual(command.ExpectedRowVersion))
        {
            await transaction.RollbackAsync(cancellationToken);
            return ConcurrencyConflict<PayrollEmployeeSnapshot>();
        }

        if (command.TerminationDate.HasValue && command.TerminationDate.Value < entity.HireDate)
        {
            await transaction.RollbackAsync(cancellationToken);
            return ValidationFailed<PayrollEmployeeSnapshot>(
                new PayrollIssue(PayrollIssueCodes.ValidationFailed, "TerminationDate cannot precede HireDate."));
        }

        var accountIssue = await ValidatePostingAccountAsync(
            context,
            actor.CompanyId,
            command.ExpenseAccountId,
            "ExpenseAccountId",
            cancellationToken);
        if (accountIssue is not null)
        {
            await transaction.RollbackAsync(cancellationToken);
            return ValidationFailed<PayrollEmployeeSnapshot>(accountIssue);
        }

        var dimensionIssue = await ValidateDimensionsAsync(
            context,
            actor.CompanyId,
            command.Dimensions,
            cancellationToken);
        if (dimensionIssue is not null)
        {
            await transaction.RollbackAsync(cancellationToken);
            return ValidationFailed<PayrollEmployeeSnapshot>(dimensionIssue);
        }

        var beforeRedacted = new
        {
            entity.Id,
            entity.EmployeeCode,
            Status = ((PayrollEmployeeStatus)entity.Status).ToString(),
            entity.ExpenseAccountId,
            entity.IsSocialSecurityEligible,
            entity.IsIncomeTaxExempt
        };

        entity.FullNameEn = command.FullNameEn.Trim();
        entity.FullNameAr = command.FullNameAr.Trim();
        if (ibanMasked is not null)
        {
            entity.IbanMasked = ibanMasked;
        }

        entity.BankName = NormalizeOptional(command.BankName);
        entity.Status = (byte)command.Status;
        entity.TerminationDate = command.TerminationDate;
        entity.BaseSalary = PayrollRules.RoundCurrency(command.BaseSalary);
        entity.HousingAllowance = PayrollRules.RoundCurrency(command.HousingAllowance);
        entity.TransportAllowance = PayrollRules.RoundCurrency(command.TransportAllowance);
        entity.OtherFixedAllowance = PayrollRules.RoundCurrency(command.OtherFixedAllowance);
        entity.IsSocialSecurityEligible = command.IsSocialSecurityEligible;
        entity.IsIncomeTaxExempt = command.IsIncomeTaxExempt;
        entity.AnnualPersonalExemption = PayrollRules.RoundCurrency(command.AnnualPersonalExemption);
        entity.ExpenseAccountId = command.ExpenseAccountId;
        entity.BranchId = command.Dimensions?.BranchId;
        entity.DepartmentId = command.Dimensions?.DepartmentId;
        entity.CostCenterId = command.Dimensions?.CostCenterId;
        entity.ProjectId = command.Dimensions?.ProjectId;
        entity.ProfitCenterId = command.Dimensions?.ProfitCenterId;
        entity.PrivacySubjectReference = NormalizeOptional(command.PrivacySubjectReference);
        entity.UpdatedByUserId = actor.UserId;
        entity.UpdatedAtUtc = actor.OccurredAtUtc;

        // PDPL-compliant redacted audit payload: no plaintext National ID, IBAN, or individual salary figures.
        AddAuditEvent(
            context,
            actor,
            "PAYROLL_EMPLOYEE_UPDATED",
            TargetTypeEmployee,
            entity.Id,
            reason: null,
            before: beforeRedacted,
            after: new
            {
                entity.Id,
                entity.EmployeeCode,
                Status = command.Status.ToString(),
                entity.ExpenseAccountId,
                entity.IsSocialSecurityEligible,
                entity.IsIncomeTaxExempt
            });

        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            await transaction.RollbackAsync(cancellationToken);
            return ConcurrencyConflict<PayrollEmployeeSnapshot>();
        }

        await transaction.CommitAsync(cancellationToken);
        return Success(MapEmployee(entity));
    }

    public async Task<IReadOnlyList<PayrollStatutoryRuleVersionSnapshot>> ListStatutoryRuleVersionsAsync(
        long companyId,
        string? ruleCode,
        PayrollStatutoryRuleStatus? status,
        CancellationToken cancellationToken)
    {
        await using var context = _contextFactory();
        var query = context.PayrollStatutoryRuleVersions
            .AsNoTracking()
            .Where(r => r.CompanyId == companyId);

        if (!string.IsNullOrWhiteSpace(ruleCode))
        {
            var normalized = ruleCode.Trim();
            query = query.Where(r => r.RuleCode == normalized);
        }

        if (status.HasValue)
        {
            var statusByte = (byte)status.Value;
            query = query.Where(r => r.Status == statusByte);
        }

        var rules = await query
            .OrderBy(r => r.RuleCode)
            .ThenByDescending(r => r.VersionNumber)
            .ToArrayAsync(cancellationToken);

        if (rules.Length == 0)
        {
            return [];
        }

        var ruleIds = rules.Select(r => r.Id).ToArray();
        var brackets = await context.PayrollStatutoryTaxBrackets
            .AsNoTracking()
            .Where(b => b.CompanyId == companyId && ruleIds.Contains(b.RuleVersionId))
            .OrderBy(b => b.BracketOrder)
            .ToArrayAsync(cancellationToken);

        var bracketsByRule = brackets
            .GroupBy(b => b.RuleVersionId)
            .ToDictionary(g => g.Key, g => (IReadOnlyList<PayrollTaxBracketDefinition>)g.Select(MapBracket).ToArray());

        return rules
            .Select(r => MapStatutoryRule(r, bracketsByRule.GetValueOrDefault(r.Id, [])))
            .ToArray();
    }

    public async Task<PayrollStatutoryRuleVersionSnapshot?> GetStatutoryRuleVersionAsync(
        long companyId,
        long ruleVersionId,
        CancellationToken cancellationToken)
    {
        await using var context = _contextFactory();
        var rule = await context.PayrollStatutoryRuleVersions
            .AsNoTracking()
            .SingleOrDefaultAsync(
                r => r.CompanyId == companyId && r.Id == ruleVersionId,
                cancellationToken);
        if (rule is null)
        {
            return null;
        }

        var brackets = await context.PayrollStatutoryTaxBrackets
            .AsNoTracking()
            .Where(b => b.CompanyId == companyId && b.RuleVersionId == rule.Id)
            .OrderBy(b => b.BracketOrder)
            .Select(b => new PayrollTaxBracketDefinition(
                b.BracketOrder,
                b.AnnualLowerBound,
                b.AnnualUpperBound,
                b.MarginalRate))
            .ToArrayAsync(cancellationToken);

        return MapStatutoryRule(rule, brackets);
    }

    public async Task<PayrollStatutoryRuleVersionSnapshot?> GetActiveStatutoryRuleVersionForDateAsync(
        long companyId,
        DateOnly effectiveDate,
        CancellationToken cancellationToken)
    {
        await using var context = _contextFactory();
        var activeByte = (byte)PayrollStatutoryRuleStatus.Active;
        var rule = await context.PayrollStatutoryRuleVersions
            .AsNoTracking()
            .Where(r =>
                r.CompanyId == companyId &&
                r.Status == activeByte &&
                r.EffectiveFrom <= effectiveDate &&
                (r.EffectiveTo == null || r.EffectiveTo >= effectiveDate))
            .OrderByDescending(r => r.EffectiveFrom)
            .ThenByDescending(r => r.VersionNumber)
            .FirstOrDefaultAsync(cancellationToken);

        if (rule is null)
        {
            return null;
        }

        var brackets = await context.PayrollStatutoryTaxBrackets
            .AsNoTracking()
            .Where(b => b.CompanyId == companyId && b.RuleVersionId == rule.Id)
            .OrderBy(b => b.BracketOrder)
            .Select(b => new PayrollTaxBracketDefinition(
                b.BracketOrder,
                b.AnnualLowerBound,
                b.AnnualUpperBound,
                b.MarginalRate))
            .ToArrayAsync(cancellationToken);

        return MapStatutoryRule(rule, brackets);
    }

    public async Task<PayrollResult<PayrollStatutoryRuleVersionSnapshot>> CreateStatutoryRuleVersionAsync(
        PayrollActor actor,
        CreatePayrollStatutoryRuleVersionCommand command,
        CancellationToken cancellationToken)
    {
        await using var context = _contextFactory();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);

        await context.Companies
            .FromSql(
                $"""
                 SELECT *
                 FROM [core].[Company] WITH (UPDLOCK, HOLDLOCK)
                 WHERE [Id] = {actor.CompanyId}
                 """)
            .Select(c => c.Id)
            .SingleOrDefaultAsync(cancellationToken);

        var normalizedCode = command.RuleCode.Trim();
        var maxVersion = await context.PayrollStatutoryRuleVersions
            .Where(r => r.CompanyId == actor.CompanyId && r.RuleCode == normalizedCode)
            .Select(r => (int?)r.VersionNumber)
            .MaxAsync(cancellationToken) ?? 0;

        var entity = new PayrollStatutoryRuleVersion
        {
            CompanyId = actor.CompanyId,
            RuleCode = normalizedCode,
            VersionNumber = maxVersion + 1,
            Status = (byte)PayrollStatutoryRuleStatus.Draft,
            EffectiveFrom = command.EffectiveFrom,
            EffectiveTo = command.EffectiveTo,
            EmployeeSscRate = command.EmployeeSscRate,
            EmployerSscRate = command.EmployerSscRate,
            SscMonthlySalaryCeiling = command.SscMonthlySalaryCeiling.HasValue
                ? PayrollRules.RoundCurrency(command.SscMonthlySalaryCeiling.Value)
                : null,
            StandardAnnualExemption = PayrollRules.RoundCurrency(command.StandardAnnualExemption),
            AuthorityReference = command.AuthorityReference.Trim(),
            AuthorityVerifiedOn = command.AuthorityVerifiedOn,
            Notes = NormalizeOptional(command.Notes),
            CreatedByUserId = actor.UserId,
            CreatedAtUtc = actor.OccurredAtUtc
        };

        context.PayrollStatutoryRuleVersions.Add(entity);
        await context.SaveChangesAsync(cancellationToken);

        var orderedBrackets = (command.TaxBrackets ?? [])
            .OrderBy(b => b.BracketOrder)
            .ToArray();

        if (orderedBrackets.Length > 0)
        {
            var bracketEntities = orderedBrackets
                .Select(b => new PayrollStatutoryTaxBracket
                {
                    CompanyId = actor.CompanyId,
                    RuleVersionId = entity.Id,
                    BracketOrder = b.BracketOrder,
                    AnnualLowerBound = PayrollRules.RoundCurrency(b.AnnualLowerBound),
                    AnnualUpperBound = b.AnnualUpperBound.HasValue
                        ? PayrollRules.RoundCurrency(b.AnnualUpperBound.Value)
                        : null,
                    MarginalRate = b.MarginalRate
                })
                .ToArray();

            context.PayrollStatutoryTaxBrackets.AddRange(bracketEntities);
        }

        AddAuditEvent(
            context,
            actor,
            "PAYROLL_STATUTORY_RULE_CREATED",
            TargetTypeStatutoryRule,
            entity.Id,
            reason: null,
            before: null,
            after: new
            {
                entity.Id,
                entity.RuleCode,
                entity.VersionNumber,
                Status = PayrollStatutoryRuleStatus.Draft.ToString(),
                entity.EffectiveFrom,
                entity.EffectiveTo,
                BracketCount = orderedBrackets.Length
            });

        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return Success(MapStatutoryRule(entity, orderedBrackets));
    }

    public async Task<PayrollResult<PayrollStatutoryRuleVersionSnapshot>> ActivateStatutoryRuleVersionAsync(
        PayrollActor actor,
        long ruleVersionId,
        ActivatePayrollStatutoryRuleVersionCommand command,
        CancellationToken cancellationToken)
    {
        await using var context = _contextFactory();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);

        var entity = await context.PayrollStatutoryRuleVersions
            .SingleOrDefaultAsync(
                r => r.CompanyId == actor.CompanyId && r.Id == ruleVersionId,
                cancellationToken);
        if (entity is null)
        {
            await transaction.RollbackAsync(cancellationToken);
            return NotFound<PayrollStatutoryRuleVersionSnapshot>();
        }

        if (!entity.RowVersion.SequenceEqual(command.ExpectedRowVersion))
        {
            await transaction.RollbackAsync(cancellationToken);
            return ConcurrencyConflict<PayrollStatutoryRuleVersionSnapshot>();
        }

        if (entity.Status != (byte)PayrollStatutoryRuleStatus.Draft)
        {
            await transaction.RollbackAsync(cancellationToken);
            return Conflict<PayrollStatutoryRuleVersionSnapshot>(
                PayrollIssueCodes.Conflict,
                $"Statutory rule version {entity.Id} is in status '{(PayrollStatutoryRuleStatus)entity.Status}' and can only be activated from Draft status.");
        }

        var activeByte = (byte)PayrollStatutoryRuleStatus.Active;
        var priorActive = await context.PayrollStatutoryRuleVersions
            .Where(r =>
                r.CompanyId == actor.CompanyId &&
                r.RuleCode == entity.RuleCode &&
                r.Status == activeByte &&
                r.Id != entity.Id)
            .ToArrayAsync(cancellationToken);

        foreach (var prior in priorActive)
        {
            prior.Status = (byte)PayrollStatutoryRuleStatus.Superseded;
            prior.SupersededAtUtc = actor.OccurredAtUtc;
        }

        entity.Status = (byte)PayrollStatutoryRuleStatus.Active;
        entity.ActivatedByUserId = actor.UserId;
        entity.ActivatedAtUtc = actor.OccurredAtUtc;

        AddAuditEvent(
            context,
            actor,
            "PAYROLL_STATUTORY_RULE_ACTIVATED",
            TargetTypeStatutoryRule,
            entity.Id,
            reason: null,
            before: new
            {
                entity.Id,
                Status = PayrollStatutoryRuleStatus.Draft.ToString()
            },
            after: new
            {
                entity.Id,
                entity.RuleCode,
                entity.VersionNumber,
                Status = PayrollStatutoryRuleStatus.Active.ToString(),
                SupersededIds = priorActive.Select(p => p.Id).ToArray()
            });

        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            await transaction.RollbackAsync(cancellationToken);
            return ConcurrencyConflict<PayrollStatutoryRuleVersionSnapshot>();
        }

        await transaction.CommitAsync(cancellationToken);

        var brackets = await context.PayrollStatutoryTaxBrackets
            .AsNoTracking()
            .Where(b => b.CompanyId == actor.CompanyId && b.RuleVersionId == entity.Id)
            .OrderBy(b => b.BracketOrder)
            .Select(b => new PayrollTaxBracketDefinition(
                b.BracketOrder,
                b.AnnualLowerBound,
                b.AnnualUpperBound,
                b.MarginalRate))
            .ToArrayAsync(cancellationToken);

        return Success(MapStatutoryRule(entity, brackets));
    }

    public async Task<IReadOnlyList<PayrollRegimeActivationSnapshot>> ListRegimeActivationsAsync(
        long companyId,
        CancellationToken cancellationToken)
    {
        await using var context = _contextFactory();
        var rows = await context.PayrollRegimeActivations
            .AsNoTracking()
            .Where(a => a.CompanyId == companyId)
            .OrderByDescending(a => a.CreatedAtUtc)
            .ThenByDescending(a => a.Id)
            .ToArrayAsync(cancellationToken);

        return rows.Select(MapActivation).ToArray();
    }

    public async Task<PayrollRegimeActivationSnapshot?> GetLatestActiveRegimeActivationAsync(
        long companyId,
        CancellationToken cancellationToken)
    {
        await using var context = _contextFactory();
        var activeByte = (byte)PayrollActivationState.Active;
        var row = await context.PayrollRegimeActivations
            .AsNoTracking()
            .Where(a => a.CompanyId == companyId && a.ActivationState == activeByte)
            .OrderByDescending(a => a.Id)
            .FirstOrDefaultAsync(cancellationToken);

        return row is null ? null : MapActivation(row);
    }

    public async Task<PayrollResult<PayrollRegimeActivationSnapshot>> RecordRegimeActivationAsync(
        PayrollActor actor,
        RecordPayrollRegimeActivationCommand command,
        CancellationToken cancellationToken)
    {
        await using var context = _contextFactory();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);

        var entity = new PayrollRegimeActivation
        {
            CompanyId = actor.CompanyId,
            ActivationState = (byte)command.ActivationState,
            AuthorityReference = command.AuthorityReference.Trim(),
            AuthorityVerifiedOn = command.AuthorityVerifiedOn,
            ProfessionalReviewReference = command.ProfessionalReviewReference.Trim(),
            ReviewedBy = command.ReviewedBy.Trim(),
            PrivacyAssessmentReference = command.PrivacyAssessmentReference.Trim(),
            ReviewValidUntil = command.ReviewValidUntil,
            Notes = NormalizeOptional(command.Notes),
            CreatedByUserId = actor.UserId,
            CreatedAtUtc = actor.OccurredAtUtc
        };

        context.PayrollRegimeActivations.Add(entity);
        await context.SaveChangesAsync(cancellationToken);

        AddAuditEvent(
            context,
            actor,
            "PAYROLL_REGIME_ACTIVATION_RECORDED",
            TargetTypeRegimeActivation,
            entity.Id,
            reason: null,
            before: null,
            after: new
            {
                entity.Id,
                ActivationState = command.ActivationState.ToString(),
                entity.AuthorityVerifiedOn,
                entity.ReviewValidUntil
            });

        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return Success(MapActivation(entity));
    }

    public async Task<PayrollResult<PayrollRegimeActivationSnapshot>> RevokeRegimeActivationAsync(
        PayrollActor actor,
        long activationId,
        RevokePayrollRegimeActivationCommand command,
        CancellationToken cancellationToken)
    {
        await using var context = _contextFactory();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);

        var entity = await context.PayrollRegimeActivations
            .SingleOrDefaultAsync(
                a => a.CompanyId == actor.CompanyId && a.Id == activationId,
                cancellationToken);
        if (entity is null)
        {
            await transaction.RollbackAsync(cancellationToken);
            return NotFound<PayrollRegimeActivationSnapshot>();
        }

        if (!entity.RowVersion.SequenceEqual(command.ExpectedRowVersion))
        {
            await transaction.RollbackAsync(cancellationToken);
            return ConcurrencyConflict<PayrollRegimeActivationSnapshot>();
        }

        if (entity.ActivationState == (byte)PayrollActivationState.Revoked)
        {
            await transaction.RollbackAsync(cancellationToken);
            return Conflict<PayrollRegimeActivationSnapshot>(
                PayrollIssueCodes.Conflict,
                "Payroll regime activation is already revoked.");
        }

        var priorState = ((PayrollActivationState)entity.ActivationState).ToString();
        var normalizedReason = command.Reason.Trim();

        entity.ActivationState = (byte)PayrollActivationState.Revoked;
        entity.RevokedByUserId = actor.UserId;
        entity.RevokedAtUtc = actor.OccurredAtUtc;
        entity.RevocationReason = normalizedReason;

        AddAuditEvent(
            context,
            actor,
            "PAYROLL_REGIME_ACTIVATION_REVOKED",
            TargetTypeRegimeActivation,
            entity.Id,
            reason: normalizedReason,
            before: new { entity.Id, ActivationState = priorState },
            after: new { entity.Id, ActivationState = PayrollActivationState.Revoked.ToString() });

        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            await transaction.RollbackAsync(cancellationToken);
            return ConcurrencyConflict<PayrollRegimeActivationSnapshot>();
        }

        await transaction.CommitAsync(cancellationToken);
        return Success(MapActivation(entity));
    }

    private static async Task<PayrollIssue?> ValidatePostingAccountAsync(
        LedgerFlowDbContext context,
        long companyId,
        long accountId,
        string fieldName,
        CancellationToken cancellationToken)
    {
        var account = await context.Accounts
            .AsNoTracking()
            .Where(a => a.CompanyId == companyId && a.Id == accountId)
            .Select(a => new { a.Id, a.IsActive, a.IsPostingAccount })
            .SingleOrDefaultAsync(cancellationToken);

        if (account is null || !account.IsActive || !account.IsPostingAccount)
        {
            return new PayrollIssue(
                PayrollIssueCodes.InvalidAccount,
                $"{fieldName} ({accountId}) must reference an active posting account in the authenticated company.");
        }

        return null;
    }

    private static async Task<List<PayrollIssue>> ValidateRunAccountsAsync(
        LedgerFlowDbContext context,
        long companyId,
        PayrollJournalAccountMap accounts,
        CancellationToken cancellationToken)
    {
        var checks = new (long Id, string Name)[]
        {
            (accounts.EmployerSscExpenseAccountId, nameof(accounts.EmployerSscExpenseAccountId)),
            (accounts.NetPayrollPayableAccountId, nameof(accounts.NetPayrollPayableAccountId)),
            (accounts.SscPayableAccountId, nameof(accounts.SscPayableAccountId)),
            (accounts.IncomeTaxPayableAccountId, nameof(accounts.IncomeTaxPayableAccountId)),
            (accounts.OtherDeductionsPayableAccountId, nameof(accounts.OtherDeductionsPayableAccountId))
        };

        var distinctIds = checks.Select(c => c.Id).Distinct().ToArray();
        var validAccounts = await context.Accounts
            .AsNoTracking()
            .Where(a => a.CompanyId == companyId && distinctIds.Contains(a.Id) && a.IsActive && a.IsPostingAccount)
            .Select(a => a.Id)
            .ToHashSetAsync(cancellationToken);

        var issues = new List<PayrollIssue>();
        foreach (var (id, name) in checks)
        {
            if (!validAccounts.Contains(id))
            {
                issues.Add(new PayrollIssue(
                    PayrollIssueCodes.InvalidAccount,
                    $"{name} ({id}) must reference an active posting account in the authenticated company."));
            }
        }

        return issues;
    }

    private static async Task<PayrollIssue?> ValidateDimensionsAsync(
        LedgerFlowDbContext context,
        long companyId,
        DimensionAssignment? dimensions,
        CancellationToken cancellationToken)
    {
        if (dimensions is null)
        {
            return null;
        }

        if (dimensions.BranchId is { } branchId &&
            !await context.Branches.AsNoTracking().AnyAsync(b => b.CompanyId == companyId && b.Id == branchId && b.IsActive, cancellationToken))
        {
            return new PayrollIssue(PayrollIssueCodes.InvalidDimension, $"BranchId {branchId} is not an active branch.");
        }

        if (dimensions.DepartmentId is { } deptId &&
            !await context.Departments.AsNoTracking().AnyAsync(d => d.CompanyId == companyId && d.Id == deptId && d.IsActive, cancellationToken))
        {
            return new PayrollIssue(PayrollIssueCodes.InvalidDimension, $"DepartmentId {deptId} is not an active department.");
        }

        if (dimensions.CostCenterId is { } ccId &&
            !await context.CostCenters.AsNoTracking().AnyAsync(c => c.CompanyId == companyId && c.Id == ccId && c.IsActive, cancellationToken))
        {
            return new PayrollIssue(PayrollIssueCodes.InvalidDimension, $"CostCenterId {ccId} is not an active cost center.");
        }

        if (dimensions.ProjectId is { } projId &&
            !await context.Projects.AsNoTracking().AnyAsync(p => p.CompanyId == companyId && p.Id == projId && p.IsActive, cancellationToken))
        {
            return new PayrollIssue(PayrollIssueCodes.InvalidDimension, $"ProjectId {projId} is not an active project.");
        }

        if (dimensions.ProfitCenterId is { } pcId &&
            !await context.ProfitCenters.AsNoTracking().AnyAsync(pc => pc.CompanyId == companyId && pc.Id == pcId && pc.IsActive, cancellationToken))
        {
            return new PayrollIssue(PayrollIssueCodes.InvalidDimension, $"ProfitCenterId {pcId} is not an active profit center.");
        }

        return null;
    }

    private static PayrollResult<T>? ValidateIdempotentReplay<T>(
        CommandExecution existing,
        string expectedCommandType,
        string expectedRequestHash)
    {
        var expectedHashBytes = Convert.FromHexString(expectedRequestHash);
        if (!string.Equals(existing.CommandType, expectedCommandType, StringComparison.Ordinal) ||
            !existing.RequestHash.AsSpan().SequenceEqual(expectedHashBytes))
        {
            return Conflict<T>(
                PayrollIssueCodes.CommandIdReuseMismatch,
                "CommandId was previously used with a different payroll request payload.");
        }

        if (existing.Status != FinancialCommandStates.Succeeded || !existing.TargetEntityId.HasValue)
        {
            return Conflict<T>(
                PayrollIssueCodes.CommandInProgress,
                "The payroll command is currently in progress.");
        }

        return null;
    }

    private static void AddCommandExecution(
        LedgerFlowDbContext context,
        long companyId,
        Guid commandId,
        string commandType,
        string targetEntityType,
        long targetEntityId,
        string requestHash,
        long userId,
        DateTimeOffset occurredAtUtc)
    {
        context.CommandExecutions.Add(new CommandExecution
        {
            CompanyId = companyId,
            CommandId = commandId,
            CommandType = commandType,
            TargetEntityType = targetEntityType,
            TargetEntityId = targetEntityId,
            RequestHash = Convert.FromHexString(requestHash),
            Status = FinancialCommandStates.Succeeded,
            CreatedByUserId = userId,
            CreatedAtUtc = occurredAtUtc.UtcDateTime,
            CompletedAtUtc = occurredAtUtc.UtcDateTime
        });
    }

    private static void AddAuditEvent(
        LedgerFlowDbContext context,
        PayrollActor actor,
        string eventType,
        string entityType,
        long entityId,
        string? reason,
        object? before,
        object after,
        string? payloadHash = null)
    {
        context.AuditEvents.Add(new AuditEvent
        {
            CompanyId = actor.CompanyId,
            UserId = actor.UserId,
            EventType = eventType,
            EntityType = entityType,
            EntityId = entityId,
            OccurredAtUtc = actor.OccurredAtUtc.UtcDateTime,
            ClientMachine = actor.ClientMachine,
            CorrelationId = actor.CorrelationId,
            Reason = reason,
            BeforeJson = before is null ? null : JsonSerializer.Serialize(before, PayloadJsonOptions),
            AfterJson = JsonSerializer.Serialize(after, PayloadJsonOptions),
            PayloadHash = string.IsNullOrWhiteSpace(payloadHash) ? null : Convert.FromHexString(payloadHash)
        });
    }

    private static PayrollEmployeeSnapshot MapEmployee(PayrollEmployee entity) =>
        new(
            entity.Id,
            entity.CompanyId,
            entity.EmployeeCode,
            entity.FullNameEn,
            entity.FullNameAr,
            entity.NationalIdMasked,
            entity.IbanMasked,
            entity.BankName,
            (PayrollEmployeeStatus)entity.Status,
            entity.HireDate,
            entity.TerminationDate,
            entity.BaseSalary,
            entity.HousingAllowance,
            entity.TransportAllowance,
            entity.OtherFixedAllowance,
            entity.IsSocialSecurityEligible,
            entity.IsIncomeTaxExempt,
            entity.AnnualPersonalExemption,
            entity.ExpenseAccountId,
            ToDimensionAssignment(entity.BranchId, entity.DepartmentId, entity.CostCenterId, entity.ProjectId, entity.ProfitCenterId),
            entity.PrivacySubjectReference,
            entity.CreatedByUserId,
            entity.CreatedAtUtc,
            entity.UpdatedByUserId,
            entity.UpdatedAtUtc,
            entity.RowVersion.ToArray());

    private static PayrollTaxBracketDefinition MapBracket(PayrollStatutoryTaxBracket entity) =>
        new(
            entity.BracketOrder,
            entity.AnnualLowerBound,
            entity.AnnualUpperBound,
            entity.MarginalRate);

    private static PayrollStatutoryRuleVersionSnapshot MapStatutoryRule(
        PayrollStatutoryRuleVersion entity,
        IReadOnlyList<PayrollTaxBracketDefinition> brackets) =>
        new(
            entity.Id,
            entity.CompanyId,
            entity.RuleCode,
            entity.VersionNumber,
            (PayrollStatutoryRuleStatus)entity.Status,
            entity.EffectiveFrom,
            entity.EffectiveTo,
            entity.EmployeeSscRate,
            entity.EmployerSscRate,
            entity.SscMonthlySalaryCeiling,
            entity.StandardAnnualExemption,
            entity.AuthorityReference,
            entity.AuthorityVerifiedOn,
            entity.Notes,
            brackets,
            entity.CreatedByUserId,
            entity.CreatedAtUtc,
            entity.ActivatedByUserId,
            entity.ActivatedAtUtc,
            entity.SupersededAtUtc,
            entity.RowVersion.ToArray());

    private static PayrollRegimeActivationSnapshot MapActivation(PayrollRegimeActivation entity) =>
        new(
            entity.Id,
            entity.CompanyId,
            (PayrollActivationState)entity.ActivationState,
            entity.AuthorityReference,
            entity.AuthorityVerifiedOn,
            entity.ProfessionalReviewReference,
            entity.ReviewedBy,
            entity.PrivacyAssessmentReference,
            entity.ReviewValidUntil,
            entity.Notes,
            entity.CreatedByUserId,
            entity.CreatedAtUtc,
            entity.RevokedByUserId,
            entity.RevokedAtUtc,
            entity.RevocationReason,
            entity.RowVersion.ToArray());

    private static PayrollRunSummarySnapshot MapRunSummary(PayrollRun entity) =>
        new(
            entity.Id,
            entity.CompanyId,
            entity.RunNo,
            entity.FiscalYearId,
            entity.AccountingPeriodId,
            (PayrollRunKind)entity.RunKind,
            (PayrollRunStatus)entity.Status,
            entity.PayDate,
            entity.CurrencyCode,
            entity.RuleVersionId,
            entity.ActivationId,
            entity.EmployerSscExpenseAccountId,
            entity.NetPayrollPayableAccountId,
            entity.SscPayableAccountId,
            entity.IncomeTaxPayableAccountId,
            entity.OtherDeductionsPayableAccountId,
            entity.EmployeeCount,
            entity.TotalGrossSalary,
            entity.TotalEmployeeSsc,
            entity.TotalEmployerSsc,
            entity.TotalIncomeTax,
            entity.TotalOtherDeductions,
            entity.TotalNetPay,
            entity.WorkflowApprovalId,
            entity.JournalEntryId,
            entity.ReversalJournalEntryId,
            entity.ReversalReason,
            entity.Notes,
            entity.CommandId,
            entity.CreatedByUserId,
            entity.CreatedAtUtc,
            entity.CalculatedByUserId,
            entity.CalculatedAtUtc,
            entity.ApprovedByUserId,
            entity.ApprovedAtUtc,
            entity.PostedByUserId,
            entity.PostedAtUtc,
            entity.ReversedByUserId,
            entity.ReversedAtUtc,
            entity.RowVersion.ToArray());

    private static DimensionAssignment? ToDimensionAssignment(
        long? branchId,
        long? departmentId,
        long? costCenterId,
        long? projectId,
        long? profitCenterId) =>
        branchId is null &&
        departmentId is null &&
        costCenterId is null &&
        projectId is null &&
        profitCenterId is null
            ? null
            : new DimensionAssignment(
                CostCenterId: costCenterId,
                DepartmentId: departmentId,
                BranchId: branchId,
                ProjectId: projectId,
                ProfitCenterId: profitCenterId);

    private static string? NormalizeOptional(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static string ComputeRequestHash(string payload) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(payload))).ToLowerInvariant();

    private static bool IsUniqueViolation(DbUpdateException exception) =>
        exception.InnerException is SqlException { Number: 2601 or 2627 };

    private static PayrollResult<T> Success<T>(T value) =>
        new(PayrollOperationStatus.Success, value, []);

    private static PayrollResult<T> NotFound<T>() =>
        new(PayrollOperationStatus.NotFound, default, [new PayrollIssue(PayrollIssueCodes.ResourceNotFound, "Requested payroll resource was not found.")]);

    private static PayrollResult<T> ValidationFailed<T>(PayrollIssue issue) =>
        new(PayrollOperationStatus.ValidationFailed, default, [issue]);

    private static PayrollResult<T> Conflict<T>(string code, string message) =>
        new(PayrollOperationStatus.Conflict, default, [new PayrollIssue(code, message)]);

    private static PayrollResult<T> ConcurrencyConflict<T>() =>
        new(PayrollOperationStatus.ConcurrencyConflict, default, [new PayrollIssue(PayrollIssueCodes.ConcurrencyConflict, "The payroll record was modified concurrently.")]);

    private static PayrollResult<T> PeriodLocked<T>(string message) =>
        new(PayrollOperationStatus.PeriodLocked, default, [new PayrollIssue(PayrollIssueCodes.PeriodLocked, message)]);
}
