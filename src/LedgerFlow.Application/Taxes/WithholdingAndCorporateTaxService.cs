using LedgerFlow.Application.Security;
using LedgerFlow.Domain.Entities;
using LedgerFlow.Domain.Taxes;

namespace LedgerFlow.Application.Taxes;

public sealed class WithholdingAndCorporateTaxDomainException(
    string errorCode,
    string message) : Exception(message)
{
    public string ErrorCode { get; } = errorCode;
}

public sealed record WithholdingAndCorporateTaxActor(
    long UserId,
    long CompanyId,
    IReadOnlySet<string> Permissions,
    string? ClientMachine = null);

public sealed record CreateWithholdingTaxRuleCommand(
    string Code,
    string NameEn,
    string NameAr,
    decimal RatePercent,
    DateOnly EffectiveFrom,
    DateOnly? EffectiveTo,
    string AuthorityReference,
    long TaxLiabilityAccountId);

public sealed record PostWithholdingTaxTransactionCommand(
    Guid CommandId,
    long WithholdingTaxRuleId,
    long SupplierPartyId,
    long? SupplierDocumentId,
    DateOnly TransactionDate,
    decimal GrossAmount,
    long ExpenseOrPayableAccountId,
    string? Notes);

public sealed record ReverseWithholdingTaxTransactionCommand(
    long TransactionId,
    Guid CommandId,
    DateOnly ReversalDate,
    string Reason);

public sealed record MarkWithholdingTaxRemittedCommand(
    long TransactionId,
    string RemittanceReference,
    DateTimeOffset? RemittedAtUtc = null);

public sealed record CreateCorporateTaxRuleCommand(
    string Code,
    string SectorName,
    decimal TaxRatePercent,
    decimal NationalContributionRatePercent,
    int LossCarryforwardLimitYears,
    DateOnly EffectiveFrom,
    DateOnly? EffectiveTo,
    string AuthorityReference,
    long TaxExpenseAccountId,
    long TaxPayableAccountId);

public sealed record CreateAndPostCorporateTaxProvisionCommand(
    Guid CommandId,
    long FiscalYearId,
    long CorporateTaxRuleId,
    DateOnly AssessmentDate,
    decimal AccountingProfitBeforeTax,
    decimal NonDeductibleExpenses,
    decimal TaxExemptIncome,
    decimal PriorLossCarryforwardApplied,
    decimal AdvanceTaxPayments,
    decimal WithholdingTaxCredits,
    string? Notes);

public sealed record MarkCorporateTaxProvisionFiledCommand(
    long ProvisionId,
    string FilingReference,
    DateTimeOffset? FiledAtUtc = null);

public sealed record ReverseCorporateTaxProvisionCommand(
    long ProvisionId,
    Guid CommandId,
    DateOnly ReversalDate,
    string Reason);

public sealed record WithholdingTaxRuleSummary(
    long Id,
    long CompanyId,
    string Code,
    string NameEn,
    string NameAr,
    decimal RatePercent,
    DateOnly EffectiveFrom,
    DateOnly? EffectiveTo,
    string AuthorityReference,
    long TaxLiabilityAccountId,
    bool IsActive,
    long CreatedByUserId,
    DateTimeOffset CreatedAtUtc,
    long? UpdatedByUserId,
    DateTimeOffset? UpdatedAtUtc,
    string RowVersion);

public sealed record WithholdingTaxTransactionSummary(
    long Id,
    long CompanyId,
    string TransactionNo,
    long WithholdingTaxRuleId,
    long SupplierPartyId,
    long? SupplierDocumentId,
    DateOnly TransactionDate,
    decimal GrossAmount,
    decimal RatePercent,
    decimal WithheldAmount,
    decimal NetPayableAmount,
    long ExpenseOrPayableAccountId,
    long TaxLiabilityAccountId,
    long JournalEntryId,
    WithholdingTaxTransactionStatus Status,
    long? ReversalJournalEntryId,
    string? RemittanceReference,
    DateTimeOffset? RemittedAtUtc,
    Guid CommandId,
    string? Notes,
    long CreatedByUserId,
    DateTimeOffset CreatedAtUtc,
    long? ReversedByUserId,
    DateTimeOffset? ReversedAtUtc,
    string RowVersion);

public sealed record CorporateTaxRuleSummary(
    long Id,
    long CompanyId,
    string Code,
    string SectorName,
    decimal TaxRatePercent,
    decimal NationalContributionRatePercent,
    int LossCarryforwardLimitYears,
    DateOnly EffectiveFrom,
    DateOnly? EffectiveTo,
    string AuthorityReference,
    long TaxExpenseAccountId,
    long TaxPayableAccountId,
    bool IsActive,
    long CreatedByUserId,
    DateTimeOffset CreatedAtUtc,
    long? UpdatedByUserId,
    DateTimeOffset? UpdatedAtUtc,
    string RowVersion);

