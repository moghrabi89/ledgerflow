using LedgerFlow.Domain.Accounting;
using LedgerFlow.Domain.Ifrs;

namespace LedgerFlow.Domain.Tests.Ifrs;

public sealed class IfrsReadinessRulesTests
{
    private static AccountingPolicyVersionSpec CreateValidPolicySpec(
        string policyCode = "POL-IAS16-PPE",
        AccountingPolicyScope scope = AccountingPolicyScope.PropertyPlantAndEquipment,
        IfrsEntityReportingProfile entityProfile = IfrsEntityReportingProfile.GeneralCommercialSme,
        DateOnly? effectiveFrom = null,
        DateOnly? effectiveTo = null,
        string approvedTreatment = "Cost Model with straight-line depreciation and IAS 36 impairment testing.",
        PolicyVersionStatus status = PolicyVersionStatus.Active,
        int versionNumber = 1) =>
        new(
            PolicyCode: policyCode,
            Title: "Property, Plant and Equipment Measurement Policy",
            Scope: scope,
            EntityProfile: entityProfile,
            StandardReference: "IAS 16",
            StandardVersion: "2026",
            EffectiveFrom: effectiveFrom ?? new DateOnly(2026, 1, 1),
            EffectiveTo: effectiveTo,
            ApprovedTreatment: approvedTreatment,
            ReportMappingImpact: "Maps gross cost and accumulated depreciation to BS-PPE-NET.",
            ReviewerReference: "PR-IFRS-2026-001",
            Status: status,
            VersionNumber: versionNumber);

    private static IReadOnlyList<AuthorityVerificationInput> CreateValidAuthorities(DateOnly reviewDueDate) =>
    [
        new AuthorityVerificationInput(
            AuthorityCode: "IFRS-2026",
            SourceTitle: "IFRS Accounting Standards 2026 Bound Volume",
            VerifiedAtUtc: new DateTimeOffset(2026, 1, 15, 9, 0, 0, TimeSpan.Zero),
            NextReviewDueDate: reviewDueDate,
            EvidenceReference: "EV-IFRS-2026-01",
            HasConflict: false),
        new AuthorityVerificationInput(
            AuthorityCode: "IFRS-JORDAN",
            SourceTitle: "Jordan JACPA and Companies Law IFRS Adoption Notice",
            VerifiedAtUtc: new DateTimeOffset(2026, 1, 15, 9, 15, 0, TimeSpan.Zero),
            NextReviewDueDate: reviewDueDate,
            EvidenceReference: "EV-JO-IFRS-01",
            HasConflict: false),
        new AuthorityVerificationInput(
            AuthorityCode: "JO-JSC-IFRS18",
            SourceTitle: "Jordan Securities Commission IFRS 18 Transition Guidance",
            VerifiedAtUtc: new DateTimeOffset(2026, 1, 15, 9, 30, 0, TimeSpan.Zero),
            NextReviewDueDate: reviewDueDate,
            EvidenceReference: "EV-JSC-18-01",
            HasConflict: false)
    ];

    [Fact]
    public void ValidatePolicyVersionSucceedsForValidNonOverlappingPolicy()
    {
        var spec = CreateValidPolicySpec(
            effectiveFrom: new DateOnly(2027, 1, 1),
            effectiveTo: null,
            versionNumber: 2);

        IReadOnlyList<ExistingPolicyInterval> existing =
        [
            new ExistingPolicyInterval(
                PolicyVersionId: 10,
                PolicyCode: "POL-IAS16-PPE",
                VersionNumber: 1,
                EffectiveFrom: new DateOnly(2026, 1, 1),
                EffectiveTo: new DateOnly(2026, 12, 31),
                Status: PolicyVersionStatus.Superseded,
                EntityProfile: IfrsEntityReportingProfile.GeneralCommercialSme)
        ];

        IfrsReadinessRules.ValidatePolicyVersion(spec, existing);
    }

