using LedgerFlow.Application.Ifrs;
using LedgerFlow.Application.Security;
using LedgerFlow.Application.Workflow;
using LedgerFlow.Domain.Accounting;
using LedgerFlow.Domain.Ifrs;
using LedgerFlow.Domain.Workflow;

namespace LedgerFlow.Application.Tests.Ifrs;

public sealed class IfrsReadinessServiceTests
{
    [Fact]
    public async Task ReadOperationsRequireIfrsViewPermission()
    {
        var store = new RecordingIfrsReadinessStore();
        var service = new IfrsReadinessService(store);
        var unauthorized = Actor(
            PermissionKeys.IfrsManagePolicies,
            PermissionKeys.IfrsManageMappings,
            PermissionKeys.IfrsActivate);
        var ct = TestContext.Current.CancellationToken;

        var wsEx = await Assert.ThrowsAsync<IfrsDomainException>(() =>
            service.GetWorkspaceSummaryAsync(unauthorized, 1, new DateOnly(2026, 6, 15), ct));
        Assert.Equal(IfrsReadinessService.PermissionDeniedErrorCode, wsEx.ErrorCode);

        var listPolEx = await Assert.ThrowsAsync<IfrsDomainException>(() =>
            service.ListPolicyVersionsAsync(unauthorized, null, null, ct));
        Assert.Equal(IfrsReadinessService.PermissionDeniedErrorCode, listPolEx.ErrorCode);

        var getPolEx = await Assert.ThrowsAsync<IfrsDomainException>(() =>
            service.GetPolicyVersionAsync(unauthorized, 1, ct));
        Assert.Equal(IfrsReadinessService.PermissionDeniedErrorCode, getPolEx.ErrorCode);

        var resolveEx = await Assert.ThrowsAsync<IfrsDomainException>(() =>
            service.ResolveEffectivePolicyAsync(
                unauthorized,
                "POL-IAS1",
                IfrsEntityReportingProfile.GeneralCommercialSme,
                new DateOnly(2026, 6, 15),
                ct));
        Assert.Equal(IfrsReadinessService.PermissionDeniedErrorCode, resolveEx.ErrorCode);

        var listMapEx = await Assert.ThrowsAsync<IfrsDomainException>(() =>
            service.ListReportMappingVersionsAsync(unauthorized, null, ct));
        Assert.Equal(IfrsReadinessService.PermissionDeniedErrorCode, listMapEx.ErrorCode);

        var getMapEx = await Assert.ThrowsAsync<IfrsDomainException>(() =>
            service.GetReportMappingVersionAsync(unauthorized, 1, ct));
        Assert.Equal(IfrsReadinessService.PermissionDeniedErrorCode, getMapEx.ErrorCode);

        var compEx = await Assert.ThrowsAsync<IfrsDomainException>(() =>
            service.EvaluateReportMappingCompletenessAsync(unauthorized, 1, 1, ct));
        Assert.Equal(IfrsReadinessService.PermissionDeniedErrorCode, compEx.ErrorCode);

        var listAuthEx = await Assert.ThrowsAsync<IfrsDomainException>(() =>
            service.ListAuthorityVerificationsAsync(unauthorized, new DateOnly(2026, 6, 15), null, ct));
        Assert.Equal(IfrsReadinessService.PermissionDeniedErrorCode, listAuthEx.ErrorCode);

        var gateEx = await Assert.ThrowsAsync<IfrsDomainException>(() =>
            service.EvaluateProductionActivationGateAsync(unauthorized, new DateOnly(2026, 6, 15), ct));
        Assert.Equal(IfrsReadinessService.PermissionDeniedErrorCode, gateEx.ErrorCode);

        var ifrs18Ex = await Assert.ThrowsAsync<IfrsDomainException>(() =>
            service.GetIfrs18ReadinessAssessmentAsync(unauthorized, 1, ct));
        Assert.Equal(IfrsReadinessService.PermissionDeniedErrorCode, ifrs18Ex.ErrorCode);
    }