public sealed record CorporateTaxProvisionSummary(
    long Id,
    long CompanyId,
    string ProvisionNo,
    long FiscalYearId,
    long CorporateTaxRuleId,
    DateOnly AssessmentDate,
    decimal AccountingProfitBeforeTax,
    decimal NonDeductibleExpenses,
    decimal TaxExemptIncome,
    decimal PriorLossCarryforwardApplied,
    decimal TaxableIncome,
    decimal CorporateTaxAmount,
    decimal NationalContributionAmount,
    decimal TotalTaxProvision,
    decimal AdvanceTaxPayments,
    decimal WithholdingTaxCredits,
    decimal NetTaxPayable,
    long? JournalEntryId,
    long? ReversalJournalEntryId,
    CorporateTaxProvisionStatus Status,
    string? FilingReference,
    DateTimeOffset? FiledAtUtc,
    Guid CommandId,
    string? Notes,
    long CreatedByUserId,
    DateTimeOffset CreatedAtUtc,
    long? PostedByUserId,
    DateTimeOffset? PostedAtUtc,
    long? ReversedByUserId,
    DateTimeOffset? ReversedAtUtc,
    string RowVersion);

public sealed record CreateWithholdingTaxRuleStoreRequest(
    long CompanyId,
    string Code,
    string NameEn,
    string NameAr,
    decimal RatePercent,
    DateOnly EffectiveFrom,
    DateOnly? EffectiveTo,
    string AuthorityReference,
    long TaxLiabilityAccountId,
    long UserId,
    DateTimeOffset OccurredAtUtc,
    string? ClientMachine);

public sealed record PostWithholdingTaxTransactionStoreRequest(
    long CompanyId,
    Guid CommandId,
    long WithholdingTaxRuleId,
    long SupplierPartyId,
    long? SupplierDocumentId,
    DateOnly TransactionDate,
    decimal GrossAmount,
    long ExpenseOrPayableAccountId,
    string? Notes,
    long UserId,
    DateTimeOffset OccurredAtUtc,
    string? ClientMachine);

public sealed record ReverseWithholdingTaxTransactionStoreRequest(
    long CompanyId,
    long TransactionId,
    Guid CommandId,
    DateOnly ReversalDate,
    string Reason,
    long UserId,
    DateTimeOffset OccurredAtUtc,
    string? ClientMachine);

public sealed record MarkWithholdingTaxRemittedStoreRequest(
    long CompanyId,
    long TransactionId,
    string RemittanceReference,
    DateTimeOffset RemittedAtUtc,
    long UserId,
    DateTimeOffset OccurredAtUtc,
    string? ClientMachine);

public sealed record CreateCorporateTaxRuleStoreRequest(
    long CompanyId,
    string Code,
    string SectorName,
    decimal TaxRatePercent,
    decimal NationalContributionRatePercent,
    int LossCarryforwardLimitYears,
    DateOnly EffectiveFrom,
    DateOnly? EffectiveTo,
    string AuthorityReference,
    long TaxExpenseAccountId,
    long TaxPayableAccountId,
    long UserId,
    DateTimeOffset OccurredAtUtc,
    string? ClientMachine);

public sealed record CreateAndPostCorporateTaxProvisionStoreRequest(
    long CompanyId,
    Guid CommandId,
    long FiscalYearId,
    long CorporateTaxRuleId,
    DateOnly AssessmentDate,
    decimal AccountingProfitBeforeTax,
    decimal NonDeductibleExpenses,
    decimal TaxExemptIncome,
    decimal PriorLossCarryforwardApplied,
    decimal AdvanceTaxPayments,
    decimal WithholdingTaxCredits,
    string? Notes,
    long UserId,
    DateTimeOffset OccurredAtUtc,
    string? ClientMachine);

public sealed record MarkCorporateTaxProvisionFiledStoreRequest(
    long CompanyId,
    long ProvisionId,
    string FilingReference,
    DateTimeOffset FiledAtUtc,
    long UserId,
    DateTimeOffset OccurredAtUtc,
    string? ClientMachine);

public sealed record ReverseCorporateTaxProvisionStoreRequest(
    long CompanyId,
    long ProvisionId,
    Guid CommandId,
    DateOnly ReversalDate,
    string Reason,
    long UserId,
    DateTimeOffset OccurredAtUtc,
    string? ClientMachine);

public interface IWithholdingAndCorporateTaxStore
{
    Task<IReadOnlyList<WithholdingTaxRule>> ListWithholdingRulesAsync(
        long companyId,
        bool? activeOnly,
        CancellationToken cancellationToken);