    [Fact]
    public void ValidatePolicyVersionRejectsExactBoundaryDateOverlap()
    {
        var spec = CreateValidPolicySpec(
            effectiveFrom: new DateOnly(2026, 12, 31),
            effectiveTo: new DateOnly(2027, 12, 31),
            versionNumber: 2);

        IReadOnlyList<ExistingPolicyInterval> existing =
        [
            new ExistingPolicyInterval(
                PolicyVersionId: 10,
                PolicyCode: "POL-IAS16-PPE",
                VersionNumber: 1,
                EffectiveFrom: new DateOnly(2026, 1, 1),
                EffectiveTo: new DateOnly(2026, 12, 31),
                Status: PolicyVersionStatus.Active,
                EntityProfile: IfrsEntityReportingProfile.GeneralCommercialSme)
        ];

        var ex = Assert.Throws<IfrsDomainException>(() =>
            IfrsReadinessRules.ValidatePolicyVersion(spec, existing));

        Assert.Equal(IfrsReadinessRules.OverlappingPolicyEffectiveRangeErrorCode, ex.ErrorCode);
    }

    [Fact]
    public void ValidatePolicyVersionRejectsOverlapWithOpenEndedActivePolicy()
    {
        var spec = CreateValidPolicySpec(
            effectiveFrom: new DateOnly(2027, 1, 1),
            effectiveTo: null,
            versionNumber: 2);

        IReadOnlyList<ExistingPolicyInterval> existing =
        [
            new ExistingPolicyInterval(
                PolicyVersionId: 10,
                PolicyCode: "POL-IAS16-PPE",
                VersionNumber: 1,
                EffectiveFrom: new DateOnly(2026, 1, 1),
                EffectiveTo: null,
                Status: PolicyVersionStatus.Active)
        ];

        var ex = Assert.Throws<IfrsDomainException>(() =>
            IfrsReadinessRules.ValidatePolicyVersion(spec, existing));

        Assert.Equal(IfrsReadinessRules.OverlappingPolicyEffectiveRangeErrorCode, ex.ErrorCode);
    }

    [Fact]
    public void ValidatePolicyVersionAllowsSameDatesForDifferentEntityProfileOrExcludedVersion()
    {
        var spec = CreateValidPolicySpec(
            entityProfile: IfrsEntityReportingProfile.PublicShareholdingJsc,
            effectiveFrom: new DateOnly(2026, 1, 1),
            effectiveTo: null,
            versionNumber: 1);

        IReadOnlyList<ExistingPolicyInterval> existing =
        [
            new ExistingPolicyInterval(
                PolicyVersionId: 10,
                PolicyCode: "POL-IAS16-PPE",
                VersionNumber: 1,
                EffectiveFrom: new DateOnly(2026, 1, 1),
                EffectiveTo: null,
                Status: PolicyVersionStatus.Active,
                EntityProfile: IfrsEntityReportingProfile.GeneralCommercialSme)
        ];

        IfrsReadinessRules.ValidatePolicyVersion(spec, existing);

        var sameProfileSpec = CreateValidPolicySpec(
            entityProfile: IfrsEntityReportingProfile.GeneralCommercialSme,
            effectiveFrom: new DateOnly(2026, 1, 1),
            effectiveTo: new DateOnly(2026, 12, 31),
            versionNumber: 1);

        IfrsReadinessRules.ValidatePolicyVersion(sameProfileSpec, existing, excludePolicyVersionId: 10);
    }

    [Fact]
    public void ValidatePolicyVersionRejectsEffectiveToBeforeEffectiveFrom()
    {
        var spec = CreateValidPolicySpec(
            effectiveFrom: new DateOnly(2026, 6, 1),
            effectiveTo: new DateOnly(2026, 5, 31));

        var ex = Assert.Throws<IfrsDomainException>(() =>
            IfrsReadinessRules.ValidatePolicyVersion(spec, []));

        Assert.Equal(IfrsReadinessRules.InvalidEffectiveDateRangeErrorCode, ex.ErrorCode);
    }

    [Fact]
    public void ValidatePolicyVersionRejectsMissingRequiredFields()
    {
        var blankCode = CreateValidPolicySpec(policyCode: "   ");
        var ex = Assert.Throws<IfrsDomainException>(() =>
            IfrsReadinessRules.ValidatePolicyVersion(blankCode, []));

        Assert.Equal(IfrsReadinessRules.InvalidInputErrorCode, ex.ErrorCode);
    }