    [Fact]
    public async Task WriteAndActivationOperationsEnforceDedicatedIfrsPermissions()
    {
        var store = new RecordingIfrsReadinessStore();
        var service = new IfrsReadinessService(store);
        var viewOnly = Actor(PermissionKeys.IfrsView);
        var managePoliciesOnly = Actor(PermissionKeys.IfrsView, PermissionKeys.IfrsManagePolicies);
        var manageMappingsOnly = Actor(PermissionKeys.IfrsView, PermissionKeys.IfrsManageMappings);
        var rowVersion = Convert.ToBase64String(new byte[] { 0, 0, 0, 0, 0, 0, 0, 1 });
        var ct = TestContext.Current.CancellationToken;

        // Ifrs.ManagePolicies required for creating/updating policy drafts.
        var createPolEx = await Assert.ThrowsAsync<IfrsDomainException>(() =>
            service.CreatePolicyVersionDraftAsync(
                manageMappingsOnly,
                new CreatePolicyVersionDraftCommand(
                    Guid.NewGuid(),
                    "POL-IAS2",
                    "Inventory Policy",
                    AccountingPolicyScope.Inventories,
                    IfrsEntityReportingProfile.GeneralCommercialSme,
                    "IAS 2",
                    "2026",
                    new DateOnly(2026, 1, 1),
                    null,
                    "Weighted Average",
                    "Maps to Inventories"),
                ct));
        Assert.Equal(IfrsReadinessService.PermissionDeniedErrorCode, createPolEx.ErrorCode);

        var updatePolEx = await Assert.ThrowsAsync<IfrsDomainException>(() =>
            service.UpdatePolicyVersionDraftAsync(
                manageMappingsOnly,
                new UpdatePolicyVersionDraftCommand(
                    1,
                    Guid.NewGuid(),
                    rowVersion,
                    "Inventory Policy",
                    AccountingPolicyScope.Inventories,
                    IfrsEntityReportingProfile.GeneralCommercialSme,
                    "IAS 2",
                    "2026",
                    new DateOnly(2026, 1, 1),
                    null,
                    "Weighted Average",
                    "Maps to Inventories"),
                ct));
        Assert.Equal(IfrsReadinessService.PermissionDeniedErrorCode, updatePolEx.ErrorCode);

        // Ifrs.ManageMappings required for creating report mapping drafts.
        var createMapEx = await Assert.ThrowsAsync<IfrsDomainException>(() =>
            service.CreateReportMappingVersionDraftAsync(
                managePoliciesOnly,
                new CreateReportMappingVersionDraftCommand(
                    Guid.NewGuid(),
                    "MAP-IFRS-2026",
                    "IFRS Mapping",
                    "ربط القوائم المالية",
                    IfrsEntityReportingProfile.GeneralCommercialSme,
                    new DateOnly(2026, 1, 1),
                    null,
                    [new ReportMappingLineInput("BS-CASH", ReportStatementKind.StatementOfFinancialPosition, "CA", 1, "Cash", "النقد", AccountClass.Asset, false, null)],
                    [new ReportAccountMappingInput(10, "BS-CASH")]),
                ct));
        Assert.Equal(IfrsReadinessService.PermissionDeniedErrorCode, createMapEx.ErrorCode);

        // Ifrs.Activate required for policy activation, mapping activation, authority verification, and IFRS 18 assessment.
        var activatePolEx = await Assert.ThrowsAsync<IfrsDomainException>(() =>
            service.ActivatePolicyVersionAsync(
                managePoliciesOnly,
                new ActivatePolicyVersionCommand(1, Guid.NewGuid(), rowVersion),
                ct));
        Assert.Equal(IfrsReadinessService.PermissionDeniedErrorCode, activatePolEx.ErrorCode);

        var activateMapEx = await Assert.ThrowsAsync<IfrsDomainException>(() =>
            service.ActivateReportMappingVersionAsync(
                manageMappingsOnly,
                new ActivateReportMappingVersionCommand(1, 1, Guid.NewGuid(), rowVersion),
                ct));
        Assert.Equal(IfrsReadinessService.PermissionDeniedErrorCode, activateMapEx.ErrorCode);

        var authEx = await Assert.ThrowsAsync<IfrsDomainException>(() =>
            service.RecordAuthorityVerificationAsync(
                viewOnly,
                new RecordAuthorityVerificationCommand(
                    Guid.NewGuid(),
                    "IFRS-2026",
                    "IFRS 2026",
                    "https://ifrs.org",
                    DateTimeOffset.UtcNow,
                    new DateOnly(2026, 12, 31),
                    false,
                    "EV-01"),
                ct));
        Assert.Equal(IfrsReadinessService.PermissionDeniedErrorCode, authEx.ErrorCode);

        var ifrs18Ex = await Assert.ThrowsAsync<IfrsDomainException>(() =>
            service.SaveIfrs18ReadinessAssessmentAsync(
                viewOnly,
                new SaveIfrs18ReadinessAssessmentCommand(
                    1,
                    Guid.NewGuid(),
                    IfrsEntityReportingProfile.PublicShareholdingJsc,
                    true,
                    false,
                    false,
                    false,
                    false),
                ct));
        Assert.Equal(IfrsReadinessService.PermissionDeniedErrorCode, ifrs18Ex.ErrorCode);
    }

