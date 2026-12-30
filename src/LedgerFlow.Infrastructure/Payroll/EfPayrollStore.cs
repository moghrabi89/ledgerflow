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

public sealed class EfPayrollStore : IPayrollStore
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

    public async Task<IReadOnlyList<PayrollRunSummarySnapshot>> ListRunsAsync(
        long companyId,
        long? fiscalYearId,
        PayrollRunStatus? status,
        CancellationToken cancellationToken)
    {
        await using var context = _contextFactory();
        var query = context.PayrollRuns
            .AsNoTracking()
            .Where(r => r.CompanyId == companyId);

        if (fiscalYearId.HasValue)
        {
            query = query.Where(r => r.FiscalYearId == fiscalYearId.Value);
        }

        if (status.HasValue)
        {
            var statusByte = (byte)status.Value;
            query = query.Where(r => r.Status == statusByte);
        }

        var rows = await query
            .OrderByDescending(r => r.PayDate)
            .ThenByDescending(r => r.Id)
            .ToArrayAsync(cancellationToken);

        return rows.Select(MapRunSummary).ToArray();
    }

    public async Task<PayrollRunDetailSnapshot?> GetRunAsync(
        long companyId,
        long payrollRunId,
        CancellationToken cancellationToken)
    {
        await using var context = _contextFactory();
        return await LoadRunDetailAsync(context, companyId, payrollRunId, cancellationToken);
    }

    public async Task<PayrollResult<PayrollRunDetailSnapshot>> CreateAndCalculateRunAsync(
        PayrollActor actor,
        CreateAndCalculatePayrollRunCommand command,
        long ruleVersionId,
        long activationId,
        IReadOnlyList<PayrollLineCalculationResult> calculatedLines,
        PayrollRunTotals totals,
        CancellationToken cancellationToken)
    {
        var normalizedNotes = NormalizeOptional(command.Notes);
        var requestHash = ComputeRequestHash(
            JsonSerializer.Serialize(new
            {
                commandType = CommandTypeCreateRun,
                actor.CompanyId,
                command.FiscalYearId,
                command.AccountingPeriodId,
                runKind = (byte)command.RunKind,
                payDate = command.PayDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                ruleVersionId,
                activationId,
                command.Accounts,
                totals.EmployeeCount,
                totals.TotalGrossSalary,
                totals.TotalNetPay,
                notes = normalizedNotes
            }, PayloadJsonOptions));

        await using var context = _contextFactory();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);

        var existingCommand = await FinancialPostingPersistence.LockCommandExecutionAsync(
            context,
            actor.CompanyId,
            command.CommandId,
            cancellationToken);
        if (existingCommand is not null)
        {
            var replayCheck = ValidateIdempotentReplay<PayrollRunDetailSnapshot>(
                existingCommand,
                CommandTypeCreateRun,
                requestHash);
            if (replayCheck is not null)
            {
                await transaction.RollbackAsync(cancellationToken);
                return replayCheck;
            }

            var existingRun = await LoadRunDetailAsync(
                context,
                actor.CompanyId,
                existingCommand.TargetEntityId!.Value,
                cancellationToken);
            await transaction.RollbackAsync(cancellationToken);
            return existingRun is null
                ? NotFound<PayrollRunDetailSnapshot>()
                : Success(existingRun);
        }

        var company = await context.Companies
            .AsNoTracking()
            .SingleOrDefaultAsync(c => c.Id == actor.CompanyId, cancellationToken);
        if (company is null)
        {
            await transaction.RollbackAsync(cancellationToken);
            return NotFound<PayrollRunDetailSnapshot>();
        }

        var fiscalYear = await context.FiscalYears
            .AsNoTracking()
            .SingleOrDefaultAsync(
                fy => fy.CompanyId == actor.CompanyId && fy.Id == command.FiscalYearId,
                cancellationToken);
        var period = await context.AccountingPeriods
            .FromSql(
                $"""
                 SELECT *
                 FROM [acct].[AccountingPeriod] WITH (UPDLOCK, HOLDLOCK)
                 WHERE [CompanyId] = {actor.CompanyId}
                   AND [Id] = {command.AccountingPeriodId}
                   AND [FiscalYearId] = {command.FiscalYearId}
                 """)
            .SingleOrDefaultAsync(cancellationToken);

        if (fiscalYear is null || period is null)
        {
            await transaction.RollbackAsync(cancellationToken);
            return ValidationFailed<PayrollRunDetailSnapshot>(
                new PayrollIssue(PayrollIssueCodes.ValidationFailed, "Fiscal year or accounting period was not found."));
        }

        if (command.PayDate < fiscalYear.StartDate ||
            command.PayDate > fiscalYear.EndDate ||
            command.PayDate < period.StartDate ||
            command.PayDate > period.EndDate)
        {
            await transaction.RollbackAsync(cancellationToken);
            return ValidationFailed<PayrollRunDetailSnapshot>(
                new PayrollIssue(PayrollIssueCodes.ValidationFailed, "PayDate does not fall within the selected accounting period."));
        }

        if (fiscalYear.Status != 0 ||
            fiscalYear.ClosedAtUtc.HasValue ||
            period.Status != (byte)AccountingPeriodStatus.Open)
        {
            await transaction.RollbackAsync(cancellationToken);
            return PeriodLocked<PayrollRunDetailSnapshot>(
                "The selected accounting period is locked or closed.");
        }

        var accountIssues = await ValidateRunAccountsAsync(context, actor.CompanyId, command.Accounts, cancellationToken);
        if (accountIssues.Count > 0)
        {
            await transaction.RollbackAsync(cancellationToken);
            return new PayrollResult<PayrollRunDetailSnapshot>(
                PayrollOperationStatus.ValidationFailed,
                null,
                accountIssues);
        }

        var runKindByte = (byte)command.RunKind;
        var reversedByte = (byte)PayrollRunStatus.Reversed;
        var cancelledByte = (byte)PayrollRunStatus.Cancelled;
        var activeRunExists = await context.PayrollRuns
            .AsNoTracking()
            .AnyAsync(
                r =>
                    r.CompanyId == actor.CompanyId &&
                    r.AccountingPeriodId == command.AccountingPeriodId &&
                    r.RunKind == runKindByte &&
                    r.Status != reversedByte &&
                    r.Status != cancelledByte,
                cancellationToken);
        if (activeRunExists)
        {
            await transaction.RollbackAsync(cancellationToken);
            return Conflict<PayrollRunDetailSnapshot>(
                PayrollIssueCodes.Conflict,
                $"An active {command.RunKind} payroll run already exists for accounting period {command.AccountingPeriodId}.");
        }

        await _faultInjector.CheckpointAsync(
            FinancialTransactionCheckpoint.BeforeSequenceAllocation,
            cancellationToken);

        var runNo = await FinancialPostingPersistence.AllocateDocumentNumberAsync(
            context,
            actor.CompanyId,
            command.FiscalYearId,
            FinancialDocumentType.PayrollRun,
            "PAY",
            cancellationToken);

        await _faultInjector.CheckpointAsync(
            FinancialTransactionCheckpoint.AfterSequenceAllocationBeforeFinancialWrite,
            cancellationToken);

        var run = new PayrollRun
        {
            CompanyId = actor.CompanyId,
            RunNo = runNo,
            FiscalYearId = command.FiscalYearId,
            AccountingPeriodId = command.AccountingPeriodId,
            RunKind = runKindByte,
            Status = (byte)PayrollRunStatus.Calculated,
            PayDate = command.PayDate,
            CurrencyCode = company.BaseCurrencyCode,
            RuleVersionId = ruleVersionId,
            ActivationId = activationId,
            EmployerSscExpenseAccountId = command.Accounts.EmployerSscExpenseAccountId,
            NetPayrollPayableAccountId = command.Accounts.NetPayrollPayableAccountId,
            SscPayableAccountId = command.Accounts.SscPayableAccountId,
            IncomeTaxPayableAccountId = command.Accounts.IncomeTaxPayableAccountId,
            OtherDeductionsPayableAccountId = command.Accounts.OtherDeductionsPayableAccountId,
            EmployeeCount = totals.EmployeeCount,
            TotalGrossSalary = totals.TotalGrossSalary,
            TotalEmployeeSsc = totals.TotalEmployeeSsc,
            TotalEmployerSsc = totals.TotalEmployerSsc,
            TotalIncomeTax = totals.TotalIncomeTax,
            TotalOtherDeductions = totals.TotalOtherDeductions,
            TotalNetPay = totals.TotalNetPay,
            Notes = normalizedNotes,
            CommandId = command.CommandId,
            CreatedByUserId = actor.UserId,
            CreatedAtUtc = actor.OccurredAtUtc,
            CalculatedByUserId = actor.UserId,
            CalculatedAtUtc = actor.OccurredAtUtc
        };

        context.PayrollRuns.Add(run);
        await context.SaveChangesAsync(cancellationToken);

        var lineEntities = calculatedLines
            .Select(line => new PayrollRunLine
            {
                CompanyId = actor.CompanyId,
                PayrollRunId = run.Id,
                EmployeeId = line.EmployeeId,
                ExpenseAccountId = line.ExpenseAccountId,
                BranchId = line.Dimensions?.BranchId,
                DepartmentId = line.Dimensions?.DepartmentId,
                CostCenterId = line.Dimensions?.CostCenterId,
                ProjectId = line.Dimensions?.ProjectId,
                ProfitCenterId = line.Dimensions?.ProfitCenterId,
                BaseSalary = line.BaseSalary,
                HousingAllowance = line.HousingAllowance,
                TransportAllowance = line.TransportAllowance,
                OtherFixedAllowance = line.OtherFixedAllowance,
                GrossSalary = line.GrossSalary,
                InsurableSalary = line.InsurableSalary,
                EmployeeSscAmount = line.EmployeeSscAmount,
                EmployerSscAmount = line.EmployerSscAmount,
                AnnualizedTaxableIncome = line.AnnualizedTaxableIncome,
                IncomeTaxAmount = line.IncomeTaxAmount,
                OtherDeductionsAmount = line.OtherDeductionsAmount,
                NetPay = line.NetPay
            })
            .ToArray();

        context.PayrollRunLines.AddRange(lineEntities);

        AddCommandExecution(
            context,
            actor.CompanyId,
            command.CommandId,
            CommandTypeCreateRun,
            TargetTypePayrollRun,
            run.Id,
            requestHash,
            actor.UserId,
            actor.OccurredAtUtc);

        // PDPL-compliant redacted audit payload: run totals & counts only (never individual employee salaries).
        AddAuditEvent(
            context,
            actor,
            "PAYROLL_RUN_CALCULATED",
            TargetTypePayrollRun,
            run.Id,
            reason: null,
            before: null,
            after: new
            {
                run.Id,
                run.RunNo,
                Status = PayrollRunStatus.Calculated.ToString(),
                run.FiscalYearId,
                run.AccountingPeriodId,
                run.RuleVersionId,
                run.ActivationId,
                run.EmployeeCount,
                run.TotalGrossSalary,
                run.TotalEmployeeSsc,
                run.TotalEmployerSsc,
                run.TotalIncomeTax,
                run.TotalOtherDeductions,
                run.TotalNetPay
            },
            requestHash);

        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        var detail = await LoadRunDetailAsync(context, actor.CompanyId, run.Id, cancellationToken);
        return detail is null
            ? NotFound<PayrollRunDetailSnapshot>()
            : Success(detail);
    }

    public async Task<PayrollResult<PayrollRunDetailSnapshot>> PostRunAsync(
        PayrollActor actor,
        long payrollRunId,
        PostPayrollRunCommand command,
        long? resolvedWorkflowApprovalId,
        CancellationToken cancellationToken)
    {
        var requestHash = ComputeRequestHash(
            $"{CommandTypePostRun}|{actor.CompanyId}|{payrollRunId}|{Convert.ToBase64String(command.ExpectedRowVersion)}");

        await using var context = _contextFactory();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);

        var existingCommand = await FinancialPostingPersistence.LockCommandExecutionAsync(
            context,
            actor.CompanyId,
            command.CommandId,
            cancellationToken);
        if (existingCommand is not null)
        {
            var replayCheck = ValidateIdempotentReplay<PayrollRunDetailSnapshot>(
                existingCommand,
                CommandTypePostRun,
                requestHash);
            if (replayCheck is not null)
            {
                await transaction.RollbackAsync(cancellationToken);
                return replayCheck;
            }

            var replayRun = await LoadRunDetailAsync(
                context,
                actor.CompanyId,
                existingCommand.TargetEntityId!.Value,
                cancellationToken);
            await transaction.RollbackAsync(cancellationToken);
            return replayRun is null
                ? NotFound<PayrollRunDetailSnapshot>()
                : Success(replayRun);
        }

        var run = await context.PayrollRuns
            .FromSql(
                $"""
                 SELECT *
                 FROM [acct].[PayrollRun] WITH (UPDLOCK, HOLDLOCK)
                 WHERE [CompanyId] = {actor.CompanyId}
                   AND [Id] = {payrollRunId}
                 """)
            .SingleOrDefaultAsync(cancellationToken);
        if (run is null)
        {
            await transaction.RollbackAsync(cancellationToken);
            return NotFound<PayrollRunDetailSnapshot>();
        }

        if (!run.RowVersion.SequenceEqual(command.ExpectedRowVersion))
        {
            await transaction.RollbackAsync(cancellationToken);
            return ConcurrencyConflict<PayrollRunDetailSnapshot>();
        }

        var currentStatus = (PayrollRunStatus)run.Status;
        if (currentStatus is not PayrollRunStatus.Calculated and not PayrollRunStatus.Approved)
        {
            await transaction.RollbackAsync(cancellationToken);
            return Conflict<PayrollRunDetailSnapshot>(
                PayrollIssueCodes.Conflict,
                $"Payroll run '{run.RunNo}' is in status '{currentStatus}' and cannot be posted.");
        }

        var fiscalYear = await context.FiscalYears
            .AsNoTracking()
            .SingleOrDefaultAsync(
                fy => fy.CompanyId == actor.CompanyId && fy.Id == run.FiscalYearId,
                cancellationToken);
        var period = await context.AccountingPeriods
            .FromSql(
                $"""
                 SELECT *
                 FROM [acct].[AccountingPeriod] WITH (UPDLOCK, HOLDLOCK)
                 WHERE [CompanyId] = {actor.CompanyId}
                   AND [Id] = {run.AccountingPeriodId}
                   AND [FiscalYearId] = {run.FiscalYearId}
                 """)
            .SingleOrDefaultAsync(cancellationToken);

        if (fiscalYear is null ||
            period is null ||
            fiscalYear.Status != 0 ||
            fiscalYear.ClosedAtUtc.HasValue ||
            period.Status != (byte)AccountingPeriodStatus.Open)
        {
            await transaction.RollbackAsync(cancellationToken);
            return PeriodLocked<PayrollRunDetailSnapshot>(
                "Cannot post payroll run because the accounting period is locked or closed.");
        }

        var runLines = await context.PayrollRunLines
            .AsNoTracking()
            .Where(l => l.CompanyId == actor.CompanyId && l.PayrollRunId == run.Id)
            .OrderBy(l => l.Id)
            .ToArrayAsync(cancellationToken);

        if (runLines.Length == 0)
        {
            await transaction.RollbackAsync(cancellationToken);
            return ValidationFailed<PayrollRunDetailSnapshot>(
                new PayrollIssue(PayrollIssueCodes.NoActiveEmployees, "Payroll run has no calculated lines to post."));
        }

        var empCodesById = await context.PayrollEmployees
            .AsNoTracking()
            .Where(e => e.CompanyId == actor.CompanyId && runLines.Select(l => l.EmployeeId).Contains(e.Id))
            .ToDictionaryAsync(e => e.Id, e => e.EmployeeCode, cancellationToken);

        var calcResults = runLines
            .Select(l => new PayrollLineCalculationResult(
                EmployeeId: l.EmployeeId,
                EmployeeCode: empCodesById.GetValueOrDefault(l.EmployeeId, l.EmployeeId.ToString(CultureInfo.InvariantCulture)),
                ExpenseAccountId: l.ExpenseAccountId,
                Dimensions: ToDimensionAssignment(l.BranchId, l.DepartmentId, l.CostCenterId, l.ProjectId, l.ProfitCenterId),
                BaseSalary: l.BaseSalary,
                HousingAllowance: l.HousingAllowance,
                TransportAllowance: l.TransportAllowance,
                OtherFixedAllowance: l.OtherFixedAllowance,
                GrossSalary: l.GrossSalary,
                InsurableSalary: l.InsurableSalary,
                EmployeeSscAmount: l.EmployeeSscAmount,
                EmployerSscAmount: l.EmployerSscAmount,
                AnnualizedTaxableIncome: l.AnnualizedTaxableIncome,
                IncomeTaxAmount: l.IncomeTaxAmount,
                OtherDeductionsAmount: l.OtherDeductionsAmount,
                NetPay: l.NetPay))
            .ToArray();

        var accountMap = new PayrollJournalAccountMap(
            run.EmployerSscExpenseAccountId,
            run.NetPayrollPayableAccountId,
            run.SscPayableAccountId,
            run.IncomeTaxPayableAccountId,
            run.OtherDeductionsPayableAccountId);

        JournalLineDefinition[] journalLineDefs;
        try
        {
            journalLineDefs = PayrollRules.BuildBalancedJournalLines(calcResults, accountMap, run.RunNo);
        }
        catch (PayrollDomainException ex)
        {
            await transaction.RollbackAsync(cancellationToken);
            return ValidationFailed<PayrollRunDetailSnapshot>(
                new PayrollIssue(ex.ErrorCode, ex.Message));
        }

        var totals = JournalRules.CalculateTotals(journalLineDefs);
        var occurredUtc = actor.OccurredAtUtc.UtcDateTime;

        await _faultInjector.CheckpointAsync(
            FinancialTransactionCheckpoint.AfterSequenceAllocationBeforeFinancialWrite,
            cancellationToken);

        // 3-step Draft -> Lines -> Posted sequence required by TR_JournalEntryLine_ImmutablePosted.
        var journal = new JournalEntry
        {
            CompanyId = actor.CompanyId,
            JournalNo = run.RunNo,
            JournalType = (byte)JournalType.PayrollRun,
            DocumentDate = run.PayDate,
            PostingDate = run.PayDate,
            FiscalYearId = run.FiscalYearId,
            AccountingPeriodId = run.AccountingPeriodId,
            ReferenceNo = run.RunNo,
            Description = $"Payroll run {run.RunNo} ({run.EmployeeCount} employees)",
            Status = (byte)JournalStatus.Draft,
            TotalDebit = 0m,
            TotalCredit = 0m,
            CreatedByUserId = actor.UserId,
            CreatedAtUtc = occurredUtc,
            PostedByUserId = null,
            PostedAtUtc = null
        };
        context.JournalEntries.Add(journal);
        await context.SaveChangesAsync(cancellationToken);

        var journalLines = journalLineDefs
            .Select(line => new JournalEntryLine
            {
                CompanyId = actor.CompanyId,
                JournalEntryId = journal.Id,
                LineNo = line.LineNo,
                AccountId = line.AccountId,
                PartyId = null,
                BranchId = line.Dimensions?.BranchId,
                DepartmentId = line.Dimensions?.DepartmentId,
                CostCenterId = line.Dimensions?.CostCenterId,
                ProjectId = line.Dimensions?.ProjectId,
                ProfitCenterId = line.Dimensions?.ProfitCenterId,
                SourceVoucherLineId = null,
                Debit = line.Debit,
                Credit = line.Credit,
                Description = line.Description,
                ReferenceNo = line.ReferenceNo,
                CreatedAtUtc = occurredUtc
            })
            .ToArray();
        context.JournalEntryLines.AddRange(journalLines);
        await context.SaveChangesAsync(cancellationToken);

        journal.Status = (byte)JournalStatus.Posted;
        journal.TotalDebit = totals.Debit;
        journal.TotalCredit = totals.Credit;
        journal.PostedByUserId = actor.UserId;
        journal.PostedAtUtc = occurredUtc;

        run.Status = (byte)PayrollRunStatus.Posted;
        run.JournalEntryId = journal.Id;
        run.WorkflowApprovalId = resolvedWorkflowApprovalId;
        run.PostedByUserId = actor.UserId;
        run.PostedAtUtc = actor.OccurredAtUtc;

        AddCommandExecution(
            context,
            actor.CompanyId,
            command.CommandId,
            CommandTypePostRun,
            TargetTypePayrollRun,
            run.Id,
            requestHash,
            actor.UserId,
            actor.OccurredAtUtc);

        // PDPL-compliant redacted audit payload: surrogate IDs, run number, status, and aggregate totals only.
        AddAuditEvent(
            context,
            actor,
            "PAYROLL_RUN_POSTED",
            TargetTypePayrollRun,
            run.Id,
            reason: null,
            before: new
            {
                run.Id,
                run.RunNo,
                Status = currentStatus.ToString()
            },
            after: new
            {
                run.Id,
                run.RunNo,
                Status = PayrollRunStatus.Posted.ToString(),
                JournalEntryId = journal.Id,
                run.WorkflowApprovalId,
                run.EmployeeCount,
                TotalDebit = totals.Debit,
                TotalCredit = totals.Credit
            },
            requestHash);

        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        var detail = await LoadRunDetailAsync(context, actor.CompanyId, run.Id, cancellationToken);
        return detail is null
            ? NotFound<PayrollRunDetailSnapshot>()
            : Success(detail);
    }

    public async Task<PayrollResult<PayrollRunDetailSnapshot>> ReverseRunAsync(
        PayrollActor actor,
        long payrollRunId,
        ReversePayrollRunCommand command,
        CancellationToken cancellationToken)
    {
        var normalizedReason = command.Reason.Trim();
        var requestHash = ComputeRequestHash(
            $"{CommandTypeReverseRun}|{actor.CompanyId}|{payrollRunId}|{command.ReversalPostingDate:yyyy-MM-dd}|{normalizedReason}|{Convert.ToBase64String(command.ExpectedRowVersion)}");

        await using var context = _contextFactory();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);

        var existingCommand = await FinancialPostingPersistence.LockCommandExecutionAsync(
            context,
            actor.CompanyId,
            command.CommandId,
            cancellationToken);
        if (existingCommand is not null)
        {
            var replayCheck = ValidateIdempotentReplay<PayrollRunDetailSnapshot>(
                existingCommand,
                CommandTypeReverseRun,
                requestHash);
            if (replayCheck is not null)
            {
                await transaction.RollbackAsync(cancellationToken);
                return replayCheck;
            }

            var replayRun = await LoadRunDetailAsync(
                context,
                actor.CompanyId,
                existingCommand.TargetEntityId!.Value,
                cancellationToken);
            await transaction.RollbackAsync(cancellationToken);
            return replayRun is null
                ? NotFound<PayrollRunDetailSnapshot>()
                : Success(replayRun);
        }

        var run = await context.PayrollRuns
            .FromSql(
                $"""
                 SELECT *
                 FROM [acct].[PayrollRun] WITH (UPDLOCK, HOLDLOCK)
                 WHERE [CompanyId] = {actor.CompanyId}
                   AND [Id] = {payrollRunId}
                 """)
            .SingleOrDefaultAsync(cancellationToken);
        if (run is null)
        {
            await transaction.RollbackAsync(cancellationToken);
            return NotFound<PayrollRunDetailSnapshot>();
        }

        if (!run.RowVersion.SequenceEqual(command.ExpectedRowVersion))
        {
            await transaction.RollbackAsync(cancellationToken);
            return ConcurrencyConflict<PayrollRunDetailSnapshot>();
        }

        if (run.Status != (byte)PayrollRunStatus.Posted ||
            !run.JournalEntryId.HasValue ||
            run.ReversalJournalEntryId.HasValue)
        {
            await transaction.RollbackAsync(cancellationToken);
            return Conflict<PayrollRunDetailSnapshot>(
                PayrollIssueCodes.Conflict,
                $"Payroll run '{run.RunNo}' cannot be reversed from status '{(PayrollRunStatus)run.Status}'.");
        }

        var reversalPeriod = await context.AccountingPeriods
            .AsNoTracking()
            .Where(p =>
                p.CompanyId == actor.CompanyId &&
                p.StartDate <= command.ReversalPostingDate &&
                p.EndDate >= command.ReversalPostingDate)
            .SingleOrDefaultAsync(cancellationToken);
        if (reversalPeriod is null)
        {
            await transaction.RollbackAsync(cancellationToken);
            return ValidationFailed<PayrollRunDetailSnapshot>(
                new PayrollIssue(PayrollIssueCodes.ValidationFailed, "No accounting period covers the requested reversal posting date."));
        }

        var reversalResult = await FinancialReversalPersistence.CreateAsync(
            context: context,
            companyId: actor.CompanyId,
            journalId: run.JournalEntryId.Value,
            userId: actor.UserId,
            occurredAtUtc: actor.OccurredAtUtc.UtcDateTime,
            postingDate: command.ReversalPostingDate,
            fiscalYearId: reversalPeriod.FiscalYearId,
            accountingPeriodId: reversalPeriod.Id,
            reason: normalizedReason,
            faultInjector: _faultInjector,
            rejectVoucherLinkedSource: true,
            rejectFxRevaluationLinkedSource: true,
            requiredSourceType: JournalType.PayrollRun,
            requiredSourceJournalNo: run.RunNo,
            requiredSourceAmount: null,
            rejectPayrollLinkedSource: false,
            cancellationToken: cancellationToken);

        if (reversalResult.Status != FinancialReversalPersistenceStatus.Success ||
            reversalResult.Write is null)
        {
            await transaction.RollbackAsync(cancellationToken);
            var issue = reversalResult.Issue is not null
                ? new PayrollIssue(reversalResult.Issue.Code, reversalResult.Issue.Message)
                : new PayrollIssue(PayrollIssueCodes.Conflict, "Failed to reverse payroll journal entry.");

            return reversalResult.Status switch
            {
                FinancialReversalPersistenceStatus.PeriodLocked =>
                    new PayrollResult<PayrollRunDetailSnapshot>(PayrollOperationStatus.PeriodLocked, null, [issue]),
                FinancialReversalPersistenceStatus.NotFound =>
                    new PayrollResult<PayrollRunDetailSnapshot>(PayrollOperationStatus.NotFound, null, [issue]),
                FinancialReversalPersistenceStatus.ValidationFailed =>
                    new PayrollResult<PayrollRunDetailSnapshot>(PayrollOperationStatus.ValidationFailed, null, [issue]),
                _ =>
                    new PayrollResult<PayrollRunDetailSnapshot>(PayrollOperationStatus.Conflict, null, [issue])
            };
        }

        run.Status = (byte)PayrollRunStatus.Reversed;
        run.ReversalJournalEntryId = reversalResult.Write.ReversalJournal.Id;
        run.ReversalReason = normalizedReason;
        run.ReversedByUserId = actor.UserId;
        run.ReversedAtUtc = actor.OccurredAtUtc;

        AddCommandExecution(
            context,
            actor.CompanyId,
            command.CommandId,
            CommandTypeReverseRun,
            TargetTypePayrollRun,
            run.Id,
            requestHash,
            actor.UserId,
            actor.OccurredAtUtc);

        AddAuditEvent(
            context,
            actor,
            "PAYROLL_RUN_REVERSED",
            TargetTypePayrollRun,
            run.Id,
            reason: normalizedReason,
            before: new
            {
                run.Id,
                run.RunNo,
                Status = PayrollRunStatus.Posted.ToString(),
                run.JournalEntryId
            },
            after: new
            {
                run.Id,
                run.RunNo,
                Status = PayrollRunStatus.Reversed.ToString(),
                run.JournalEntryId,
                run.ReversalJournalEntryId
            },
            requestHash);

        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        var detail = await LoadRunDetailAsync(context, actor.CompanyId, run.Id, cancellationToken);
        return detail is null
            ? NotFound<PayrollRunDetailSnapshot>()
            : Success(detail);
    }

    public async Task<PayrollResult<PayrollLiabilityReconciliationSnapshot>> GetLiabilityReconciliationAsync(
        long companyId,
        long payrollRunId,
        CancellationToken cancellationToken)
    {
        await using var context = _contextFactory();
        var run = await context.PayrollRuns
            .AsNoTracking()
            .SingleOrDefaultAsync(
                r => r.CompanyId == companyId && r.Id == payrollRunId,
                cancellationToken);
        if (run is null)
        {
            return NotFound<PayrollLiabilityReconciliationSnapshot>();
        }

        var liabilityBucketsSpec = new (string Name, long AccountId, decimal Amount)[]
        {
            ("NetPayrollPayable", run.NetPayrollPayableAccountId, PayrollRules.RoundCurrency(run.TotalNetPay)),
            ("SscPayable", run.SscPayableAccountId, PayrollRules.RoundCurrency(run.TotalEmployeeSsc + run.TotalEmployerSsc)),
            ("IncomeTaxPayable", run.IncomeTaxPayableAccountId, PayrollRules.RoundCurrency(run.TotalIncomeTax)),
            ("OtherDeductionsPayable", run.OtherDeductionsPayableAccountId, PayrollRules.RoundCurrency(run.TotalOtherDeductions))
        };

        var glCreditsByAccount = new Dictionary<long, decimal>();
        if (run.JournalEntryId.HasValue)
        {
            var liabilityAccountIds = liabilityBucketsSpec.Select(b => b.AccountId).Distinct().ToArray();
            var glLines = await context.JournalEntryLines
                .AsNoTracking()
                .Where(l =>
                    l.CompanyId == companyId &&
                    l.JournalEntryId == run.JournalEntryId.Value &&
                    liabilityAccountIds.Contains(l.AccountId))
                .ToArrayAsync(cancellationToken);

            foreach (var group in glLines.GroupBy(l => l.AccountId))
            {
                glCreditsByAccount[group.Key] = PayrollRules.RoundCurrency(group.Sum(l => l.Credit - l.Debit));
            }
        }

        // Group subledger totals by account in case two buckets share a payable account, while also reporting each bucket.
        var remainingGlByAccount = new Dictionary<long, decimal>(glCreditsByAccount);
        var buckets = new List<PayrollLiabilityBucketSnapshot>(liabilityBucketsSpec.Length);

        foreach (var spec in liabilityBucketsSpec)
        {
            var availableGl = remainingGlByAccount.GetValueOrDefault(spec.AccountId, 0m);
            var matchedGl = spec.Amount > 0m ? Math.Min(spec.Amount, availableGl) : 0m;
            if (remainingGlByAccount.ContainsKey(spec.AccountId))
            {
                remainingGlByAccount[spec.AccountId] = PayrollRules.RoundCurrency(availableGl - matchedGl);
            }

            var diff = PayrollRules.RoundCurrency(spec.Amount - matchedGl);
            buckets.Add(new PayrollLiabilityBucketSnapshot(
                spec.Name,
                spec.AccountId,
                spec.Amount,
                matchedGl,
                diff));
        }

        var totalSubledger = PayrollRules.RoundCurrency(liabilityBucketsSpec.Sum(b => b.Amount));
        var totalPostedGl = PayrollRules.RoundCurrency(glCreditsByAccount.Values.Sum());
        var totalDiff = PayrollRules.RoundCurrency(totalSubledger - totalPostedGl);
        var isReconciled = run.JournalEntryId.HasValue &&
            totalDiff == 0m &&
            buckets.All(b => b.Difference == 0m);

        var snapshot = new PayrollLiabilityReconciliationSnapshot(
            PayrollRunId: run.Id,
            RunNo: run.RunNo,
            Status: (PayrollRunStatus)run.Status,
            JournalEntryId: run.JournalEntryId,
            TotalSubledgerLiability: totalSubledger,
            TotalPostedGlCredit: totalPostedGl,
            TotalDifference: totalDiff,
            IsReconciled: isReconciled,
            Buckets: buckets);

        return Success(snapshot);
    }

    public async Task<PayrollPayslipSnapshot?> GetPayslipAsync(
        long companyId,
        long payrollRunId,
        long employeeId,
        CancellationToken cancellationToken)
    {
        await using var context = _contextFactory();

        var data = await (
            from run in context.PayrollRuns.AsNoTracking()
            join line in context.PayrollRunLines.AsNoTracking()
                on new { run.CompanyId, PayrollRunId = run.Id }
                equals new { line.CompanyId, line.PayrollRunId }
            join emp in context.PayrollEmployees.AsNoTracking()
                on new { line.CompanyId, Id = line.EmployeeId }
                equals new { emp.CompanyId, emp.Id }
            where
                run.CompanyId == companyId &&
                run.Id == payrollRunId &&
                line.EmployeeId == employeeId
            select new { run, line, emp })
            .SingleOrDefaultAsync(cancellationToken);

        if (data is null)
        {
            return null;
        }

        return new PayrollPayslipSnapshot(
            PayrollRunId: data.run.Id,
            RunNo: data.run.RunNo,
            PayDate: data.run.PayDate,
            CurrencyCode: data.run.CurrencyCode,
            RunStatus: (PayrollRunStatus)data.run.Status,
            EmployeeId: data.emp.Id,
            EmployeeCode: data.emp.EmployeeCode,
            EmployeeFullNameEn: data.emp.FullNameEn,
            EmployeeFullNameAr: data.emp.FullNameAr,
            NationalIdMasked: data.emp.NationalIdMasked,
            IbanMasked: data.emp.IbanMasked,
            BankName: data.emp.BankName,
            BaseSalary: data.line.BaseSalary,
            HousingAllowance: data.line.HousingAllowance,
            TransportAllowance: data.line.TransportAllowance,
            OtherFixedAllowance: data.line.OtherFixedAllowance,
            GrossSalary: data.line.GrossSalary,
            InsurableSalary: data.line.InsurableSalary,
            EmployeeSscAmount: data.line.EmployeeSscAmount,
            EmployerSscAmount: data.line.EmployerSscAmount,
            AnnualizedTaxableIncome: data.line.AnnualizedTaxableIncome,
            IncomeTaxAmount: data.line.IncomeTaxAmount,
            OtherDeductionsAmount: data.line.OtherDeductionsAmount,
            NetPay: data.line.NetPay);
    }

    private static async Task<PayrollRunDetailSnapshot?> LoadRunDetailAsync(
        LedgerFlowDbContext context,
        long companyId,
        long payrollRunId,
        CancellationToken cancellationToken)
    {
        var run = await context.PayrollRuns
            .AsNoTracking()
            .SingleOrDefaultAsync(
                r => r.CompanyId == companyId && r.Id == payrollRunId,
                cancellationToken);
        if (run is null)
        {
            return null;
        }

        var lines = await (
            from line in context.PayrollRunLines.AsNoTracking()
            join emp in context.PayrollEmployees.AsNoTracking()
                on new { line.CompanyId, Id = line.EmployeeId }
                equals new { emp.CompanyId, emp.Id }
            where line.CompanyId == companyId && line.PayrollRunId == run.Id
            orderby emp.EmployeeCode, line.Id
            select new PayrollRunLineSnapshot(
                line.Id,
                line.PayrollRunId,
                line.EmployeeId,
                emp.EmployeeCode,
                emp.FullNameEn,
                emp.FullNameAr,
                line.ExpenseAccountId,
                ToDimensionAssignment(line.BranchId, line.DepartmentId, line.CostCenterId, line.ProjectId, line.ProfitCenterId),
                line.BaseSalary,
                line.HousingAllowance,
                line.TransportAllowance,
                line.OtherFixedAllowance,
                line.GrossSalary,
                line.InsurableSalary,
                line.EmployeeSscAmount,
                line.EmployerSscAmount,
                line.AnnualizedTaxableIncome,
                line.IncomeTaxAmount,
                line.OtherDeductionsAmount,
                line.NetPay))
            .ToArrayAsync(cancellationToken);

        return new PayrollRunDetailSnapshot(MapRunSummary(run), lines);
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
