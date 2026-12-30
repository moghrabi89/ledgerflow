using System.Text.Json;
using LedgerFlow.Application.Security;
using LedgerFlow.Domain.Operations;

namespace LedgerFlow.Application.Operations;

public sealed class EnterpriseOperationsService(
    IEnterpriseOperationsStore store,
    TimeProvider timeProvider) : IEnterpriseOperationsService
{
    private static readonly JsonSerializerOptions CanonicalJsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = false
    };

    public async Task<OperationsResult<EnterpriseHealthCapacitySnapshot>> GetHealthCapacityAsync(
        OperationsActor actor,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        if (!CanView(actor))
        {
            return Forbidden<EnterpriseHealthCapacitySnapshot>();
        }

        var generatedAtUtc = timeProvider.GetUtcNow().UtcDateTime;
        return await store.GetHealthCapacityAsync(actor.CompanyId, generatedAtUtc, cancellationToken);
    }

    public async Task<OperationsResult<IReadOnlyList<OperationalReleaseHistoryItem>>> ListReleaseHistoryAsync(
        OperationsActor actor,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        if (!CanView(actor))
        {
            return Forbidden<IReadOnlyList<OperationalReleaseHistoryItem>>();
        }

        var items = await store.ListReleaseHistoryAsync(actor.CompanyId, cancellationToken);
        return Success(items);
    }

    public async Task<OperationsResult<IReadOnlyList<OperationalRehearsalRunSnapshot>>> ListRehearsalsAsync(
        OperationsActor actor,
        OperationalRehearsalQuery query,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(query);
        if (!CanView(actor))
        {
            return Forbidden<IReadOnlyList<OperationalRehearsalRunSnapshot>>();
        }

        var items = await store.ListRehearsalsAsync(actor.CompanyId, query, cancellationToken);
        return Success(items);
    }

    public async Task<OperationsResult<OperationalRehearsalRunSnapshot>> GetRehearsalAsync(
        OperationsActor actor,
        long rehearsalId,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        if (!CanView(actor))
        {
            return Forbidden<OperationalRehearsalRunSnapshot>();
        }

        if (rehearsalId <= 0)
        {
            return ValidationFailed<OperationalRehearsalRunSnapshot>(
                [new OperationsIssue(OperationsIssueCodes.ValidationFailed, "RehearsalId must be positive.")]);
        }

        var item = await store.GetRehearsalAsync(actor.CompanyId, rehearsalId, cancellationToken);
        return item is null ? NotFound<OperationalRehearsalRunSnapshot>() : Success(item);
    }

    public async Task<OperationsResult<OperationalRehearsalRunSnapshot>> RecordRehearsalAsync(
        OperationsActor actor,
        RecordOperationalRehearsalCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);
        if (!CanManage(actor))
        {
            return Forbidden<OperationalRehearsalRunSnapshot>();
        }

        var issues = new List<OperationsIssue>();
        if (command.CommandId == Guid.Empty)
        {
            issues.Add(new OperationsIssue(OperationsIssueCodes.ValidationFailed, "CommandId must not be empty."));
        }

        if (command.ApplicationVersion is { Length: > 64 })
        {
            issues.Add(new OperationsIssue(OperationsIssueCodes.ValidationFailed, "ApplicationVersion must not exceed 64 characters."));
        }

        if (command.SchemaVersion is { Length: > 128 })
        {
            issues.Add(new OperationsIssue(OperationsIssueCodes.ValidationFailed, "SchemaVersion must not exceed 128 characters."));
        }

        if (command.Notes is { Length: > 1000 })
        {
            issues.Add(new OperationsIssue(OperationsIssueCodes.ValidationFailed, "Notes must not exceed 1000 characters."));
        }

        OperationalRehearsalEvaluationResult? evaluation = null;
        try
        {
            evaluation = OperationsRules.ValidateAndEvaluateRehearsal(new OperationalRehearsalEvaluationInput(
                command.Kind,
                command.ApplicationVersion,
                command.SchemaVersion,
                command.GitCommitSha,
                command.ArtifactSha256,
                command.MeasuredRpoSeconds,
                command.MeasuredRtoSeconds,
                command.IntegrityIssueCount,
                command.TrialBalanceDiff,
                command.ArReconciliationDiff,
                command.ApReconciliationDiff,
                command.DocumentRecoveryPassed,
                command.PrivacyReconciliationPassed));
        }
        catch (OperationsDomainException ex)
        {
            issues.Add(new OperationsIssue(OperationsIssueCodes.DomainRuleViolation, ex.Message));
        }

        if (issues.Count > 0 || evaluation is null)
        {
            return ValidationFailed<OperationalRehearsalRunSnapshot>(issues);
        }

        var evidencePayload = new
        {
            Kind = command.Kind.ToString(),
            Outcome = evaluation.Outcome.ToString(),
            ApplicationVersion = command.ApplicationVersion.Trim(),
            SchemaVersion = command.SchemaVersion.Trim(),
            GitCommitSha = command.GitCommitSha.Trim().ToLowerInvariant(),
            ArtifactSha256 = command.ArtifactSha256.Trim().ToLowerInvariant(),
            command.MeasuredRpoSeconds,
            command.MeasuredRtoSeconds,
            command.IntegrityIssueCount,
            command.TrialBalanceDiff,
            command.ArReconciliationDiff,
            command.ApReconciliationDiff,
            command.DocumentRecoveryPassed,
            command.PrivacyReconciliationPassed,
            evaluation.FailureReasons,
            ProductionDeploymentClaim = false,
            DisclaimerEn = OperationsRules.TargetEnvironmentDisclaimerEn,
            DisclaimerAr = OperationsRules.TargetEnvironmentDisclaimerAr
        };

        var canonicalEvidenceJson = OperationsRules.SanitizeDiagnosticsJson(
            JsonSerializer.Serialize(evidencePayload, CanonicalJsonOptions));
        var evidenceSha256 = OperationsRules.ComputeSha256(canonicalEvidenceJson);

        return await store.RecordRehearsalAsync(
            actor,
            command,
            evaluation,
            canonicalEvidenceJson,
            evidenceSha256,
            cancellationToken);
    }

    public async Task<OperationsResult<IReadOnlyList<OperationalSlaPolicySnapshot>>> ListSlaPoliciesAsync(
        OperationsActor actor,
        OperationalSlaPolicyQuery query,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(query);
        if (!CanView(actor))
        {
            return Forbidden<IReadOnlyList<OperationalSlaPolicySnapshot>>();
        }

        var items = await store.ListSlaPoliciesAsync(actor.CompanyId, query, cancellationToken);
        return Success(items);
    }

    public async Task<OperationsResult<OperationalSlaPolicySnapshot>> UpsertSlaPolicyAsync(
        OperationsActor actor,
        UpsertOperationalSlaPolicyCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);
        if (!CanManage(actor))
        {
            return Forbidden<OperationalSlaPolicySnapshot>();
        }

        var issues = new List<OperationsIssue>();
        if (command.CommandId == Guid.Empty)
        {
            issues.Add(new OperationsIssue(OperationsIssueCodes.ValidationFailed, "CommandId must not be empty."));
        }

        if (string.IsNullOrWhiteSpace(command.PolicyCode))
        {
            issues.Add(new OperationsIssue(OperationsIssueCodes.ValidationFailed, "PolicyCode is required."));
        }
        else if (command.PolicyCode.Trim().Length > 64)
        {
            issues.Add(new OperationsIssue(OperationsIssueCodes.ValidationFailed, "PolicyCode must not exceed 64 characters."));
        }

        if (command.Notes is { Length: > 1000 })
        {
            issues.Add(new OperationsIssue(OperationsIssueCodes.ValidationFailed, "Notes must not exceed 1000 characters."));
        }

        try
        {
            OperationsRules.ValidateSlaPolicy(new OperationalSlaPolicyDefinition(
                command.TargetRpoSeconds,
                command.TargetRtoSeconds,
                command.MaxBackupAgeHours,
                command.RehearsalCadenceDays,
                command.MaxDatabaseSizeMb,
                command.MaxOutboxBacklogCount));
        }
        catch (OperationsDomainException ex)
        {
            issues.Add(new OperationsIssue(OperationsIssueCodes.DomainRuleViolation, ex.Message));
        }

        if (issues.Count > 0)
        {
            return ValidationFailed<OperationalSlaPolicySnapshot>(issues);
        }

        return await store.UpsertSlaPolicyAsync(actor, command, cancellationToken);
    }

    public async Task<OperationsResult<OperationalSlaPolicySnapshot>> ArchiveSlaPolicyAsync(
        OperationsActor actor,
        long policyId,
        ArchiveOperationalSlaPolicyCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);
        if (!CanManage(actor))
        {
            return Forbidden<OperationalSlaPolicySnapshot>();
        }

        var issues = new List<OperationsIssue>();
        if (policyId <= 0)
        {
            issues.Add(new OperationsIssue(OperationsIssueCodes.ValidationFailed, "PolicyId must be positive."));
        }

        if (command.ExpectedRowVersion is null || command.ExpectedRowVersion.Length == 0)
        {
            issues.Add(new OperationsIssue(OperationsIssueCodes.ValidationFailed, "ExpectedRowVersion is required."));
        }

        if (command.Notes is { Length: > 1000 })
        {
            issues.Add(new OperationsIssue(OperationsIssueCodes.ValidationFailed, "Notes must not exceed 1000 characters."));
        }

        if (issues.Count > 0)
        {
            return ValidationFailed<OperationalSlaPolicySnapshot>(issues);
        }

        return await store.ArchiveSlaPolicyAsync(actor, policyId, command, cancellationToken);
    }

    public async Task<OperationsResult<IReadOnlyList<OperationalDiagnosticsBundleSummarySnapshot>>> ListDiagnosticsBundlesAsync(
        OperationsActor actor,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        if (!CanView(actor))
        {
            return Forbidden<IReadOnlyList<OperationalDiagnosticsBundleSummarySnapshot>>();
        }

        var items = await store.ListDiagnosticsBundlesAsync(actor.CompanyId, cancellationToken);
        return Success(items);
    }

    public async Task<OperationsResult<OperationalDiagnosticsBundleDetailSnapshot>> GetDiagnosticsBundleAsync(
        OperationsActor actor,
        long bundleId,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        if (!CanView(actor))
        {
            return Forbidden<OperationalDiagnosticsBundleDetailSnapshot>();
        }

        if (bundleId <= 0)
        {
            return ValidationFailed<OperationalDiagnosticsBundleDetailSnapshot>(
                [new OperationsIssue(OperationsIssueCodes.ValidationFailed, "BundleId must be positive.")]);
        }

        var item = await store.GetDiagnosticsBundleAsync(actor.CompanyId, bundleId, cancellationToken);
        return item is null ? NotFound<OperationalDiagnosticsBundleDetailSnapshot>() : Success(item);
    }

    public async Task<OperationsResult<OperationalDiagnosticsBundleDetailSnapshot>> GenerateDiagnosticsBundleAsync(
        OperationsActor actor,
        GenerateOperationalDiagnosticsBundleCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);
        if (!CanExportDiagnostics(actor))
        {
            return Forbidden<OperationalDiagnosticsBundleDetailSnapshot>();
        }

        var issues = new List<OperationsIssue>();
        if (command.CommandId == Guid.Empty)
        {
            issues.Add(new OperationsIssue(OperationsIssueCodes.ValidationFailed, "CommandId must not be empty."));
        }

        if (command.Notes is { Length: > 1000 })
        {
            issues.Add(new OperationsIssue(OperationsIssueCodes.ValidationFailed, "Notes must not exceed 1000 characters."));
        }

        if (issues.Count > 0)
        {
            return ValidationFailed<OperationalDiagnosticsBundleDetailSnapshot>(issues);
        }

        return await store.GenerateDiagnosticsBundleAsync(actor, command, cancellationToken);
    }

    public async Task<OperationsResult<OperationalDiagnosticsBundleVerificationSnapshot>> VerifyDiagnosticsBundleAsync(
        OperationsActor actor,
        long bundleId,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        if (!CanView(actor))
        {
            return Forbidden<OperationalDiagnosticsBundleVerificationSnapshot>();
        }

        if (bundleId <= 0)
        {
            return ValidationFailed<OperationalDiagnosticsBundleVerificationSnapshot>(
                [new OperationsIssue(OperationsIssueCodes.ValidationFailed, "BundleId must be positive.")]);
        }

        var verifiedAtUtc = timeProvider.GetUtcNow().UtcDateTime;
        var verification = await store.VerifyDiagnosticsBundleAsync(
            actor.CompanyId,
            bundleId,
            verifiedAtUtc,
            cancellationToken);

        return verification is null ? NotFound<OperationalDiagnosticsBundleVerificationSnapshot>() : Success(verification);
    }

    private static bool CanView(OperationsActor actor) =>
        actor.Permissions.Contains(PermissionKeys.OperationsView);

    private static bool CanManage(OperationsActor actor) =>
        actor.Permissions.Contains(PermissionKeys.OperationsManage);

    private static bool CanExportDiagnostics(OperationsActor actor) =>
        actor.Permissions.Contains(PermissionKeys.OperationsDiagnosticsExport) ||
        actor.Permissions.Contains(PermissionKeys.OperationsManage);

    private static OperationsResult<T> Success<T>(T value) =>
        new(OperationsOperationStatus.Success, value, []);

    private static OperationsResult<T> Forbidden<T>() =>
        new(OperationsOperationStatus.Forbidden, default, []);

    private static OperationsResult<T> NotFound<T>() =>
        new(OperationsOperationStatus.NotFound, default,
            [new OperationsIssue(OperationsIssueCodes.ResourceNotFound, "Requested operations resource was not found.")]);

    private static OperationsResult<T> ValidationFailed<T>(IReadOnlyList<OperationsIssue> issues) =>
        new(OperationsOperationStatus.ValidationFailed, default, issues);
}