    [Fact]
    public async Task PolicyActivationEnforcesWorkflowApprovalGateWhenPolicyIsActive()
    {
        var rowVersion = new byte[] { 0, 0, 0, 0, 0, 0, 0, 42 };
        var rowVersionBase64 = Convert.ToBase64String(rowVersion);
        var context = new PolicyActivationWorkflowContext(
            PolicyVersionId: 55,
            PolicyCode: "POL-IAS16-PPE",
            EntityProfile: IfrsEntityReportingProfile.GeneralCommercialSme,
            VersionNumber: 1,
            EffectiveFrom: new DateOnly(2026, 1, 1),
            EffectiveTo: null,
            Status: PolicyVersionStatus.Draft,
            RowVersion: rowVersion);
        var binding = IfrsReadinessService.BuildPolicyActivationWorkflowBinding(context);
        var policyDef = ActivePolicyDefinition(
            IfrsReadinessService.PolicyActivateWorkflowPolicyKey,
            IfrsReadinessService.PolicyActivateWorkflowSubjectType);
        var ct = TestContext.Current.CancellationToken;

        // Missing workflow -> blocked.
        var missingService = new IfrsReadinessService(
            new RecordingIfrsReadinessStore { PolicyWorkflowContext = context },
            new WorkflowApprovalGate(new StubWorkflowStore(policyDef, null)));
        var missingEx = await Assert.ThrowsAsync<IfrsDomainException>(() =>
            missingService.ActivatePolicyVersionAsync(
                Actor(PermissionKeys.IfrsActivate),
                new ActivatePolicyVersionCommand(55, Guid.NewGuid(), rowVersionBase64),
                ct));
        Assert.Equal(IfrsReadinessService.WorkflowApprovalRequiredErrorCode, missingEx.ErrorCode);

        // Pending (Submitted) workflow -> blocked.
        var pendingWorkflow = new WorkflowSnapshot(
            Id: 901,
            CompanyId: 1,
            PolicyKey: IfrsReadinessService.PolicyActivateWorkflowPolicyKey,
            SubjectType: IfrsReadinessService.PolicyActivateWorkflowSubjectType,
            SubjectId: 55,
            State: WorkflowState.Submitted,
            Amount: 0m,
            MakerUserId: 100,
            PayloadVersion: binding.PayloadVersion,
            PayloadHash: binding.PayloadHash,
            CurrentStepSequence: 1,
            RequireMakerCheckerSeparation: true,
            Steps: [],
            RowVersion: rowVersion);
        var pendingService = new IfrsReadinessService(
            new RecordingIfrsReadinessStore { PolicyWorkflowContext = context },
            new WorkflowApprovalGate(new StubWorkflowStore(policyDef, pendingWorkflow)));
        var pendingEx = await Assert.ThrowsAsync<IfrsDomainException>(() =>
            pendingService.ActivatePolicyVersionAsync(
                Actor(PermissionKeys.IfrsActivate),
                new ActivatePolicyVersionCommand(55, Guid.NewGuid(), rowVersionBase64),
                ct));
        Assert.Equal(IfrsReadinessService.WorkflowApprovalRequiredErrorCode, pendingEx.ErrorCode);

        // Stale workflow (mismatched PayloadHash) -> blocked.
        var staleWorkflow = pendingWorkflow with
        {
            Id = 902,
            State = WorkflowState.Approved,
            PayloadHash = new string('0', 64)
        };
        var staleService = new IfrsReadinessService(
            new RecordingIfrsReadinessStore { PolicyWorkflowContext = context },
            new WorkflowApprovalGate(new StubWorkflowStore(policyDef, staleWorkflow)));
        var staleEx = await Assert.ThrowsAsync<IfrsDomainException>(() =>
            staleService.ActivatePolicyVersionAsync(
                Actor(PermissionKeys.IfrsActivate),
                new ActivatePolicyVersionCommand(55, Guid.NewGuid(), rowVersionBase64),
                ct));
        Assert.Equal(IfrsReadinessService.WorkflowApprovalRequiredErrorCode, staleEx.ErrorCode);

        // Approved workflow with matching RowVersion binding -> succeeds and passes workflow ID to store.
        var approvedWorkflow = pendingWorkflow with
        {
            Id = 903,
            State = WorkflowState.Approved,
            Steps =
            [
                new WorkflowStepSnapshot(
                    1,
                    PermissionKeys.WorkflowApproveSupervisor,
                    WorkflowDecisionKind.Approve,
                    200,
                    null,
                    DateTime.UtcNow,
                    "Approved")
            ]
        };
        var approvingStore = new RecordingIfrsReadinessStore { PolicyWorkflowContext = context };
        var approvingService = new IfrsReadinessService(
            approvingStore,
            new WorkflowApprovalGate(new StubWorkflowStore(policyDef, approvedWorkflow)));

        var activated = await approvingService.ActivatePolicyVersionAsync(
            Actor(PermissionKeys.IfrsActivate),
            new ActivatePolicyVersionCommand(55, Guid.NewGuid(), rowVersionBase64),
            ct);

        Assert.Equal(PolicyVersionStatus.Active, activated.Status);
        Assert.Equal(903, approvingStore.LastPolicyWorkflowRequestId);
    }

