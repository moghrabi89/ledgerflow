using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using LedgerFlow.Domain.Accounting;
using LedgerFlow.Domain.Currencies;

namespace LedgerFlow.Domain.Ifrs;

public static class IfrsReadinessRules
{
    public static readonly DateOnly Ifrs18EffectiveDate = new(2027, 1, 1);

    public static readonly IReadOnlyList<string> MandatoryAuthorityCodes =
    [
        "IFRS-2026",
        "IFRS-JORDAN",
        "JO-JSC-IFRS18"
    ];

    public const string InvalidInputErrorCode = "IFRS_INVALID_INPUT";
    public const string InvalidEffectiveDateRangeErrorCode = "IFRS_INVALID_EFFECTIVE_DATE_RANGE";
    public const string OverlappingPolicyEffectiveRangeErrorCode = "IFRS_OVERLAPPING_POLICY_EFFECTIVE_RANGE";
    public const string UnsupportedSubledgerTreatmentErrorCode = "IFRS_UNSUPPORTED_SUBLEDGER_TREATMENT";
    public const string PolicyResolutionConflictErrorCode = "IFRS_POLICY_RESOLUTION_CONFLICT";

    public const string DuplicateAccountMappingIssueCode = "IFRS_DUPLICATE_ACCOUNT_MAPPING";
    public const string NonPostingAccountMappedIssueCode = "IFRS_NON_POSTING_ACCOUNT_MAPPED";
    public const string UnknownMappingLineIssueCode = "IFRS_UNKNOWN_MAPPING_LINE";
    public const string AccountClassMismatchIssueCode = "IFRS_ACCOUNT_CLASS_MISMATCH";
    public const string OrphanPolicyLinkIssueCode = "IFRS_ORPHAN_POLICY_LINK";
    public const string UnmappedActiveAccountIssueCode = "IFRS_UNMAPPED_ACTIVE_ACCOUNT";