    [Fact]
    public void ValidatePolicyVersionRejectsPpeRevaluationModelClaim()
    {
        var spec = CreateValidPolicySpec(
            scope: AccountingPolicyScope.PropertyPlantAndEquipment,
            approvedTreatment: "Subsequent measurement uses RevaluationModel at fair value.");

        var ex = Assert.Throws<IfrsDomainException>(() =>
            IfrsReadinessRules.ValidatePolicyVersion(spec, []));

        Assert.Equal(IfrsReadinessRules.UnsupportedSubledgerTreatmentErrorCode, ex.ErrorCode);
    }

    [Fact]
    public void ValidatePolicyVersionRejectsInventoryLifoClaim()
    {
        var spec = CreateValidPolicySpec(
            policyCode: "POL-IAS2-INV",
            scope: AccountingPolicyScope.Inventories,
            approvedTreatment: "Inventory cost formula uses LIFO valuation.");

        var ex = Assert.Throws<IfrsDomainException>(() =>
            IfrsReadinessRules.ValidatePolicyVersion(spec, []));

        Assert.Equal(IfrsReadinessRules.UnsupportedSubledgerTreatmentErrorCode, ex.ErrorCode);
    }

    [Fact]
    public void ValidatePolicyVersionAllowsInventoryWeightedAverageAndFifo()
    {
        var weightedAverage = CreateValidPolicySpec(
            policyCode: "POL-IAS2-INV",
            scope: AccountingPolicyScope.Inventories,
            approvedTreatment: "Weighted Average and FIFO at lower of cost and NRV.");

        IfrsReadinessRules.ValidatePolicyVersion(weightedAverage, []);
    }

    [Fact]
    public void ResolveEffectivePolicyVersionReturnsExactHistoricalVersionForAsOfDate()
    {
        IReadOnlyList<ExistingPolicyInterval> versions =
        [
            new ExistingPolicyInterval(
                PolicyVersionId: 1,
                PolicyCode: "POL-IAS1-PRES",
                VersionNumber: 1,
                EffectiveFrom: new DateOnly(2025, 1, 1),
                EffectiveTo: new DateOnly(2026, 12, 31),
                Status: PolicyVersionStatus.Superseded),
            new ExistingPolicyInterval(
                PolicyVersionId: 2,
                PolicyCode: "POL-IAS1-PRES",
                VersionNumber: 2,
                EffectiveFrom: new DateOnly(2027, 1, 1),
                EffectiveTo: null,
                Status: PolicyVersionStatus.Active),
            new ExistingPolicyInterval(
                PolicyVersionId: 3,
                PolicyCode: "POL-IAS1-PRES",
                VersionNumber: 3,
                EffectiveFrom: new DateOnly(2026, 1, 1),
                EffectiveTo: null,
                Status: PolicyVersionStatus.Draft)
        ];

        var priorPeriod = IfrsReadinessRules.ResolveEffectivePolicyVersion(
            "POL-IAS1-PRES",
            new DateOnly(2026, 12, 31),
            versions);
        var currentPeriod = IfrsReadinessRules.ResolveEffectivePolicyVersion(
            "POL-IAS1-PRES",
            new DateOnly(2027, 1, 1),
            versions);
        var beforeHistory = IfrsReadinessRules.ResolveEffectivePolicyVersion(
            "POL-IAS1-PRES",
            new DateOnly(2024, 12, 31),
            versions);

        Assert.NotNull(priorPeriod);
        Assert.Equal(1, priorPeriod.VersionNumber);
        Assert.NotNull(currentPeriod);
        Assert.Equal(2, currentPeriod.VersionNumber);
        Assert.Null(beforeHistory);
    }