    [Fact]
    public async Task MappingActivationEnforcesWorkflowApprovalGateWhenPolicyIsActive()
    {
        var rowVersion = new byte[] { 0, 0, 0, 0, 0, 0, 0, 88 };
        var rowVersionBase64 = Convert.ToBase64String(rowVersion);
        var context = new MappingActivationWorkflowContext(
            ReportMappingVersionId: 77,
            MappingCode: "IFRS-MAP-2026",
            EntityProfile: IfrsEntityReportingProfile.GeneralCommercialSme,
            VersionNumber: 1,
            EffectiveFrom: new DateOnly(2026, 1, 1),
            EffectiveTo: null,
            Status: ReportMappingVersionStatus.Draft,
            RowVersion: rowVersion);
        var binding = IfrsReadinessService.BuildMappingActivationWorkflowBinding(context);
        var policyDef = ActivePolicyDefinition(
            IfrsReadinessService.MappingActivateWorkflowPolicyKey,
            IfrsReadinessService.MappingActivateWorkflowSubjectType);
        var ct = TestContext.Current.CancellationToken;

        // Missing workflow -> blocked.
        var missingService = new IfrsReadinessService(
            new RecordingIfrsReadinessStore { MappingWorkflowContext = context },
            new WorkflowApprovalGate(new StubWorkflowStore(policyDef, null)));
        var missingEx = await Assert.ThrowsAsync<IfrsDomainException>(() =>
            missingService.ActivateReportMappingVersionAsync(
                Actor(PermissionKeys.IfrsActivate),
                new ActivateReportMappingVersionCommand(77, 10, Guid.NewGuid(), rowVersionBase64),
                ct));
        Assert.Equal(IfrsReadinessService.WorkflowApprovalRequiredErrorCode, missingEx.ErrorCode);

        // Stale workflow -> blocked.
        var staleWorkflow = new WorkflowSnapshot(
            Id: 911,
            CompanyId: 1,
            PolicyKey: IfrsReadinessService.MappingActivateWorkflowPolicyKey,
            SubjectType: IfrsReadinessService.MappingActivateWorkflowSubjectType,
            SubjectId: 77,
            State: WorkflowState.Approved,
            Amount: 0m,
            MakerUserId: 100,
            PayloadVersion: binding.PayloadVersion,
            PayloadHash: new string('f', 64),
            CurrentStepSequence: 1,
            RequireMakerCheckerSeparation: true,
            Steps: [],
            RowVersion: rowVersion);
        var staleService = new IfrsReadinessService(
            new RecordingIfrsReadinessStore { MappingWorkflowContext = context },
            new WorkflowApprovalGate(new StubWorkflowStore(policyDef, staleWorkflow)));
        var staleEx = await Assert.ThrowsAsync<IfrsDomainException>(() =>
            staleService.ActivateReportMappingVersionAsync(
                Actor(PermissionKeys.IfrsActivate),
                new ActivateReportMappingVersionCommand(77, 10, Guid.NewGuid(), rowVersionBase64),
                ct));
        Assert.Equal(IfrsReadinessService.WorkflowApprovalRequiredErrorCode, staleEx.ErrorCode);

        // Approved workflow -> succeeds and passes workflow ID to store.
        var approvedWorkflow = staleWorkflow with
        {
            Id = 912,
            PayloadHash = binding.PayloadHash,
            Steps =
            [
                new WorkflowStepSnapshot(
                    1,
                    PermissionKeys.WorkflowApproveSupervisor,
                    WorkflowDecisionKind.Approve,
                    200,
                    null,
                    DateTime.UtcNow,
                    "Approved")
            ]
        };
        var approvingStore = new RecordingIfrsReadinessStore { MappingWorkflowContext = context };
        var approvingService = new IfrsReadinessService(
            approvingStore,
            new WorkflowApprovalGate(new StubWorkflowStore(policyDef, approvedWorkflow)));

        var activated = await approvingService.ActivateReportMappingVersionAsync(
            Actor(PermissionKeys.IfrsActivate),
            new ActivateReportMappingVersionCommand(77, 10, Guid.NewGuid(), rowVersionBase64),
            ct);

        Assert.Equal(ReportMappingVersionStatus.Active, activated.Status);
        Assert.Equal(912, approvingStore.LastMappingWorkflowRequestId);
    }

