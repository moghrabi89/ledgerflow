using System.Globalization;
using LedgerFlow.Application.Accounting;
using LedgerFlow.Application.Localization;
using LedgerFlow.Application.Security;
using LedgerFlow.Application.Workflow;
using LedgerFlow.Domain.Accounting;
using LedgerFlow.Domain.Parties;

namespace LedgerFlow.Application.Parties;

public sealed record PartySnapshot(
    long Id,
    long CompanyId,
    string PartyCode,
    PartyType PartyType,
    string NameEn,
    string? NameAr,
    string? TaxRegistrationNo,
    string? NationalOrCompanyNo,
    string? Address,
    string? Phone,
    string? Email,
    long? DefaultReceivableAccountId,
    long? DefaultPayableAccountId,
    bool IsActive,
    string? Notes,
    byte[] RowVersion,
    bool IsPendingApproval = false);

public sealed record PartySearchCriteria(
    PartyType? PartyType,
    string? Search,
    int Page,
    int PageSize);

public sealed record PartyActor(
    long CompanyId,
    long UserId,
    IReadOnlySet<string> Permissions,
    Guid CorrelationId,
    DateTime OccurredAtUtc);

public sealed record CreatePartyCommand(
    string PartyCode,
    PartyType PartyType,
    string NameEn,
    string? NameAr,
    string? TaxRegistrationNo,
    string? NationalOrCompanyNo,
    string? Address,
    string? Phone,
    string? Email,
    long? DefaultReceivableAccountId,
    long? DefaultPayableAccountId,
    string? Notes,
    bool IsActive = true,
    bool IsPendingApproval = false);

public sealed record UpdatePartyCommand(
    string PartyCode,
    PartyType PartyType,
    string NameEn,
    string? NameAr,
    string? TaxRegistrationNo,
    string? NationalOrCompanyNo,
    string? Address,
    string? Phone,
    string? Email,
    long? DefaultReceivableAccountId,
    long? DefaultPayableAccountId,
    string? Notes,
    byte[] RowVersion);

public sealed record PartyMutation(
    string PartyCode,
    PartyType PartyType,
    string NameEn,
    string? NameAr,
    string? TaxRegistrationNo,
    string? NationalOrCompanyNo,
    string? Address,
    string? Phone,
    string? Email,
    long? DefaultReceivableAccountId,
    long? DefaultPayableAccountId,
    string? Notes,
    bool IsActive = true,
    bool IsPendingApproval = false);

public enum PartyStoreWriteStatus
{
    Success = 0,
    NotFound = 1,
    DuplicateCode = 2,
    ConcurrencyConflict = 3,
    LifecycleConflict = 4
}

public sealed record PartyStoreWriteResult(
    PartyStoreWriteStatus Status,
    PartySnapshot? Party);

public interface IPartyStore
{
    Task<PagedResult<PartySnapshot>> SearchAsync(
        long companyId,
        PartySearchCriteria criteria,
        CancellationToken cancellationToken);

    Task<PartySnapshot?> GetAsync(
        long companyId,
        long partyId,
        CancellationToken cancellationToken);

    Task<PartyStoreWriteResult> CreateAsync(
        long companyId,
        long userId,
        Guid correlationId,
        DateTime occurredAtUtc,
        PartyMutation mutation,
        CancellationToken cancellationToken);

    Task<PartyStoreWriteResult> UpdateAsync(
        long companyId,
        long partyId,
        long userId,
        Guid correlationId,
        DateTime occurredAtUtc,
        PartyMutation mutation,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken);

    Task<PartyStoreWriteResult> SetActiveAsync(
        long companyId,
        long partyId,
        long userId,
        Guid correlationId,
        DateTime occurredAtUtc,
        bool isActive,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken);
}

public interface IPartyApprovalStore
{
    Task<PartyStoreWriteResult> ActivateApprovedAsync(
        long companyId,
        long partyId,
        long userId,
        Guid correlationId,
        DateTime occurredAtUtc,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken);
}