    [Fact]
    public void ResolveEffectivePolicyVersionThrowsWhenMultipleVersionsOverlapSameDate()
    {
        IReadOnlyList<ExistingPolicyInterval> conflicting =
        [
            new ExistingPolicyInterval(1, "POL-IAS2-INV", 1, new DateOnly(2026, 1, 1), null, PolicyVersionStatus.Active),
            new ExistingPolicyInterval(2, "POL-IAS2-INV", 2, new DateOnly(2026, 6, 1), null, PolicyVersionStatus.Superseded)
        ];

        var ex = Assert.Throws<IfrsDomainException>(() =>
            IfrsReadinessRules.ResolveEffectivePolicyVersion("POL-IAS2-INV", new DateOnly(2026, 7, 1), conflicting));

        Assert.Equal(IfrsReadinessRules.PolicyResolutionConflictErrorCode, ex.ErrorCode);
    }

    [Fact]
    public void EvaluateReportMappingCompletenessSucceedsWhenAllActiveAccountsMapped()
    {
        IReadOnlyList<ReportMappingLineSpec> lines =
        [
            new("BS-CASH", ReportStatementKind.StatementOfFinancialPosition, "CURRENT_ASSETS", 10, "Cash and Cash Equivalents", "النقد وما في حكمه", AccountClass.Asset, false, "POL-IAS1-PRES"),
            new("BS-PPE", ReportStatementKind.StatementOfFinancialPosition, "NON_CURRENT_ASSETS", 20, "Property, Plant and Equipment", "الممتلكات والآلات والمعدات", AccountClass.Asset, true, "POL-IAS16-PPE"),
            new("PL-REV", ReportStatementKind.StatementOfProfitOrLossAndOci, "REVENUE", 10, "Revenue from Contracts", "الإيرادات", AccountClass.Revenue, true, "POL-IFRS15-REV")
        ];

        IReadOnlyList<ReportAccountMappingSpec> mappings =
        [
            new(101, "1110", AccountClass.Asset, true, "BS-CASH", 1500.000m, 0m),
            new(102, "1210", AccountClass.Asset, true, "BS-PPE", 5000.000m, 0m),
            new(103, "1219", AccountClass.Asset, true, "BS-PPE", 0m, 1250.500m),
            new(401, "4100", AccountClass.Revenue, true, "PL-REV", 0m, 6000.000m),
            new(402, "4190", AccountClass.Revenue, true, "PL-REV", 750.500m, 0m)
        ];

        IReadOnlyList<AccountBalanceSnapshotForMapping> snapshots =
        [
            new(100, "1000", "Assets Header", AccountClass.Asset, false, 6500.000m, 1250.500m),
            new(101, "1110", "Cash", AccountClass.Asset, true, 1500.000m, 0m),
            new(102, "1210", "Equipment Cost", AccountClass.Asset, true, 5000.000m, 0m),
            new(103, "1219", "Accumulated Depreciation", AccountClass.Asset, true, 0m, 1250.500m),
            new(401, "4100", "Product Sales", AccountClass.Revenue, true, 0m, 6000.000m),
            new(402, "4190", "Sales Returns", AccountClass.Revenue, true, 750.500m, 0m),
            new(599, "5999", "Dormant Expense", AccountClass.Expense, true, 0m, 0m)
        ];

        var result = IfrsReadinessRules.EvaluateReportMappingCompleteness(
            lines,
            mappings,
            snapshots,
            ["POL-IAS1-PRES", "POL-IAS16-PPE", "POL-IFRS15-REV"]);

        Assert.True(result.IsComplete);
        Assert.Equal(5, result.MappedAccountCount);
        Assert.Equal(0, result.UnmappedNonZeroAccountCount);
        Assert.Equal(0, result.DuplicateAccountCount);
        Assert.Equal(7250.500m, result.TotalMappedDebit);
        Assert.Equal(7250.500m, result.TotalMappedCredit);
        Assert.Empty(result.Issues);
        Assert.Equal(64, result.ContentSha256.Length);
        Assert.NotNull(result.LineSignedBalances);
        Assert.Equal(1500.000m, result.LineSignedBalances["BS-CASH"]);
        Assert.Equal(3749.500m, result.LineSignedBalances["BS-PPE"]);
        Assert.Equal(5249.500m, result.LineSignedBalances["PL-REV"]);
    }