    [Fact]
    public async Task WorkspaceSummaryAlwaysIncludesStatutoryClaimDisclaimer()
    {
        var store = new RecordingIfrsReadinessStore();
        var service = new IfrsReadinessService(store);

        var summary = await service.GetWorkspaceSummaryAsync(
            Actor(PermissionKeys.IfrsView),
            fiscalYearId: 1,
            asOfDate: new DateOnly(2026, 6, 15),
            TestContext.Current.CancellationToken);

        Assert.False(string.IsNullOrWhiteSpace(summary.LegalClaimDisclaimer));
        Assert.Equal(IfrsReadinessService.LegalClaimDisclaimer, summary.LegalClaimDisclaimer);
        Assert.Contains("PR-IFRS", summary.LegalClaimDisclaimer, StringComparison.Ordinal);
        Assert.Equal(IfrsReadinessService.LegalClaimDisclaimer, store.LastPassedLegalDisclaimer);
    }

    private static IfrsReadinessActor Actor(params string[] permissions) =>
        new(
            UserId: 10,
            CompanyId: 1,
            Permissions: new HashSet<string>(permissions, StringComparer.Ordinal),
            ClientMachine: "unit-test-host");

    private static WorkflowPolicyDefinition ActivePolicyDefinition(string policyKey, string subjectType) =>
        new(
            policyKey,
            subjectType,
            RequireMakerCheckerSeparation: true,
            [
                new WorkflowThresholdRoute(
                    0m,
                    null,
                    [new WorkflowApprovalStepDefinition(1, PermissionKeys.WorkflowApproveSupervisor)])
            ]);