    Task<WithholdingTaxRule> CreateWithholdingRuleAsync(
        CreateWithholdingTaxRuleStoreRequest request,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<WithholdingTaxTransaction>> ListWithholdingTransactionsAsync(
        long companyId,
        long? supplierPartyId,
        CancellationToken cancellationToken);

    Task<WithholdingTaxTransaction> PostWithholdingTransactionAsync(
        PostWithholdingTaxTransactionStoreRequest request,
        CancellationToken cancellationToken);

    Task<WithholdingTaxTransaction> ReverseWithholdingTransactionAsync(
        ReverseWithholdingTaxTransactionStoreRequest request,
        CancellationToken cancellationToken);

    Task<WithholdingTaxTransaction> MarkWithholdingRemittedAsync(
        MarkWithholdingTaxRemittedStoreRequest request,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<CorporateTaxRule>> ListCorporateTaxRulesAsync(
        long companyId,
        bool? activeOnly,
        CancellationToken cancellationToken);

    Task<CorporateTaxRule> CreateCorporateTaxRuleAsync(
        CreateCorporateTaxRuleStoreRequest request,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<CorporateTaxProvision>> ListCorporateTaxProvisionsAsync(
        long companyId,
        long? fiscalYearId,
        CancellationToken cancellationToken);

    Task<CorporateTaxProvision> CreateAndPostCorporateTaxProvisionAsync(
        CreateAndPostCorporateTaxProvisionStoreRequest request,
        CancellationToken cancellationToken);

    Task<CorporateTaxProvision> MarkCorporateTaxFiledAsync(
        MarkCorporateTaxProvisionFiledStoreRequest request,
        CancellationToken cancellationToken);

    Task<CorporateTaxProvision> ReverseCorporateTaxProvisionAsync(
        ReverseCorporateTaxProvisionStoreRequest request,
        CancellationToken cancellationToken);
}

public interface IWithholdingAndCorporateTaxService
{
    Task<IReadOnlyList<WithholdingTaxRuleSummary>> ListWithholdingRulesAsync(
        WithholdingAndCorporateTaxActor actor,
        bool? activeOnly,
        CancellationToken cancellationToken);

    Task<WithholdingTaxRuleSummary> CreateWithholdingRuleAsync(
        WithholdingAndCorporateTaxActor actor,
        CreateWithholdingTaxRuleCommand command,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<WithholdingTaxTransactionSummary>> ListWithholdingTransactionsAsync(
        WithholdingAndCorporateTaxActor actor,
        long? supplierPartyId,
        CancellationToken cancellationToken);

    Task<WithholdingTaxTransactionSummary> PostWithholdingTransactionAsync(
        WithholdingAndCorporateTaxActor actor,
        PostWithholdingTaxTransactionCommand command,
        CancellationToken cancellationToken);

    Task<WithholdingTaxTransactionSummary> ReverseWithholdingTransactionAsync(
        WithholdingAndCorporateTaxActor actor,
        ReverseWithholdingTaxTransactionCommand command,
        CancellationToken cancellationToken);

    Task<WithholdingTaxTransactionSummary> MarkWithholdingRemittedAsync(
        WithholdingAndCorporateTaxActor actor,
        MarkWithholdingTaxRemittedCommand command,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<CorporateTaxRuleSummary>> ListCorporateTaxRulesAsync(
        WithholdingAndCorporateTaxActor actor,
        bool? activeOnly,
        CancellationToken cancellationToken);

    Task<CorporateTaxRuleSummary> CreateCorporateTaxRuleAsync(
        WithholdingAndCorporateTaxActor actor,
        CreateCorporateTaxRuleCommand command,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<CorporateTaxProvisionSummary>> ListCorporateTaxProvisionsAsync(
        WithholdingAndCorporateTaxActor actor,
        long? fiscalYearId,
        CancellationToken cancellationToken);

    Task<CorporateTaxProvisionSummary> CreateAndPostCorporateTaxProvisionAsync(
        WithholdingAndCorporateTaxActor actor,
        CreateAndPostCorporateTaxProvisionCommand command,
        CancellationToken cancellationToken);

    Task<CorporateTaxProvisionSummary> MarkCorporateTaxFiledAsync(
        WithholdingAndCorporateTaxActor actor,
        MarkCorporateTaxProvisionFiledCommand command,
        CancellationToken cancellationToken);

    Task<CorporateTaxProvisionSummary> ReverseCorporateTaxProvisionAsync(
        WithholdingAndCorporateTaxActor actor,
        ReverseCorporateTaxProvisionCommand command,
        CancellationToken cancellationToken);
}

public sealed class WithholdingAndCorporateTaxService(
    IWithholdingAndCorporateTaxStore store,
    TimeProvider? timeProvider = null) : IWithholdingAndCorporateTaxService
{
    public const string PermissionDeniedErrorCode = "TAX_DIRECT_PERMISSION_DENIED";
    public const string ValidationFailedErrorCode = "TAX_DIRECT_VALIDATION_FAILED";
    public const string CompanyNotFoundErrorCode = "TAX_DIRECT_COMPANY_NOT_FOUND";
    public const string AccountNotFoundErrorCode = "TAX_DIRECT_ACCOUNT_NOT_FOUND";
    public const string AccountInvalidErrorCode = "TAX_DIRECT_ACCOUNT_INVALID";
    public const string DuplicateAccountErrorCode = "TAX_DIRECT_DUPLICATE_ACCOUNT";
    public const string DuplicateRuleErrorCode = "TAX_DIRECT_DUPLICATE_RULE";
    public const string WithholdingRuleNotFoundErrorCode = "TAX_WHT_RULE_NOT_FOUND";
    public const string WithholdingRuleInactiveErrorCode = "TAX_WHT_RULE_INACTIVE";
    public const string WithholdingRuleNotEffectiveErrorCode = "TAX_WHT_RULE_NOT_EFFECTIVE";
    public const string WithholdingTransactionNotFoundErrorCode = "TAX_WHT_TRANSACTION_NOT_FOUND";
    public const string WithholdingTransactionInvalidStateErrorCode = "TAX_WHT_TRANSACTION_INVALID_STATE";
    public const string SupplierNotFoundErrorCode = "TAX_WHT_SUPPLIER_NOT_FOUND";
    public const string SupplierDocumentNotFoundErrorCode = "TAX_WHT_SUPPLIER_DOCUMENT_NOT_FOUND";
    public const string CorporateTaxRuleNotFoundErrorCode = "TAX_CIT_RULE_NOT_FOUND";
    public const string CorporateTaxRuleInactiveErrorCode = "TAX_CIT_RULE_INACTIVE";
    public const string CorporateTaxRuleNotEffectiveErrorCode = "TAX_CIT_RULE_NOT_EFFECTIVE";
    public const string CorporateTaxProvisionNotFoundErrorCode = "TAX_CIT_PROVISION_NOT_FOUND";
    public const string CorporateTaxProvisionInvalidStateErrorCode = "TAX_CIT_PROVISION_INVALID_STATE";
    public const string CorporateTaxProvisionDuplicateFiscalYearErrorCode = "TAX_CIT_PROVISION_DUPLICATE_FISCAL_YEAR";
    public const string FiscalYearNotFoundErrorCode = "TAX_CIT_FISCAL_YEAR_NOT_FOUND";
    public const string TaxActivationRequiredErrorCode = "TAX_ACTIVATION_REQUIRED";
    public const string PeriodLockedErrorCode = "TAX_DIRECT_PERIOD_LOCKED";
    public const string IdempotencyConflictErrorCode = "TAX_DIRECT_IDEMPOTENCY_CONFLICT";

    private const int MaxCodeLength = 64;
    private const int MaxNameLength = 200;
    private const int MaxReferenceLength = 120;
    private const int MaxNotesLength = 1000;
    private const int MaxReasonLength = 500;

    private readonly IWithholdingAndCorporateTaxStore _store = store ?? throw new ArgumentNullException(nameof(store));
    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;

    public async Task<IReadOnlyList<WithholdingTaxRuleSummary>> ListWithholdingRulesAsync(
        WithholdingAndCorporateTaxActor actor,
        bool? activeOnly,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        RequirePermission(actor, PermissionKeys.TaxReportsView);

        var rules = await _store.ListWithholdingRulesAsync(actor.CompanyId, activeOnly, cancellationToken);
        return rules.Select(ToSummary).ToArray();
    }

    public async Task<WithholdingTaxRuleSummary> CreateWithholdingRuleAsync(
        WithholdingAndCorporateTaxActor actor,
        CreateWithholdingTaxRuleCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);
        RequirePermission(actor, PermissionKeys.TaxPeriodsManage);

        var code = (command.Code ?? string.Empty).Trim();
        var nameEn = (command.NameEn ?? string.Empty).Trim();
        var nameAr = (command.NameAr ?? string.Empty).Trim();
        var authorityReference = (command.AuthorityReference ?? string.Empty).Trim();

        var validationErrors = WithholdingAndCorporateTaxEngine.ValidateWithholdingRule(
            new WithholdingTaxRuleInput(
                code,
                nameEn,
                nameAr,
                command.RatePercent,
                command.EffectiveFrom,
                command.EffectiveTo,
                authorityReference));
        if (validationErrors.Count > 0)
        {
            throw new WithholdingAndCorporateTaxDomainException(
                ValidationFailedErrorCode,
                string.Join(" ", validationErrors));
        }

        ValidateLength(code, MaxCodeLength, "Withholding tax rule code");
        ValidateLength(nameEn, MaxNameLength, "Withholding tax rule English name");
        ValidateLength(nameAr, MaxNameLength, "Withholding tax rule Arabic name");
        ValidateLength(authorityReference, MaxNameLength, "Withholding tax authority reference");
        if (command.TaxLiabilityAccountId <= 0)
        {
            throw new WithholdingAndCorporateTaxDomainException(
                ValidationFailedErrorCode,
                "Tax liability account ID must be greater than zero.");
        }

        var created = await _store.CreateWithholdingRuleAsync(
            new CreateWithholdingTaxRuleStoreRequest(
                actor.CompanyId,
                code,
                nameEn,
                nameAr,
                command.RatePercent,
                command.EffectiveFrom,
                command.EffectiveTo,
                authorityReference,
                command.TaxLiabilityAccountId,
                actor.UserId,
                _timeProvider.GetUtcNow(),
                actor.ClientMachine),
            cancellationToken);

        return ToSummary(created);
    }

    public async Task<IReadOnlyList<WithholdingTaxTransactionSummary>> ListWithholdingTransactionsAsync(
        WithholdingAndCorporateTaxActor actor,
        long? supplierPartyId,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        RequirePermission(actor, PermissionKeys.TaxReportsView);

        var transactions = await _store.ListWithholdingTransactionsAsync(
            actor.CompanyId,
            supplierPartyId,
            cancellationToken);
        return transactions.Select(ToSummary).ToArray();
    }

    public async Task<WithholdingTaxTransactionSummary> PostWithholdingTransactionAsync(
        WithholdingAndCorporateTaxActor actor,
        PostWithholdingTaxTransactionCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);
        RequirePermission(actor, PermissionKeys.TaxDocumentsPost);

        if (command.CommandId == Guid.Empty)
        {
            throw new WithholdingAndCorporateTaxDomainException(
                ValidationFailedErrorCode,
                "CommandId is required.");
        }

        if (command.WithholdingTaxRuleId <= 0)
        {
            throw new WithholdingAndCorporateTaxDomainException(
                ValidationFailedErrorCode,
                "WithholdingTaxRuleId must be greater than zero.");
        }

        if (command.SupplierPartyId <= 0)
        {
            throw new WithholdingAndCorporateTaxDomainException(
                ValidationFailedErrorCode,
                "SupplierPartyId must be greater than zero.");
        }

        if (command.SupplierDocumentId is <= 0)
        {
            throw new WithholdingAndCorporateTaxDomainException(
                ValidationFailedErrorCode,
                "SupplierDocumentId must be greater than zero when specified.");
        }

        if (command.TransactionDate == default)
        {
            throw new WithholdingAndCorporateTaxDomainException(
                ValidationFailedErrorCode,
                "TransactionDate is required.");
        }

        if (command.GrossAmount <= 0m)
        {
            throw new WithholdingAndCorporateTaxDomainException(
                ValidationFailedErrorCode,
                "GrossAmount must be greater than zero.");
        }

        if (command.ExpenseOrPayableAccountId <= 0)
        {
            throw new WithholdingAndCorporateTaxDomainException(
                ValidationFailedErrorCode,
                "ExpenseOrPayableAccountId must be greater than zero.");
        }

        var notes = NormalizeOptionalText(command.Notes, MaxNotesLength, "Notes");

        var posted = await _store.PostWithholdingTransactionAsync(
            new PostWithholdingTaxTransactionStoreRequest(
                actor.CompanyId,
                command.CommandId,
                command.WithholdingTaxRuleId,
                command.SupplierPartyId,
                command.SupplierDocumentId,
                command.TransactionDate,
                command.GrossAmount,
                command.ExpenseOrPayableAccountId,
                notes,
                actor.UserId,
                _timeProvider.GetUtcNow(),
                actor.ClientMachine),
            cancellationToken);

        return ToSummary(posted);
    }

    public async Task<WithholdingTaxTransactionSummary> ReverseWithholdingTransactionAsync(
        WithholdingAndCorporateTaxActor actor,
        ReverseWithholdingTaxTransactionCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);
        RequirePermission(actor, PermissionKeys.TaxDocumentsReverse);

        if (command.TransactionId <= 0)
        {
            throw new WithholdingAndCorporateTaxDomainException(
                ValidationFailedErrorCode,
                "TransactionId must be greater than zero.");
        }

        if (command.CommandId == Guid.Empty)
        {
            throw new WithholdingAndCorporateTaxDomainException(
                ValidationFailedErrorCode,
                "CommandId is required.");
        }

        if (command.ReversalDate == default)
        {
            throw new WithholdingAndCorporateTaxDomainException(
                ValidationFailedErrorCode,
                "ReversalDate is required.");
        }

        var reason = (command.Reason ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(reason))
        {
            throw new WithholdingAndCorporateTaxDomainException(
                ValidationFailedErrorCode,
                "Reversal reason is required.");
        }

        ValidateLength(reason, MaxReasonLength, "Reversal reason");

        var reversed = await _store.ReverseWithholdingTransactionAsync(
            new ReverseWithholdingTaxTransactionStoreRequest(
                actor.CompanyId,
                command.TransactionId,
                command.CommandId,
                command.ReversalDate,
                reason,
                actor.UserId,
                _timeProvider.GetUtcNow(),
                actor.ClientMachine),
            cancellationToken);

        return ToSummary(reversed);
    }

    public async Task<WithholdingTaxTransactionSummary> MarkWithholdingRemittedAsync(
        WithholdingAndCorporateTaxActor actor,
        MarkWithholdingTaxRemittedCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);
        RequirePermission(actor, PermissionKeys.TaxPeriodsManage);

        if (command.TransactionId <= 0)
        {
            throw new WithholdingAndCorporateTaxDomainException(
                ValidationFailedErrorCode,
                "TransactionId must be greater than zero.");
        }

        var remittanceReference = (command.RemittanceReference ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(remittanceReference))
        {
            throw new WithholdingAndCorporateTaxDomainException(
                ValidationFailedErrorCode,
                "Remittance reference is required.");
        }

        ValidateLength(remittanceReference, MaxReferenceLength, "Remittance reference");

        var nowUtc = _timeProvider.GetUtcNow();
        var remitted = await _store.MarkWithholdingRemittedAsync(
            new MarkWithholdingTaxRemittedStoreRequest(
                actor.CompanyId,
                command.TransactionId,
                remittanceReference,
                command.RemittedAtUtc ?? nowUtc,
                actor.UserId,
                nowUtc,
                actor.ClientMachine),
            cancellationToken);

        return ToSummary(remitted);
    }

    public async Task<IReadOnlyList<CorporateTaxRuleSummary>> ListCorporateTaxRulesAsync(
        WithholdingAndCorporateTaxActor actor,
        bool? activeOnly,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        RequirePermission(actor, PermissionKeys.TaxReportsView);

        var rules = await _store.ListCorporateTaxRulesAsync(actor.CompanyId, activeOnly, cancellationToken);
        return rules.Select(ToSummary).ToArray();
    }

    public async Task<CorporateTaxRuleSummary> CreateCorporateTaxRuleAsync(
        WithholdingAndCorporateTaxActor actor,
        CreateCorporateTaxRuleCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);
        RequirePermission(actor, PermissionKeys.TaxPeriodsManage);

        var code = (command.Code ?? string.Empty).Trim();
        var sectorName = (command.SectorName ?? string.Empty).Trim();
        var authorityReference = (command.AuthorityReference ?? string.Empty).Trim();

        var validationErrors = WithholdingAndCorporateTaxEngine.ValidateCorporateTaxRule(
            new CorporateTaxRuleInput(
                code,
                sectorName,
                command.TaxRatePercent,
                command.NationalContributionRatePercent,
                command.LossCarryforwardLimitYears,
                command.EffectiveFrom,
                command.EffectiveTo,
                authorityReference));
        if (validationErrors.Count > 0)
        {
            throw new WithholdingAndCorporateTaxDomainException(
                ValidationFailedErrorCode,
                string.Join(" ", validationErrors));
        }

        ValidateLength(code, MaxCodeLength, "Corporate tax rule code");
        ValidateLength(sectorName, MaxNameLength, "Corporate tax sector name");
        ValidateLength(authorityReference, MaxNameLength, "Corporate tax authority reference");
        if (command.TaxExpenseAccountId <= 0 || command.TaxPayableAccountId <= 0)
        {
            throw new WithholdingAndCorporateTaxDomainException(
                ValidationFailedErrorCode,
                "Tax expense and tax payable account IDs must be greater than zero.");
        }

        if (command.TaxExpenseAccountId == command.TaxPayableAccountId)
        {
            throw new WithholdingAndCorporateTaxDomainException(
                DuplicateAccountErrorCode,
                "Tax expense and tax payable accounts must be distinct.");
        }

        var created = await _store.CreateCorporateTaxRuleAsync(
            new CreateCorporateTaxRuleStoreRequest(
                actor.CompanyId,
                code,
                sectorName,
                command.TaxRatePercent,
                command.NationalContributionRatePercent,
                command.LossCarryforwardLimitYears,
                command.EffectiveFrom,
                command.EffectiveTo,
                authorityReference,
                command.TaxExpenseAccountId,
                command.TaxPayableAccountId,
                actor.UserId,
                _timeProvider.GetUtcNow(),
                actor.ClientMachine),
            cancellationToken);

        return ToSummary(created);
    }

    public async Task<IReadOnlyList<CorporateTaxProvisionSummary>> ListCorporateTaxProvisionsAsync(
        WithholdingAndCorporateTaxActor actor,
        long? fiscalYearId,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        RequirePermission(actor, PermissionKeys.TaxReportsView);

        var provisions = await _store.ListCorporateTaxProvisionsAsync(
            actor.CompanyId,
            fiscalYearId,
            cancellationToken);
        return provisions.Select(ToSummary).ToArray();
    }

    public async Task<CorporateTaxProvisionSummary> CreateAndPostCorporateTaxProvisionAsync(
        WithholdingAndCorporateTaxActor actor,
        CreateAndPostCorporateTaxProvisionCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);
        RequirePermission(actor, PermissionKeys.TaxDocumentsPost);

        if (command.CommandId == Guid.Empty)
        {
            throw new WithholdingAndCorporateTaxDomainException(
                ValidationFailedErrorCode,
                "CommandId is required.");
        }

        if (command.FiscalYearId <= 0)
        {
            throw new WithholdingAndCorporateTaxDomainException(
                ValidationFailedErrorCode,
                "FiscalYearId must be greater than zero.");
        }

        if (command.CorporateTaxRuleId <= 0)
        {
            throw new WithholdingAndCorporateTaxDomainException(
                ValidationFailedErrorCode,
                "CorporateTaxRuleId must be greater than zero.");
        }

        if (command.AssessmentDate == default)
        {
            throw new WithholdingAndCorporateTaxDomainException(
                ValidationFailedErrorCode,
                "AssessmentDate is required.");
        }

        if (command.NonDeductibleExpenses < 0m ||
            command.TaxExemptIncome < 0m ||
            command.PriorLossCarryforwardApplied < 0m ||
            command.AdvanceTaxPayments < 0m ||
            command.WithholdingTaxCredits < 0m)
        {
            throw new WithholdingAndCorporateTaxDomainException(
                ValidationFailedErrorCode,
                "Tax adjustments, prior loss carryforward, advance payments, and withholding credits cannot be negative.");
        }

        var notes = NormalizeOptionalText(command.Notes, MaxNotesLength, "Notes");

        var posted = await _store.CreateAndPostCorporateTaxProvisionAsync(
            new CreateAndPostCorporateTaxProvisionStoreRequest(
                actor.CompanyId,
                command.CommandId,
                command.FiscalYearId,
                command.CorporateTaxRuleId,
                command.AssessmentDate,
                command.AccountingProfitBeforeTax,
                command.NonDeductibleExpenses,
                command.TaxExemptIncome,
                command.PriorLossCarryforwardApplied,
                command.AdvanceTaxPayments,
                command.WithholdingTaxCredits,
                notes,
                actor.UserId,
                _timeProvider.GetUtcNow(),
                actor.ClientMachine),
            cancellationToken);

        return ToSummary(posted);
    }