    [Fact]
    public void EvaluateReportMappingCompletenessBlocksUnmappedNonZeroPostingAccount()
    {
        IReadOnlyList<ReportMappingLineSpec> lines =
        [
            new("BS-CASH", ReportStatementKind.StatementOfFinancialPosition, "CURRENT_ASSETS", 10, "Cash", null, AccountClass.Asset, false, null)
        ];

        IReadOnlyList<ReportAccountMappingSpec> mappings =
        [
            new(101, "1110", AccountClass.Asset, true, "BS-CASH", 1000.000m, 0m)
        ];

        IReadOnlyList<AccountBalanceSnapshotForMapping> snapshots =
        [
            new(101, "1110", "Cash", AccountClass.Asset, true, 1000.000m, 0m),
            new(201, "2110", "Accounts Payable", AccountClass.Liability, true, 0m, 1000.000m)
        ];

        var result = IfrsReadinessRules.EvaluateReportMappingCompleteness(
            lines,
            mappings,
            snapshots,
            []);

        Assert.False(result.IsComplete);
        Assert.Equal(1, result.UnmappedNonZeroAccountCount);
        var issue = Assert.Single(result.Issues);
        Assert.Equal(IfrsReadinessRules.UnmappedActiveAccountIssueCode, issue.Code);
        Assert.Equal(201, issue.AccountId);
        Assert.True(issue.IsBlocker);
    }

    [Fact]
    public void EvaluateReportMappingCompletenessDetectsDuplicateNonPostingClassMismatchAndOrphanPolicy()
    {
        IReadOnlyList<ReportMappingLineSpec> lines =
        [
            new("BS-CASH", ReportStatementKind.StatementOfFinancialPosition, "CURRENT_ASSETS", 10, "Cash", null, AccountClass.Asset, false, "POL-MISSING")
        ];

        IReadOnlyList<ReportAccountMappingSpec> mappings =
        [
            new(101, "1110", AccountClass.Asset, true, "BS-CASH", 500m, 0m),
            new(101, "1110", AccountClass.Asset, true, "BS-CASH", 500m, 0m),
            new(100, "1000", AccountClass.Asset, false, "BS-CASH", 0m, 0m),
            new(201, "2110", AccountClass.Liability, true, "BS-CASH", 0m, 500m),
            new(301, "3100", AccountClass.Equity, true, "UNKNOWN-LINE", 0m, 200m)
        ];

        var result = IfrsReadinessRules.EvaluateReportMappingCompleteness(
            lines,
            mappings,
            [],
            ["POL-APPROVED"]);

        Assert.False(result.IsComplete);
        Assert.Equal(1, result.DuplicateAccountCount);
        Assert.Contains(result.Issues, i => i.Code == IfrsReadinessRules.OrphanPolicyLinkIssueCode && i.IsBlocker);
        Assert.Contains(result.Issues, i => i.Code == IfrsReadinessRules.DuplicateAccountMappingIssueCode && i.IsBlocker);
        Assert.Contains(result.Issues, i => i.Code == IfrsReadinessRules.NonPostingAccountMappedIssueCode && i.IsBlocker);
        Assert.Contains(result.Issues, i => i.Code == IfrsReadinessRules.AccountClassMismatchIssueCode && i.IsBlocker);
        Assert.Contains(result.Issues, i => i.Code == IfrsReadinessRules.UnknownMappingLineIssueCode && i.IsBlocker);
    }

    [Fact]
    public void EvaluateReportMappingCompletenessProducesDeterministicSha256IndependentOfInputOrder()
    {
        var lineA = new ReportMappingLineSpec("BS-CASH", ReportStatementKind.StatementOfFinancialPosition, "CA", 10, "Cash", null, AccountClass.Asset, false, null);
        var lineB = new ReportMappingLineSpec("BS-AR", ReportStatementKind.StatementOfFinancialPosition, "CA", 20, "Receivables", null, AccountClass.Asset, false, null);
        var mapA = new ReportAccountMappingSpec(101, "1110", AccountClass.Asset, true, "BS-CASH", 100m, 0m);
        var mapB = new ReportAccountMappingSpec(102, "1120", AccountClass.Asset, true, "BS-AR", 200m, 0m);

        var first = IfrsReadinessRules.EvaluateReportMappingCompleteness([lineA, lineB], [mapA, mapB], [], []);
        var second = IfrsReadinessRules.EvaluateReportMappingCompleteness([lineB, lineA], [mapB, mapA], [], []);

        Assert.Equal(first.ContentSha256, second.ContentSha256);
        Assert.Equal(64, first.ContentSha256.Length);
    }