    private sealed class RecordingIfrsReadinessStore : IIfrsReadinessStore
    {
        public PolicyActivationWorkflowContext? PolicyWorkflowContext { get; init; }
        public MappingActivationWorkflowContext? MappingWorkflowContext { get; init; }
        public long? LastPolicyWorkflowRequestId { get; private set; }
        public long? LastMappingWorkflowRequestId { get; private set; }
        public string? LastPassedLegalDisclaimer { get; private set; }

        public Task<IfrsWorkspaceSummaryDto> GetWorkspaceSummaryAsync(
            long companyId,
            long? fiscalYearId,
            DateOnly asOfDate,
            string legalClaimDisclaimer,
            CancellationToken cancellationToken)
        {
            LastPassedLegalDisclaimer = legalClaimDisclaimer;
            return Task.FromResult(new IfrsWorkspaceSummaryDto(
                CompanyId: companyId,
                AsOfDate: asOfDate,
                FiscalYearId: fiscalYearId,
                FiscalYearCode: "FY2026",
                LegalClaimDisclaimer: legalClaimDisclaimer,
                Policies: [],
                ReportMappings: [],
                LatestAuthorityVerifications: [],
                ProductionActivationGate: new ProductionActivationGateDto(
                    asOfDate,
                    ProductionActivationGateStatus.Blocked,
                    false,
                    null,
                    false,
                    false,
                    IfrsReadinessRules.MandatoryAuthorityCodes,
                    ["Blocked"]),
                Ifrs18Assessment: null));
        }