    public static void ValidatePolicyVersion(
        AccountingPolicyVersionSpec spec,
        IReadOnlyList<ExistingPolicyInterval> existingIntervals,
        long? excludePolicyVersionId = null)
    {
        ArgumentNullException.ThrowIfNull(spec);
        ArgumentNullException.ThrowIfNull(existingIntervals);

        if (!Enum.IsDefined(spec.Scope))
        {
            throw new IfrsDomainException(
                InvalidInputErrorCode,
                $"Accounting policy scope '{spec.Scope}' is invalid.");
        }

        if (!Enum.IsDefined(spec.EntityProfile))
        {
            throw new IfrsDomainException(
                InvalidInputErrorCode,
                $"Entity reporting profile '{spec.EntityProfile}' is invalid.");
        }

        if (!Enum.IsDefined(spec.Status))
        {
            throw new IfrsDomainException(
                InvalidInputErrorCode,
                $"Policy version status '{spec.Status}' is invalid.");
        }

        if (string.IsNullOrWhiteSpace(spec.PolicyCode))
        {
            throw new IfrsDomainException(
                InvalidInputErrorCode,
                "Policy code is required.");
        }

        if (string.IsNullOrWhiteSpace(spec.Title))
        {
            throw new IfrsDomainException(
                InvalidInputErrorCode,
                "Policy title is required.");
        }

        if (string.IsNullOrWhiteSpace(spec.StandardReference))
        {
            throw new IfrsDomainException(
                InvalidInputErrorCode,
                "Standard reference is required.");
        }

        if (string.IsNullOrWhiteSpace(spec.ApprovedTreatment))
        {
            throw new IfrsDomainException(
                InvalidInputErrorCode,
                "Approved accounting treatment is required.");
        }

        if (string.IsNullOrWhiteSpace(spec.ReportMappingImpact))
        {
            throw new IfrsDomainException(
                InvalidInputErrorCode,
                "Report mapping impact description is required.");
        }

        if (spec.VersionNumber < 1)
        {
            throw new IfrsDomainException(
                InvalidInputErrorCode,
                "Policy version number must be at least 1.");
        }

        if (spec.EffectiveFrom == default)
        {
            throw new IfrsDomainException(
                InvalidInputErrorCode,
                "Policy effective-from date is required.");
        }

        if (spec.EffectiveTo.HasValue && spec.EffectiveTo.Value < spec.EffectiveFrom)
        {
            throw new IfrsDomainException(
                InvalidEffectiveDateRangeErrorCode,
                $"Policy '{spec.PolicyCode.Trim()}' effective-to date ({spec.EffectiveTo.Value:yyyy-MM-dd}) cannot precede effective-from date ({spec.EffectiveFrom:yyyy-MM-dd}).");
        }

        ValidateSubledgerTreatmentTruthfulness(spec);

        if (spec.Status == PolicyVersionStatus.Retired)
        {
            return;
        }

        var normalizedCode = spec.PolicyCode.Trim();
        var candidateStart = spec.EffectiveFrom;
        var candidateEnd = spec.EffectiveTo ?? DateOnly.MaxValue;

        foreach (var existing in existingIntervals)
        {
            ArgumentNullException.ThrowIfNull(existing);

            if (excludePolicyVersionId.HasValue && existing.PolicyVersionId == excludePolicyVersionId.Value)
            {
                continue;
            }

            if (existing.Status is not (PolicyVersionStatus.Active or PolicyVersionStatus.Superseded))
            {
                continue;
            }

            if (!string.Equals(existing.PolicyCode.Trim(), normalizedCode, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (existing.EntityProfile.HasValue && existing.EntityProfile.Value != spec.EntityProfile)
            {
                continue;
            }

            var existingStart = existing.EffectiveFrom;
            var existingEnd = existing.EffectiveTo ?? DateOnly.MaxValue;

            if (candidateStart <= existingEnd && existingStart <= candidateEnd)
            {
                throw new IfrsDomainException(
                    OverlappingPolicyEffectiveRangeErrorCode,
                    $"Policy '{normalizedCode}' version {spec.VersionNumber} ({candidateStart:yyyy-MM-dd}..{(spec.EffectiveTo?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "open")}) overlaps existing version {existing.VersionNumber} ({existingStart:yyyy-MM-dd}..{(existing.EffectiveTo?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "open")}).");
            }
        }
    }

    public static ExistingPolicyInterval? ResolveEffectivePolicyVersion(
        string policyCode,
        DateOnly asOfDate,
        IReadOnlyList<ExistingPolicyInterval> versions)
    {
        ArgumentNullException.ThrowIfNull(versions);

        if (string.IsNullOrWhiteSpace(policyCode))
        {
            throw new IfrsDomainException(
                InvalidInputErrorCode,
                "Policy code is required to resolve an effective policy version.");
        }

        if (asOfDate == default)
        {
            throw new IfrsDomainException(
                InvalidInputErrorCode,
                "As-of date is required to resolve an effective policy version.");
        }

        var normalizedCode = policyCode.Trim();
        var matches = new List<ExistingPolicyInterval>();

        foreach (var version in versions)
        {
            ArgumentNullException.ThrowIfNull(version);

            if (version.Status is not (PolicyVersionStatus.Active or PolicyVersionStatus.Superseded))
            {
                continue;
            }

            if (!string.Equals(version.PolicyCode.Trim(), normalizedCode, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var effectiveEnd = version.EffectiveTo ?? DateOnly.MaxValue;
            if (version.EffectiveFrom <= asOfDate && asOfDate <= effectiveEnd)
            {
                matches.Add(version);
            }
        }

        if (matches.Count == 0)
        {
            return null;
        }

        if (matches.Count > 1)
        {
            throw new IfrsDomainException(
                PolicyResolutionConflictErrorCode,
                $"Multiple effective policy versions found for '{normalizedCode}' on {asOfDate:yyyy-MM-dd}.");
        }

        return matches[0];
    }

    public static decimal ComputeSignedLineBalance(
        AccountClass accountClass,
        decimal netDebit,
        decimal netCredit,
        byte baseCurrencyScale = CurrencyRules.JordanBaseCurrencyScale)
    {
        if (!Enum.IsDefined(accountClass))
        {
            throw new IfrsDomainException(
                InvalidInputErrorCode,
                $"Account class '{accountClass}' is invalid.");
        }

        var roundedDebit = CurrencyRules.RoundMonetary(netDebit, baseCurrencyScale);
        var roundedCredit = CurrencyRules.RoundMonetary(netCredit, baseCurrencyScale);

        return accountClass is AccountClass.Asset or AccountClass.Expense
            ? CurrencyRules.RoundMonetary(roundedDebit - roundedCredit, baseCurrencyScale)
            : CurrencyRules.RoundMonetary(roundedCredit - roundedDebit, baseCurrencyScale);
    }

    public static MappingCompletenessEvaluation EvaluateReportMappingCompleteness(
        IReadOnlyList<ReportMappingLineSpec> lines,
        IReadOnlyList<ReportAccountMappingSpec> accountMappings,
        IReadOnlyList<AccountBalanceSnapshotForMapping> trialBalanceSnapshots,
        IReadOnlyCollection<string> approvedPolicyCodes,
        byte baseCurrencyScale = CurrencyRules.JordanBaseCurrencyScale)
    {
        ArgumentNullException.ThrowIfNull(lines);
        ArgumentNullException.ThrowIfNull(accountMappings);
        ArgumentNullException.ThrowIfNull(trialBalanceSnapshots);
        ArgumentNullException.ThrowIfNull(approvedPolicyCodes);

        var approvedPolicies = new HashSet<string>(
            approvedPolicyCodes
                .Where(code => !string.IsNullOrWhiteSpace(code))
                .Select(code => code.Trim()),
            StringComparer.OrdinalIgnoreCase);

        var issues = new List<MappingCompletenessIssue>();
        var linesByCode = new Dictionary<string, ReportMappingLineSpec>(StringComparer.OrdinalIgnoreCase);
        var lineSignedBalances = new Dictionary<string, decimal>(StringComparer.Ordinal);

        foreach (var line in lines)
        {
            ArgumentNullException.ThrowIfNull(line);

            var normalizedLineCode = line.LineCode.Trim();
            if (string.IsNullOrEmpty(normalizedLineCode))
            {
                throw new IfrsDomainException(
                    InvalidInputErrorCode,
                    "Report mapping line code is required.");
            }

            if (!Enum.IsDefined(line.StatementKind))
            {
                throw new IfrsDomainException(
                    InvalidInputErrorCode,
                    $"Report statement kind '{line.StatementKind}' is invalid for line '{normalizedLineCode}'.");
            }

            if (!Enum.IsDefined(line.ExpectedAccountClass))
            {
                throw new IfrsDomainException(
                    InvalidInputErrorCode,
                    $"Expected account class '{line.ExpectedAccountClass}' is invalid for line '{normalizedLineCode}'.");
            }

            linesByCode[normalizedLineCode] = line;
            lineSignedBalances[normalizedLineCode] = 0m;

            if (!string.IsNullOrWhiteSpace(line.LinkedPolicyCode))
            {
                var linkedCode = line.LinkedPolicyCode.Trim();
                if (!approvedPolicies.Contains(linkedCode))
                {
                    issues.Add(new MappingCompletenessIssue(
                        Code: OrphanPolicyLinkIssueCode,
                        AccountId: null,
                        AccountCode: null,
                        LineCode: normalizedLineCode,
                        Message: $"Mapping line '{normalizedLineCode}' references unknown or unapproved policy '{linkedCode}'.",
                        IsBlocker: true));
                }
            }
        }

        var seenAccountIds = new HashSet<long>();
        var duplicateAccountIds = new HashSet<long>();
        var totalMappedDebit = 0m;
        var totalMappedCredit = 0m;

        foreach (var mapping in accountMappings)
        {
            ArgumentNullException.ThrowIfNull(mapping);

            var normalizedAccountCode = mapping.AccountCode.Trim();
            var normalizedLineCode = mapping.LineCode.Trim();

            var isDuplicate = !seenAccountIds.Add(mapping.AccountId);
            if (isDuplicate)
            {
                duplicateAccountIds.Add(mapping.AccountId);
                issues.Add(new MappingCompletenessIssue(
                    Code: DuplicateAccountMappingIssueCode,
                    AccountId: mapping.AccountId,
                    AccountCode: normalizedAccountCode,
                    LineCode: normalizedLineCode,
                    Message: $"Account '{normalizedAccountCode}' (ID {mapping.AccountId}) is mapped more than once in the same mapping version.",
                    IsBlocker: true));
            }

            if (!mapping.IsPostingAccount)
            {
                issues.Add(new MappingCompletenessIssue(
                    Code: NonPostingAccountMappedIssueCode,
                    AccountId: mapping.AccountId,
                    AccountCode: normalizedAccountCode,
                    LineCode: normalizedLineCode,
                    Message: $"Non-posting header account '{normalizedAccountCode}' cannot be mapped to a report line.",
                    IsBlocker: true));
            }

            if (!linesByCode.TryGetValue(normalizedLineCode, out var lineSpec))
            {
                issues.Add(new MappingCompletenessIssue(
                    Code: UnknownMappingLineIssueCode,
                    AccountId: mapping.AccountId,
                    AccountCode: normalizedAccountCode,
                    LineCode: normalizedLineCode,
                    Message: $"Account '{normalizedAccountCode}' references unknown report line '{normalizedLineCode}'.",
                    IsBlocker: true));
                continue;
            }

            if (mapping.AccountClass != lineSpec.ExpectedAccountClass)
            {
                issues.Add(new MappingCompletenessIssue(
                    Code: AccountClassMismatchIssueCode,
                    AccountId: mapping.AccountId,
                    AccountCode: normalizedAccountCode,
                    LineCode: lineSpec.LineCode.Trim(),
                    Message: $"Account '{normalizedAccountCode}' has class '{mapping.AccountClass}', expected '{lineSpec.ExpectedAccountClass}' for line '{lineSpec.LineCode.Trim()}'.",
                    IsBlocker: true));
            }

            if (!isDuplicate)
            {
                var roundedDebit = CurrencyRules.RoundMonetary(mapping.NetDebit, baseCurrencyScale);
                var roundedCredit = CurrencyRules.RoundMonetary(mapping.NetCredit, baseCurrencyScale);
                totalMappedDebit = CurrencyRules.RoundMonetary(totalMappedDebit + roundedDebit, baseCurrencyScale);
                totalMappedCredit = CurrencyRules.RoundMonetary(totalMappedCredit + roundedCredit, baseCurrencyScale);

                var canonicalLineKey = lineSpec.LineCode.Trim();
                var signedContribution = ComputeSignedLineBalance(
                    mapping.AccountClass,
                    roundedDebit,
                    roundedCredit,
                    baseCurrencyScale);
                lineSignedBalances[canonicalLineKey] = CurrencyRules.RoundMonetary(
                    lineSignedBalances[canonicalLineKey] + signedContribution,
                    baseCurrencyScale);
            }
        }

        var unmappedNonZeroAccountCount = 0;

        foreach (var snapshot in trialBalanceSnapshots)
        {
            ArgumentNullException.ThrowIfNull(snapshot);

            if (!snapshot.IsPostingAccount)
            {
                continue;
            }

            var roundedDebit = CurrencyRules.RoundMonetary(snapshot.NetDebit, baseCurrencyScale);
            var roundedCredit = CurrencyRules.RoundMonetary(snapshot.NetCredit, baseCurrencyScale);
            var hasNonZeroActivity = roundedDebit > 0m || roundedCredit > 0m || roundedDebit != roundedCredit;

            if (hasNonZeroActivity && !seenAccountIds.Contains(snapshot.AccountId))
            {
                unmappedNonZeroAccountCount++;
                issues.Add(new MappingCompletenessIssue(
                    Code: UnmappedActiveAccountIssueCode,
                    AccountId: snapshot.AccountId,
                    AccountCode: snapshot.AccountCode.Trim(),
                    LineCode: null,
                    Message: $"Active posting account '{snapshot.AccountCode.Trim()}' ({snapshot.AccountName.Trim()}) has non-zero activity and is not mapped to any financial statement line.",
                    IsBlocker: true));
            }
        }

        var contentSha256 = ComputeMappingSha256(lines, accountMappings);
        var isComplete = !issues.Any(issue => issue.IsBlocker);

        return new MappingCompletenessEvaluation(
            IsComplete: isComplete,
            MappedAccountCount: seenAccountIds.Count,
            UnmappedNonZeroAccountCount: unmappedNonZeroAccountCount,
            DuplicateAccountCount: duplicateAccountIds.Count,
            TotalMappedDebit: totalMappedDebit,
            TotalMappedCredit: totalMappedCredit,
            Issues: issues,
            ContentSha256: contentSha256,
            LineSignedBalances: lineSignedBalances);
    }

    public static AuthorityVerificationStatus EvaluateAuthorityStatus(
        AuthorityVerificationInput? authority,
        DateOnly evaluationDate)
    {
        if (authority is null)
        {
            return AuthorityVerificationStatus.Missing;
        }

        if (authority.HasConflict)
        {
            return AuthorityVerificationStatus.Conflicted;
        }

        if (authority.VerifiedAtUtc is null)
        {
            return AuthorityVerificationStatus.Missing;
        }

        if (!authority.NextReviewDueDate.HasValue || evaluationDate > authority.NextReviewDueDate.Value)
        {
            return AuthorityVerificationStatus.Stale;
        }

        return AuthorityVerificationStatus.Verified;
    }

    public static ProductionActivationEvaluation EvaluateProductionActivationGate(
        DateOnly evaluationDate,
        IReadOnlyList<AuthorityVerificationInput> authorities,
        bool prIfrsApproved,
        string? prIfrsReviewerEvidenceReference,
        bool hasActivePolicies,
        bool hasCompleteActiveMapping)
    {
        ArgumentNullException.ThrowIfNull(authorities);

        if (evaluationDate == default)
        {
            throw new IfrsDomainException(
                InvalidInputErrorCode,
                "Evaluation date is required for production activation gate checks.");
        }

        var authoritiesByCode = new Dictionary<string, AuthorityVerificationInput>(StringComparer.OrdinalIgnoreCase);
        foreach (var authority in authorities)
        {
            ArgumentNullException.ThrowIfNull(authority);

            if (!string.IsNullOrWhiteSpace(authority.AuthorityCode))
            {
                authoritiesByCode[authority.AuthorityCode.Trim()] = authority;
            }
        }

        var staleOrMissingAuthorities = new List<string>();
        var blockingReasons = new List<string>();

        foreach (var requiredCode in MandatoryAuthorityCodes)
        {
            authoritiesByCode.TryGetValue(requiredCode, out var authority);
            var authorityStatus = EvaluateAuthorityStatus(authority, evaluationDate);

            if (authorityStatus == AuthorityVerificationStatus.Verified)
            {
                continue;
            }

            staleOrMissingAuthorities.Add(requiredCode);

            var reason = authorityStatus switch
            {
                AuthorityVerificationStatus.Conflicted =>
                    $"Mandatory authority '{requiredCode}' has an unresolved verification conflict.",
                AuthorityVerificationStatus.Stale =>
                    $"Mandatory authority '{requiredCode}' verification is stale as of {evaluationDate:yyyy-MM-dd}.",
                _ =>
                    $"Mandatory authority '{requiredCode}' verification is missing."
            };
            blockingReasons.Add(reason);
        }

        var hasPrIfrsSignOff = prIfrsApproved && !string.IsNullOrWhiteSpace(prIfrsReviewerEvidenceReference);
        if (!hasPrIfrsSignOff)
        {
            blockingReasons.Add(
                "Professional IFRS review sign-off (PR-IFRS) with a non-empty reviewer evidence reference is required.");
        }

        if (!hasActivePolicies)
        {
            blockingReasons.Add(
                "At least one active accounting policy version is required before production activation.");
        }

        if (!hasCompleteActiveMapping)
        {
            blockingReasons.Add(
                "A complete active financial statement mapping version is required before production activation.");
        }

        var status = blockingReasons.Count == 0
            ? ProductionActivationGateStatus.EligibleForProduction
            : ProductionActivationGateStatus.Blocked;

        return new ProductionActivationEvaluation(
            Status: status,
            HasPrIfrsSignOff: hasPrIfrsSignOff,
            StaleOrMissingAuthorities: staleOrMissingAuthorities,
            BlockingReasons: blockingReasons);
    }

    public static Ifrs18ReadinessEvaluation EvaluateIfrs18Readiness(Ifrs18ReadinessInput input)
    {
        ArgumentNullException.ThrowIfNull(input);

        if (!Enum.IsDefined(input.EntityProfile))
        {
            throw new IfrsDomainException(
                InvalidInputErrorCode,
                $"Entity reporting profile '{input.EntityProfile}' is invalid.");
        }

        if (input.FiscalYearStartDate == default)
        {
            throw new IfrsDomainException(
                InvalidInputErrorCode,
                "Fiscal year start date is required for IFRS 18 readiness evaluation.");
        }

        const int totalDimensions = 5;
        var missingItems = new List<string>();

        if (!input.PresentationStructureReviewed)
        {
            missingItems.Add("Presentation structure review (operating, investing, and financing categories)");
        }

        if (!input.MpmInventoryReviewed)
        {
            missingItems.Add("Management-defined performance measures (MPM) inventory");
        }

        if (!input.MappingDeltaReviewed)
        {
            missingItems.Add("Chart-of-accounts to IFRS 18 statement line mapping delta");
        }

        if (!input.ComparativeImpactReviewed)
        {
            missingItems.Add("Comparative period restatement impact assessment");
        }

        if (!input.TransitionPlanReviewed)
        {
            missingItems.Add("IFRS 18 transition and cutover plan");
        }

        var completedDimensions = totalDimensions - missingItems.Count;
        var isIfrs18Effective = input.FiscalYearStartDate >= Ifrs18EffectiveDate;
        var isJscSupervised = input.EntityProfile is
            IfrsEntityReportingProfile.PublicShareholdingJsc or
            IfrsEntityReportingProfile.RegulatedFinancialInstitution;

        var recommendedStatus = completedDimensions switch
        {
            0 => Ifrs18ReadinessStatus.NotStarted,
            < totalDimensions => Ifrs18ReadinessStatus.InAssessment,
            _ when string.IsNullOrWhiteSpace(input.ReviewerReference) => Ifrs18ReadinessStatus.ReadyForReview,
            _ => Ifrs18ReadinessStatus.ProfessionallyReviewed
        };

        return new Ifrs18ReadinessEvaluation(
            IsIfrs18EffectiveForPeriod: isIfrs18Effective,
            IsJscSupervisedProfile: isJscSupervised,
            CompletedDimensions: completedDimensions,
            TotalDimensions: totalDimensions,
            RecommendedStatus: recommendedStatus,
            MissingItems: missingItems);
    }

    private static void ValidateSubledgerTreatmentTruthfulness(AccountingPolicyVersionSpec spec)
    {
        var treatment = spec.ApprovedTreatment.Trim();

        if (spec.Scope == AccountingPolicyScope.PropertyPlantAndEquipment &&
            (treatment.Contains("RevaluationModel", StringComparison.OrdinalIgnoreCase) ||
             treatment.Contains("Revaluation Model", StringComparison.OrdinalIgnoreCase)))
        {
            throw new IfrsDomainException(
                UnsupportedSubledgerTreatmentErrorCode,
                "Property, plant, and equipment policies cannot claim the Revaluation Model; LedgerFlow supports the Cost Model with impairment only.");
        }

        if (spec.Scope == AccountingPolicyScope.Inventories &&
            treatment.Contains("LIFO", StringComparison.OrdinalIgnoreCase))
        {
            throw new IfrsDomainException(
                UnsupportedSubledgerTreatmentErrorCode,
                "Inventory policies cannot claim LIFO valuation; LedgerFlow supports Weighted Average and FIFO only.");
        }
    }

    private static string ComputeMappingSha256(
        IReadOnlyList<ReportMappingLineSpec> lines,
        IReadOnlyList<ReportAccountMappingSpec> accountMappings)
    {
        var builder = new StringBuilder();

        foreach (var line in lines
            .OrderBy(item => (byte)item.StatementKind)
            .ThenBy(item => item.DisplayOrder)
            .ThenBy(item => item.LineCode.Trim(), StringComparer.Ordinal))
        {
            builder.Append("L|")
                .Append(((byte)line.StatementKind).ToString(CultureInfo.InvariantCulture))
                .Append('|')
                .Append(line.SectionCode.Trim())
                .Append('|')
                .Append(line.DisplayOrder.ToString(CultureInfo.InvariantCulture))
                .Append('|')
                .Append(line.LineCode.Trim())
                .Append('|')
                .Append(((byte)line.ExpectedAccountClass).ToString(CultureInfo.InvariantCulture))
                .Append('|')
                .Append(line.IsContraAllowed ? '1' : '0')
                .Append('|')
                .Append(line.LinkedPolicyCode?.Trim() ?? string.Empty)
                .Append('\n');
        }

        foreach (var mapping in accountMappings
            .OrderBy(item => item.LineCode.Trim(), StringComparer.Ordinal)
            .ThenBy(item => item.AccountCode.Trim(), StringComparer.Ordinal)
            .ThenBy(item => item.AccountId))
        {
            builder.Append("A|")
                .Append(mapping.AccountId.ToString(CultureInfo.InvariantCulture))
                .Append('|')
                .Append(mapping.AccountCode.Trim())
                .Append('|')
                .Append(((byte)mapping.AccountClass).ToString(CultureInfo.InvariantCulture))
                .Append('|')
                .Append(mapping.LineCode.Trim())
                .Append('\n');
        }

        var hashBytes = SHA256.HashData(Encoding.UTF8.GetBytes(builder.ToString()));
        return Convert.ToHexString(hashBytes).ToLowerInvariant();
    }
}