    [Fact]
    public void EvaluateProductionActivationGateReturnsEligibleWhenAllMandatoryControlsPass()
    {
        var evaluationDate = new DateOnly(2026, 6, 30);
        var authorities = CreateValidAuthorities(reviewDueDate: new DateOnly(2026, 6, 30));

        var result = IfrsReadinessRules.EvaluateProductionActivationGate(
            evaluationDate: evaluationDate,
            authorities: authorities,
            prIfrsApproved: true,
            prIfrsReviewerEvidenceReference: "PR-IFRS-2026-APPROVED",
            hasActivePolicies: true,
            hasCompleteActiveMapping: true);

        Assert.Equal(ProductionActivationGateStatus.EligibleForProduction, result.Status);
        Assert.True(result.HasPrIfrsSignOff);
        Assert.Empty(result.StaleOrMissingAuthorities);
        Assert.Empty(result.BlockingReasons);
    }

    [Fact]
    public void EvaluateProductionActivationGateBlocksWhenAuthorityIsStaleAfterDueDate()
    {
        var dueDate = new DateOnly(2026, 6, 30);
        var authorities = CreateValidAuthorities(reviewDueDate: dueDate);

        var onDueDate = IfrsReadinessRules.EvaluateProductionActivationGate(
            evaluationDate: dueDate,
            authorities: authorities,
            prIfrsApproved: true,
            prIfrsReviewerEvidenceReference: "PR-IFRS-2026-APPROVED",
            hasActivePolicies: true,
            hasCompleteActiveMapping: true);

        var dayAfterDueDate = IfrsReadinessRules.EvaluateProductionActivationGate(
            evaluationDate: dueDate.AddDays(1),
            authorities: authorities,
            prIfrsApproved: true,
            prIfrsReviewerEvidenceReference: "PR-IFRS-2026-APPROVED",
            hasActivePolicies: true,
            hasCompleteActiveMapping: true);

        Assert.Equal(ProductionActivationGateStatus.EligibleForProduction, onDueDate.Status);
        Assert.Equal(ProductionActivationGateStatus.Blocked, dayAfterDueDate.Status);
        Assert.Equal(3, dayAfterDueDate.StaleOrMissingAuthorities.Count);
        Assert.Contains("IFRS-2026", dayAfterDueDate.StaleOrMissingAuthorities);
        Assert.Contains("IFRS-JORDAN", dayAfterDueDate.StaleOrMissingAuthorities);
        Assert.Contains("JO-JSC-IFRS18", dayAfterDueDate.StaleOrMissingAuthorities);
    }

    [Fact]
    public void EvaluateProductionActivationGateBlocksWhenAuthorityMissingConflictedOrPrIfrsMissing()
    {
        var evaluationDate = new DateOnly(2026, 6, 1);
        IReadOnlyList<AuthorityVerificationInput> authorities =
        [
            new("IFRS-2026", "IFRS 2026", new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero), new DateOnly(2026, 12, 31), "EV-1", HasConflict: true),
            new("IFRS-JORDAN", "Jordan IFRS", null, new DateOnly(2026, 12, 31), null, HasConflict: false)
        ];

        var result = IfrsReadinessRules.EvaluateProductionActivationGate(
            evaluationDate: evaluationDate,
            authorities: authorities,
            prIfrsApproved: false,
            prIfrsReviewerEvidenceReference: "   ",
            hasActivePolicies: false,
            hasCompleteActiveMapping: false);