public enum PartyOperationStatus
{
    Success = 0,
    Forbidden = 1,
    NotFound = 2,
    ValidationFailed = 3,
    ConcurrencyConflict = 4,
    Conflict = 5
}

public sealed record PartyReadResult<T>(
    PartyOperationStatus Status,
    T? Value,
    IReadOnlyList<string> Errors);

public sealed record PartyWriteResult(
    PartyOperationStatus Status,
    PartySnapshot? Party,
    IReadOnlyList<string> Errors);

public sealed class PartyMasterService(
    IPartyStore partyStore,
    IAccountStore accountStore,
    IPartyApprovalStore partyApprovalStore,
    WorkflowService workflowService,
    WorkflowApprovalGate workflowApprovalGate)
{
    public const string SupplierCreationPolicyKey = "supplier-create";
    public const string SupplierSubjectType = "SupplierParty";
    public async Task<PartyReadResult<PagedResult<PartySnapshot>>> SearchAsync(
        PartyActor actor,
        PartySearchCriteria criteria,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(criteria);

        if (!HasPermission(actor, PermissionKeys.PartiesView))
        {
            return Forbidden<PagedResult<PartySnapshot>>();
        }

        var errors = ValidateSearch(criteria);
        if (errors.Count > 0)
        {
            return Invalid<PagedResult<PartySnapshot>>(errors);
        }

        var normalized = criteria with { Search = ArabicSearchNormalizer.NormalizeOptional(criteria.Search) };
        var result = await partyStore.SearchAsync(actor.CompanyId, normalized, cancellationToken);
        return Success(result);
    }

    public async Task<PartyWriteResult> CreateAsync(
        PartyActor actor,
        CreatePartyCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);

        if (!HasPermission(actor, PermissionKeys.PartiesCreate))
        {
            return ForbiddenWrite();
        }

        var definition = Definition(command);
        var errors = PartyMasterRules.Validate(definition).ToList();
        await ValidateDefaultAccountsAsync(actor.CompanyId, definition, errors, cancellationToken);

        if (errors.Count > 0)
        {
            return InvalidWrite(errors);
        }

        var supplierLike = definition.PartyType is PartyType.Supplier or PartyType.Both;
        var requiresApproval = supplierLike &&
            await workflowApprovalGate.IsPolicyRequiredAsync(
                actor.CompanyId,
                SupplierCreationPolicyKey,
                actor.OccurredAtUtc,
                cancellationToken);

        var result = await partyStore.CreateAsync(
            actor.CompanyId,
            actor.UserId,
            actor.CorrelationId,
            actor.OccurredAtUtc,
            Mutation(
                definition,
                isActive: !requiresApproval,
                isPendingApproval: requiresApproval),
            cancellationToken);

        return MapWriteResult(result);
    }

    public async Task<PartyWriteResult> UpdateAsync(
        PartyActor actor,
        long partyId,
        UpdatePartyCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);

        if (!HasPermission(actor, PermissionKeys.PartiesEdit))
        {
            return ForbiddenWrite();
        }

        if (command.RowVersion is not { Length: 8 })
        {
            return InvalidWrite(["RowVersion must be an 8-byte SQL Server rowversion token."]);
        }

        var existing = await partyStore.GetAsync(actor.CompanyId, partyId, cancellationToken);
        if (existing is null)
        {
            return new PartyWriteResult(PartyOperationStatus.NotFound, null, []);
        }

        var definition = Definition(command);
        var errors = PartyMasterRules.Validate(definition).ToList();
        await ValidateDefaultAccountsAsync(actor.CompanyId, definition, errors, cancellationToken);

        if (errors.Count > 0)
        {
            return InvalidWrite(errors);
        }

        var requiresApproval = existing.PartyType == PartyType.Customer &&
            definition.PartyType is PartyType.Supplier or PartyType.Both &&
            await workflowApprovalGate.IsPolicyRequiredAsync(
                actor.CompanyId,
                SupplierCreationPolicyKey,
                actor.OccurredAtUtc,
                cancellationToken);

        var result = await partyStore.UpdateAsync(
            actor.CompanyId,
            partyId,
            actor.UserId,
            actor.CorrelationId,
            actor.OccurredAtUtc,
            Mutation(
                definition,
                isActive: requiresApproval ? false : existing.IsActive,
                isPendingApproval: requiresApproval || existing.IsPendingApproval),
            command.RowVersion,
            cancellationToken);

        return MapWriteResult(result);
    }

    public async Task<PartyReadResult<WorkflowSnapshot>> SubmitForApprovalAsync(
        PartyActor actor,
        long partyId,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);

        if (!HasPermission(actor, PermissionKeys.PartiesCreate) ||
            !HasPermission(actor, PermissionKeys.WorkflowSubmit))
        {
            return Forbidden<WorkflowSnapshot>();
        }

        var party = await partyStore.GetAsync(actor.CompanyId, partyId, cancellationToken);
        if (party is null)
        {
            return new PartyReadResult<WorkflowSnapshot>(
                PartyOperationStatus.NotFound,
                null,
                []);
        }

        if (party.PartyType is not PartyType.Supplier and not PartyType.Both ||
            !party.IsPendingApproval ||
            party.IsActive)
        {
            return Invalid<WorkflowSnapshot>(
                ["Only an inactive Supplier or Both Party pending creation approval may be submitted."]);
        }

        var binding = ApprovalBinding(party);
        var result = await workflowService.SubmitAsync(
            ToWorkflowActor(actor),
            new SubmitWorkflowCommand(
                SupplierCreationPolicyKey,
                SupplierSubjectType,
                party.Id,
                0m,
                binding.PayloadVersion,
                binding.PayloadHash),
            cancellationToken);

        return result.Status switch
        {
            WorkflowOperationStatus.Success when result.Workflow is not null =>
                Success(result.Workflow),
            WorkflowOperationStatus.Forbidden =>
                Forbidden<WorkflowSnapshot>(),
            WorkflowOperationStatus.NotFound =>
                new PartyReadResult<WorkflowSnapshot>(
                    PartyOperationStatus.NotFound,
                    null,
                    result.Errors),
            WorkflowOperationStatus.ValidationFailed =>
                Invalid<WorkflowSnapshot>(result.Errors),
            WorkflowOperationStatus.Conflict or
            WorkflowOperationStatus.ConcurrencyConflict or
            WorkflowOperationStatus.StalePayload or
            WorkflowOperationStatus.InvalidState =>
                new PartyReadResult<WorkflowSnapshot>(
                    PartyOperationStatus.Conflict,
                    result.Workflow,
                    result.Errors),
            _ => throw new InvalidOperationException("Unknown workflow submission result.")
        };
    }

    public Task<PartyWriteResult> DeactivateAsync(
        PartyActor actor,
        long partyId,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken) =>
        SetActiveAsync(actor, partyId, false, expectedRowVersion, cancellationToken);

    public Task<PartyWriteResult> ReactivateAsync(
        PartyActor actor,
        long partyId,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken) =>
        SetActiveAsync(actor, partyId, true, expectedRowVersion, cancellationToken);

    private async Task<PartyWriteResult> SetActiveAsync(
        PartyActor actor,
        long partyId,
        bool isActive,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(expectedRowVersion);

        if (!HasPermission(actor, PermissionKeys.PartiesDeactivate))
        {
            return ForbiddenWrite();
        }

        if (expectedRowVersion.Length != 8)
        {
            return InvalidWrite(["RowVersion must be an 8-byte SQL Server rowversion token."]);
        }

        var existing = await partyStore.GetAsync(actor.CompanyId, partyId, cancellationToken);
        if (existing is null)
        {
            return new PartyWriteResult(PartyOperationStatus.NotFound, null, []);
        }

        if (!existing.RowVersion.SequenceEqual(expectedRowVersion))
        {
            return new PartyWriteResult(PartyOperationStatus.ConcurrencyConflict, null, []);
        }

        if (existing.IsActive == isActive)
        {
            return new PartyWriteResult(PartyOperationStatus.Success, existing, []);
        }

        if (isActive && existing.IsPendingApproval)
        {
            var gate = await workflowApprovalGate.CheckAsync(
                actor.CompanyId,
                SupplierCreationPolicyKey,
                SupplierSubjectType,
                existing.Id,
                ApprovalBinding(existing),
                cancellationToken);

            if (gate.Status != WorkflowApprovalGateStatus.Approved)
            {
                return new PartyWriteResult(
                    PartyOperationStatus.Conflict,
                    existing,
                    [gate.Message ?? "Supplier creation approval is required before activation."]);
            }

            return MapWriteResult(await partyApprovalStore.ActivateApprovedAsync(
                actor.CompanyId,
                partyId,
                actor.UserId,
                actor.CorrelationId,
                actor.OccurredAtUtc,
                expectedRowVersion,
                cancellationToken));
        }

        var result = await partyStore.SetActiveAsync(
            actor.CompanyId,
            partyId,
            actor.UserId,
            actor.CorrelationId,
            actor.OccurredAtUtc,
            isActive,
            expectedRowVersion,
            cancellationToken);

        return MapWriteResult(result);
    }

    private async Task ValidateDefaultAccountsAsync(
        long companyId,
        PartyDefinition definition,
        List<string> errors,
        CancellationToken cancellationToken)
    {
        if (definition.DefaultReceivableAccountId is { } receivableId)
        {
            var account = await accountStore.GetAsync(companyId, receivableId, cancellationToken);
            ValidateControlAccount(
                account,
                ControlAccountType.AccountsReceivable,
                PartyRoleRequirement.CustomerOrBoth,
                "DefaultReceivableAccountId",
                errors);
        }

        if (definition.DefaultPayableAccountId is { } payableId)
        {
            var account = await accountStore.GetAsync(companyId, payableId, cancellationToken);
            ValidateControlAccount(
                account,
                ControlAccountType.AccountsPayable,
                PartyRoleRequirement.SupplierOrBoth,
                "DefaultPayableAccountId",
                errors);
        }
    }

    private static void ValidateControlAccount(
        AccountSnapshot? account,
        ControlAccountType expectedControlType,
        PartyRoleRequirement expectedPartyRole,
        string fieldName,
        List<string> errors)
    {
        if (account is null)
        {
            errors.Add($"{fieldName} must reference an account in the authenticated company.");
            return;
        }

        if (!account.IsActive ||
            !account.IsPostingAccount ||
            !account.IsControlAccount ||
            account.ControlAccountType != expectedControlType ||
            !account.RequiresParty ||
            (account.PartyRoleRequirement != expectedPartyRole &&
             account.PartyRoleRequirement != PartyRoleRequirement.AnyParty))
        {
            errors.Add($"{fieldName} must reference an active posting control account with compatible Party requirements.");
        }
    }

    private static List<string> ValidateSearch(PartySearchCriteria criteria)
    {
        var errors = new List<string>();

        if (criteria.PartyType is { } partyType && !Enum.IsDefined(partyType))
        {
            errors.Add("PartyType is invalid.");
        }

        if (criteria.Page < 1)
        {
            errors.Add("Page must be at least 1.");
        }

        if (criteria.PageSize is < 1 or > 500)
        {
            errors.Add("PageSize must be between 1 and 500.");
        }

        if (criteria.Search?.Trim().Length > 200)
        {
            errors.Add("Search must not exceed 200 characters.");
        }

        return errors;
    }

    private static PartyDefinition Definition(CreatePartyCommand command) =>
        new(
            command.PartyCode,
            command.PartyType,
            command.NameEn,
            command.NameAr,
            command.TaxRegistrationNo,
            command.NationalOrCompanyNo,
            command.Address,
            command.Phone,
            command.Email,
            command.DefaultReceivableAccountId,
            command.DefaultPayableAccountId,
            command.Notes);

    private static PartyDefinition Definition(UpdatePartyCommand command) =>
        new(
            command.PartyCode,
            command.PartyType,
            command.NameEn,
            command.NameAr,
            command.TaxRegistrationNo,
            command.NationalOrCompanyNo,
            command.Address,
            command.Phone,
            command.Email,
            command.DefaultReceivableAccountId,
            command.DefaultPayableAccountId,
            command.Notes);

    private static PartyMutation Mutation(
        PartyDefinition definition,
        bool isActive = true,
        bool isPendingApproval = false) =>
        new(
            definition.PartyCode.Trim(),
            definition.PartyType,
            definition.NameEn.Trim(),
            NormalizeOptional(definition.NameAr),
            NormalizeOptional(definition.TaxRegistrationNo),
            NormalizeOptional(definition.NationalOrCompanyNo),
            NormalizeOptional(definition.Address),
            NormalizeOptional(definition.Phone),
            NormalizeOptional(definition.Email),
            definition.DefaultReceivableAccountId,
            definition.DefaultPayableAccountId,
            NormalizeOptional(definition.Notes),
            isActive,
            isPendingApproval);

    private static PartyWriteResult MapWriteResult(PartyStoreWriteResult result) =>
        result.Status switch
        {
            PartyStoreWriteStatus.Success when result.Party is not null =>
                new PartyWriteResult(PartyOperationStatus.Success, result.Party, []),
            PartyStoreWriteStatus.NotFound =>
                new PartyWriteResult(PartyOperationStatus.NotFound, null, []),
            PartyStoreWriteStatus.DuplicateCode =>
                new PartyWriteResult(
                    PartyOperationStatus.Conflict,
                    null,
                    ["Party code already exists in the authenticated company."]),
            PartyStoreWriteStatus.ConcurrencyConflict =>
                new PartyWriteResult(PartyOperationStatus.ConcurrencyConflict, null, []),
            PartyStoreWriteStatus.LifecycleConflict =>
                new PartyWriteResult(
                    PartyOperationStatus.Conflict,
                    result.Party,
                    ["Party lifecycle state does not permit this operation."]),
            _ => throw new InvalidOperationException("Unknown party store result.")
        };

    private static WorkflowPayloadBinding ApprovalBinding(PartySnapshot party) =>
        WorkflowPayloadBindingFactory.Create(
            party.RowVersion,
            [
                party.PartyCode,
                party.PartyType.ToString(),
                party.NameEn,
                party.NameAr,
                party.TaxRegistrationNo,
                party.NationalOrCompanyNo,
                party.Address,
                party.Phone,
                party.Email,
                party.DefaultReceivableAccountId?.ToString(CultureInfo.InvariantCulture),
                party.DefaultPayableAccountId?.ToString(CultureInfo.InvariantCulture),
                party.Notes
            ]);

    private static WorkflowActor ToWorkflowActor(PartyActor actor) =>
        new(
            actor.CompanyId,
            actor.UserId,
            actor.Permissions,
            actor.CorrelationId,
            actor.OccurredAtUtc);

    private static bool HasPermission(PartyActor actor, string permission) =>
        actor.Permissions.Contains(permission);

    private static string? NormalizeOptional(string? value)
    {
        var normalized = value?.Trim();
        return string.IsNullOrEmpty(normalized) ? null : normalized;
    }

    private static PartyReadResult<T> Success<T>(T value) =>
        new(PartyOperationStatus.Success, value, []);

    private static PartyReadResult<T> Forbidden<T>() =>
        new(PartyOperationStatus.Forbidden, default, []);

    private static PartyReadResult<T> Invalid<T>(IReadOnlyList<string> errors) =>
        new(PartyOperationStatus.ValidationFailed, default, errors);

    private static PartyWriteResult ForbiddenWrite() =>
        new(PartyOperationStatus.Forbidden, null, []);

    private static PartyWriteResult InvalidWrite(IReadOnlyList<string> errors) =>
        new(PartyOperationStatus.ValidationFailed, null, errors);
}