    public async Task<CorporateTaxProvisionSummary> MarkCorporateTaxFiledAsync(
        WithholdingAndCorporateTaxActor actor,
        MarkCorporateTaxProvisionFiledCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);
        RequirePermission(actor, PermissionKeys.TaxPeriodsManage);

        if (command.ProvisionId <= 0)
        {
            throw new WithholdingAndCorporateTaxDomainException(
                ValidationFailedErrorCode,
                "ProvisionId must be greater than zero.");
        }

        var filingReference = (command.FilingReference ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(filingReference))
        {
            throw new WithholdingAndCorporateTaxDomainException(
                ValidationFailedErrorCode,
                "Filing reference is required.");
        }

        ValidateLength(filingReference, MaxReferenceLength, "Filing reference");

        var nowUtc = _timeProvider.GetUtcNow();
        var filed = await _store.MarkCorporateTaxFiledAsync(
            new MarkCorporateTaxProvisionFiledStoreRequest(
                actor.CompanyId,
                command.ProvisionId,
                filingReference,
                command.FiledAtUtc ?? nowUtc,
                actor.UserId,
                nowUtc,
                actor.ClientMachine),
            cancellationToken);

        return ToSummary(filed);
    }

    public async Task<CorporateTaxProvisionSummary> ReverseCorporateTaxProvisionAsync(
        WithholdingAndCorporateTaxActor actor,
        ReverseCorporateTaxProvisionCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);
        RequirePermission(actor, PermissionKeys.TaxDocumentsReverse);

        if (command.ProvisionId <= 0)
        {
            throw new WithholdingAndCorporateTaxDomainException(
                ValidationFailedErrorCode,
                "ProvisionId must be greater than zero.");
        }

        if (command.CommandId == Guid.Empty)
        {
            throw new WithholdingAndCorporateTaxDomainException(
                ValidationFailedErrorCode,
                "CommandId is required.");
        }

        if (command.ReversalDate == default)
        {
            throw new WithholdingAndCorporateTaxDomainException(
                ValidationFailedErrorCode,
                "ReversalDate is required.");
        }

        var reason = (command.Reason ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(reason))
        {
            throw new WithholdingAndCorporateTaxDomainException(
                ValidationFailedErrorCode,
                "Reversal reason is required.");
        }

        ValidateLength(reason, MaxReasonLength, "Reversal reason");

        var reversed = await _store.ReverseCorporateTaxProvisionAsync(
            new ReverseCorporateTaxProvisionStoreRequest(
                actor.CompanyId,
                command.ProvisionId,
                command.CommandId,
                command.ReversalDate,
                reason,
                actor.UserId,
                _timeProvider.GetUtcNow(),
                actor.ClientMachine),
            cancellationToken);

        return ToSummary(reversed);
    }

    private static void RequirePermission(
        WithholdingAndCorporateTaxActor actor,
        string permission)
    {
        if (!actor.Permissions.Contains(permission))
        {
            throw new WithholdingAndCorporateTaxDomainException(
                PermissionDeniedErrorCode,
                $"Missing required permission '{permission}'.");
        }
    }

    private static void ValidateLength(string value, int maxLength, string fieldName)
    {
        if (value.Length > maxLength)
        {
            throw new WithholdingAndCorporateTaxDomainException(
                ValidationFailedErrorCode,
                $"{fieldName} cannot exceed {maxLength} characters.");
        }
    }

    private static string? NormalizeOptionalText(string? value, int maxLength, string fieldName)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var trimmed = value.Trim();
        ValidateLength(trimmed, maxLength, fieldName);
        return trimmed;
    }

    private static WithholdingTaxRuleSummary ToSummary(WithholdingTaxRule entity) =>
        new(
            entity.Id,
            entity.CompanyId,
            entity.Code,
            entity.NameEn,
            entity.NameAr,
            entity.RatePercent,
            entity.EffectiveFrom,
            entity.EffectiveTo,
            entity.AuthorityReference,
            entity.TaxLiabilityAccountId,
            entity.IsActive,
            entity.CreatedByUserId,
            entity.CreatedAtUtc,
            entity.UpdatedByUserId,
            entity.UpdatedAtUtc,
            Convert.ToBase64String(entity.RowVersion));

    private static WithholdingTaxTransactionSummary ToSummary(WithholdingTaxTransaction entity) =>
        new(
            entity.Id,
            entity.CompanyId,
            entity.TransactionNo,
            entity.WithholdingTaxRuleId,
            entity.SupplierPartyId,
            entity.SupplierDocumentId,
            entity.TransactionDate,
            entity.GrossAmount,
            entity.RatePercent,
            entity.WithheldAmount,
            entity.NetPayableAmount,
            entity.ExpenseOrPayableAccountId,
            entity.TaxLiabilityAccountId,
            entity.JournalEntryId,
            (WithholdingTaxTransactionStatus)entity.Status,
            entity.ReversalJournalEntryId,
            entity.RemittanceReference,
            entity.RemittedAtUtc,
            entity.CommandId,
            entity.Notes,
            entity.CreatedByUserId,
            entity.CreatedAtUtc,
            entity.ReversedByUserId,
            entity.ReversedAtUtc,
            Convert.ToBase64String(entity.RowVersion));

    private static CorporateTaxRuleSummary ToSummary(CorporateTaxRule entity) =>
        new(
            entity.Id,
            entity.CompanyId,
            entity.Code,
            entity.SectorName,
            entity.TaxRatePercent,
            entity.NationalContributionRatePercent,
            entity.LossCarryforwardLimitYears,
            entity.EffectiveFrom,
            entity.EffectiveTo,
            entity.AuthorityReference,
            entity.TaxExpenseAccountId,
            entity.TaxPayableAccountId,
            entity.IsActive,
            entity.CreatedByUserId,
            entity.CreatedAtUtc,
            entity.UpdatedByUserId,
            entity.UpdatedAtUtc,
            Convert.ToBase64String(entity.RowVersion));

    private static CorporateTaxProvisionSummary ToSummary(CorporateTaxProvision entity) =>
        new(
            entity.Id,
            entity.CompanyId,
            entity.ProvisionNo,
            entity.FiscalYearId,
            entity.CorporateTaxRuleId,
            entity.AssessmentDate,
            entity.AccountingProfitBeforeTax,
            entity.NonDeductibleExpenses,
            entity.TaxExemptIncome,
            entity.PriorLossCarryforwardApplied,
            entity.TaxableIncome,
            entity.CorporateTaxAmount,
            entity.NationalContributionAmount,
            entity.TotalTaxProvision,
            entity.AdvanceTaxPayments,
            entity.WithholdingTaxCredits,
            entity.NetTaxPayable,
            entity.JournalEntryId,
            entity.ReversalJournalEntryId,
            (CorporateTaxProvisionStatus)entity.Status,
            entity.FilingReference,
            entity.FiledAtUtc,
            entity.CommandId,
            entity.Notes,
            entity.CreatedByUserId,
            entity.CreatedAtUtc,
            entity.PostedByUserId,
            entity.PostedAtUtc,
            entity.ReversedByUserId,
            entity.ReversedAtUtc,
            Convert.ToBase64String(entity.RowVersion));
}