        Assert.Equal(ProductionActivationGateStatus.Blocked, result.Status);
        Assert.False(result.HasPrIfrsSignOff);
        Assert.Equal(3, result.StaleOrMissingAuthorities.Count);
        Assert.Equal(6, result.BlockingReasons.Count);
    }

    [Fact]
    public void EvaluateIfrs18ReadinessEnforcesJanuaryFirst2027EffectiveDateBoundary()
    {
        var preEffective = IfrsReadinessRules.EvaluateIfrs18Readiness(new Ifrs18ReadinessInput(
            EntityProfile: IfrsEntityReportingProfile.GeneralCommercialSme,
            FiscalYearStartDate: new DateOnly(2026, 12, 31),
            PresentationStructureReviewed: false,
            MpmInventoryReviewed: false,
            MappingDeltaReviewed: false,
            ComparativeImpactReviewed: false,
            TransitionPlanReviewed: false,
            ReviewerReference: null));

        var onEffectiveDate = IfrsReadinessRules.EvaluateIfrs18Readiness(new Ifrs18ReadinessInput(
            EntityProfile: IfrsEntityReportingProfile.PublicShareholdingJsc,
            FiscalYearStartDate: new DateOnly(2027, 1, 1),
            PresentationStructureReviewed: true,
            MpmInventoryReviewed: true,
            MappingDeltaReviewed: true,
            ComparativeImpactReviewed: true,
            TransitionPlanReviewed: true,
            ReviewerReference: "PR-IFRS-18-001"));

        Assert.False(preEffective.IsIfrs18EffectiveForPeriod);
        Assert.False(preEffective.IsJscSupervisedProfile);
        Assert.Equal(0, preEffective.CompletedDimensions);
        Assert.Equal(5, preEffective.TotalDimensions);
        Assert.Equal(Ifrs18ReadinessStatus.NotStarted, preEffective.RecommendedStatus);
        Assert.Equal(5, preEffective.MissingItems.Count);

        Assert.True(onEffectiveDate.IsIfrs18EffectiveForPeriod);
        Assert.True(onEffectiveDate.IsJscSupervisedProfile);
        Assert.Equal(5, onEffectiveDate.CompletedDimensions);
        Assert.Equal(Ifrs18ReadinessStatus.ProfessionallyReviewed, onEffectiveDate.RecommendedStatus);
        Assert.Empty(onEffectiveDate.MissingItems);
    }

    [Fact]
    public void EvaluateIfrs18ReadinessComputesInAssessmentAndReadyForReviewStatuses()
    {
        var inAssessment = IfrsReadinessRules.EvaluateIfrs18Readiness(new Ifrs18ReadinessInput(
            EntityProfile: IfrsEntityReportingProfile.RegulatedFinancialInstitution,
            FiscalYearStartDate: new DateOnly(2027, 1, 1),
            PresentationStructureReviewed: true,
            MpmInventoryReviewed: true,
            MappingDeltaReviewed: false,
            ComparativeImpactReviewed: false,
            TransitionPlanReviewed: false,
            ReviewerReference: null));

        var readyForReview = IfrsReadinessRules.EvaluateIfrs18Readiness(new Ifrs18ReadinessInput(
            EntityProfile: IfrsEntityReportingProfile.NonProfitEntity,
            FiscalYearStartDate: new DateOnly(2027, 1, 1),
            PresentationStructureReviewed: true,
            MpmInventoryReviewed: true,
            MappingDeltaReviewed: true,
            ComparativeImpactReviewed: true,
            TransitionPlanReviewed: true,
            ReviewerReference: "  "));

        Assert.True(inAssessment.IsJscSupervisedProfile);
        Assert.Equal(2, inAssessment.CompletedDimensions);
        Assert.Equal(3, inAssessment.MissingItems.Count);
        Assert.Equal(Ifrs18ReadinessStatus.InAssessment, inAssessment.RecommendedStatus);

        Assert.False(readyForReview.IsJscSupervisedProfile);
        Assert.Equal(5, readyForReview.CompletedDimensions);
        Assert.Empty(readyForReview.MissingItems);
        Assert.Equal(Ifrs18ReadinessStatus.ReadyForReview, readyForReview.RecommendedStatus);
    }
}