        public Task<IReadOnlyList<AccountingPolicyVersionDto>> ListPolicyVersionsAsync(
            long companyId,
            string? policyCode,
            IfrsEntityReportingProfile? entityProfile,
            CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<AccountingPolicyVersionDto>>([]);

        public Task<AccountingPolicyVersionDto?> GetPolicyVersionAsync(
            long companyId,
            long policyVersionId,
            CancellationToken cancellationToken) =>
            Task.FromResult<AccountingPolicyVersionDto?>(null);

        public Task<PolicyActivationWorkflowContext?> GetPolicyActivationWorkflowContextAsync(
            long companyId,
            long policyVersionId,
            CancellationToken cancellationToken) =>
            Task.FromResult(PolicyWorkflowContext);

        public Task<AccountingPolicyVersionDto> CreatePolicyVersionDraftAsync(
            long companyId,
            CreatePolicyVersionDraftCommand command,
            long userId,
            DateTimeOffset occurredAtUtc,
            string? clientMachine,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<AccountingPolicyVersionDto> UpdatePolicyVersionDraftAsync(
            long companyId,
            UpdatePolicyVersionDraftCommand command,
            long userId,
            DateTimeOffset occurredAtUtc,
            string? clientMachine,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<AccountingPolicyVersionDto> ActivatePolicyVersionAsync(
            long companyId,
            ActivatePolicyVersionCommand command,
            long? resolvedWorkflowRequestId,
            long userId,
            DateTimeOffset occurredAtUtc,
            string? clientMachine,
            CancellationToken cancellationToken)
        {
            LastPolicyWorkflowRequestId = resolvedWorkflowRequestId;
            return Task.FromResult(new AccountingPolicyVersionDto(
                Id: command.PolicyVersionId,
                CompanyId: companyId,
                PolicyCode: PolicyWorkflowContext?.PolicyCode ?? "POL-TEST",
                Title: "Policy",
                Scope: AccountingPolicyScope.PropertyPlantAndEquipment,
                EntityProfile: PolicyWorkflowContext?.EntityProfile ?? IfrsEntityReportingProfile.GeneralCommercialSme,
                StandardReference: "IAS 16",
                StandardVersion: "2026",
                VersionNumber: PolicyWorkflowContext?.VersionNumber ?? 1,
                EffectiveFrom: PolicyWorkflowContext?.EffectiveFrom ?? new DateOnly(2026, 1, 1),
                EffectiveTo: PolicyWorkflowContext?.EffectiveTo,
                ApprovedTreatment: "Cost Model",
                ReportMappingImpact: "Maps to PPE",
                ReviewerReference: command.ReviewerReference,
                Status: PolicyVersionStatus.Active,
                WorkflowApprovalRequestId: resolvedWorkflowRequestId,
                CreatedByUserId: userId,
                CreatedAtUtc: occurredAtUtc,
                ActivatedByUserId: userId,
                ActivatedAtUtc: occurredAtUtc,
                SupersededAtUtc: null,
                RowVersion: command.RowVersion));
        }

        public Task<AccountingPolicyVersionDto?> ResolveEffectivePolicyAsync(
            long companyId,
            string policyCode,
            IfrsEntityReportingProfile entityProfile,
            DateOnly asOfDate,
            CancellationToken cancellationToken) =>
            Task.FromResult<AccountingPolicyVersionDto?>(null);

        public Task<IReadOnlyList<ReportMappingVersionDto>> ListReportMappingVersionsAsync(
            long companyId,
            string? mappingCode,
            CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<ReportMappingVersionDto>>([]);

        public Task<ReportMappingVersionDto?> GetReportMappingVersionAsync(
            long companyId,
            long reportMappingVersionId,
            CancellationToken cancellationToken) =>
            Task.FromResult<ReportMappingVersionDto?>(null);

        public Task<MappingActivationWorkflowContext?> GetMappingActivationWorkflowContextAsync(
            long companyId,
            long reportMappingVersionId,
            CancellationToken cancellationToken) =>
            Task.FromResult(MappingWorkflowContext);

        public Task<ReportMappingVersionDto> CreateReportMappingVersionDraftAsync(
            long companyId,
            CreateReportMappingVersionDraftCommand command,
            long userId,
            DateTimeOffset occurredAtUtc,
            string? clientMachine,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<ReportMappingCompletenessResultDto> EvaluateReportMappingCompletenessAsync(
            long companyId,
            long reportMappingVersionId,
            long fiscalYearId,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<ReportMappingVersionDto> ActivateReportMappingVersionAsync(
            long companyId,
            ActivateReportMappingVersionCommand command,
            long? resolvedWorkflowRequestId,
            long userId,
            DateTimeOffset occurredAtUtc,
            string? clientMachine,
            CancellationToken cancellationToken)
        {
            LastMappingWorkflowRequestId = resolvedWorkflowRequestId;
            return Task.FromResult(new ReportMappingVersionDto(
                Id: command.ReportMappingVersionId,
                CompanyId: companyId,
                MappingCode: MappingWorkflowContext?.MappingCode ?? "MAP-TEST",
                NameEn: "Mapping",
                NameAr: "ربط",
                EntityProfile: MappingWorkflowContext?.EntityProfile ?? IfrsEntityReportingProfile.GeneralCommercialSme,
                VersionNumber: MappingWorkflowContext?.VersionNumber ?? 1,
                EffectiveFrom: MappingWorkflowContext?.EffectiveFrom ?? new DateOnly(2026, 1, 1),
                EffectiveTo: MappingWorkflowContext?.EffectiveTo,
                Status: ReportMappingVersionStatus.Active,
                CompletenessSha256: new string('a', 64),
                ReviewerReference: command.ReviewerReference,
                WorkflowApprovalRequestId: resolvedWorkflowRequestId,
                CreatedByUserId: userId,
                CreatedAtUtc: occurredAtUtc,
                ActivatedByUserId: userId,
                ActivatedAtUtc: occurredAtUtc,
                RowVersion: command.RowVersion,
                Lines: [],
                AccountMappings: []));
        }

        public Task<IReadOnlyList<IfrsAuthorityVerificationDto>> ListAuthorityVerificationsAsync(
            long companyId,
            DateOnly evaluationDate,
            string? authorityCode,
            CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<IfrsAuthorityVerificationDto>>([]);

        public Task<IfrsAuthorityVerificationDto> RecordAuthorityVerificationAsync(
            long companyId,
            RecordAuthorityVerificationCommand command,
            DateOnly evaluationDate,
            long userId,
            DateTimeOffset occurredAtUtc,
            string? clientMachine,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<ProductionActivationGateDto> EvaluateProductionActivationGateAsync(
            long companyId,
            DateOnly asOfDate,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<Ifrs18ReadinessAssessmentDto?> GetIfrs18ReadinessAssessmentAsync(
            long companyId,
            long fiscalYearId,
            CancellationToken cancellationToken) =>
            Task.FromResult<Ifrs18ReadinessAssessmentDto?>(null);

        public Task<Ifrs18ReadinessAssessmentDto> SaveIfrs18ReadinessAssessmentAsync(
            long companyId,
            SaveIfrs18ReadinessAssessmentCommand command,
            long userId,
            DateTimeOffset occurredAtUtc,
            string? clientMachine,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }

    private sealed class StubWorkflowStore(
        WorkflowPolicyDefinition? policyDefinition,
        WorkflowSnapshot? latestWorkflow) : IWorkflowStore
    {
        public Task<WorkflowPolicyDefinition?> GetEffectivePolicyAsync(
            long companyId,
            string policyKey,
            DateTime occurredAtUtc,
            CancellationToken cancellationToken) =>
            Task.FromResult(policyDefinition);

        public Task<WorkflowSnapshot?> GetAsync(
            long companyId,
            long workflowId,
            CancellationToken cancellationToken) =>
            Task.FromResult(latestWorkflow);

        public Task<WorkflowSnapshot?> FindLatestBySubjectAsync(
            long companyId,
            string policyKey,
            string subjectType,
            long subjectId,
            CancellationToken cancellationToken) =>
            Task.FromResult(latestWorkflow);

        public Task<IReadOnlyList<WorkflowSnapshot>> ListSubmittedAsync(
            long companyId,
            int limit,
            CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<WorkflowSnapshot>>([]);

        public Task<WorkflowDelegationSnapshot?> FindDelegationAsync(
            long companyId,
            long delegateUserId,
            string requiredPermission,
            DateTime occurredAtUtc,
            CancellationToken cancellationToken) =>
            Task.FromResult<WorkflowDelegationSnapshot?>(null);

        public Task<WorkflowStoreWriteResult> SubmitAsync(
            long companyId,
            Guid correlationId,
            DateTime occurredAtUtc,
            WorkflowSubmissionMutation mutation,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<WorkflowStoreWriteResult> DecideAsync(
            long companyId,
            long workflowId,
            Guid correlationId,
            WorkflowDecisionMutation mutation,
            byte[] expectedRowVersion,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<WorkflowStoreWriteResult> OverrideAsync(
            long companyId,
            long workflowId,
            Guid correlationId,
            WorkflowOverrideMutation mutation,
            byte[] expectedRowVersion,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }
}
