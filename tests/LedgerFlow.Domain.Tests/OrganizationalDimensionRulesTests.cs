using LedgerFlow.Domain.Accounting;
using LedgerFlow.Domain.Dimensions;

namespace LedgerFlow.Domain.Tests;

public sealed class OrganizationalDimensionRulesTests
{
    [Fact]
    public void BilingualEffectiveDimensionDefinitionPasses()
    {
        var definition = new OrganizationalDimensionDefinition(
            OrganizationalDimensionType.CostCenter,
            "CC-AMM-OPS",
            "Amman Operations",
            "عمليات عمان",
            new DateOnly(2026, 1, 1),
            null,
            true);

        Assert.Empty(OrganizationalDimensionRules.Validate(definition));
        Assert.True(
            OrganizationalDimensionRules.IsAssignableOn(
                definition,
                new DateOnly(2026, 12, 8)));
    }

    [Fact]
    public void DefinitionRejectsInvalidTextAndEffectiveWindow()
    {
        var errors = OrganizationalDimensionRules.Validate(
            new OrganizationalDimensionDefinition(
                OrganizationalDimensionType.Department,
                " ",
                " ",
                new string('ع', 201),
                new DateOnly(2026, 12, 31),
                new DateOnly(2026, 1, 1),
                true));

        Assert.Contains(
            errors,
            error => error.Contains("Code is required", StringComparison.Ordinal));
        Assert.Contains(
            errors,
            error => error.Contains("NameEn is required", StringComparison.Ordinal));
        Assert.Contains(
            errors,
            error => error.Contains("NameAr must not exceed", StringComparison.Ordinal));
        Assert.Contains(
            errors,
            error => error.Contains("EffectiveTo", StringComparison.Ordinal));
    }

    [Fact]
    public void InactiveOrExpiredDimensionCannotBeAssigned()
    {
        var inactive = new OrganizationalDimensionDefinition(
            OrganizationalDimensionType.Branch,
            "BR-01",
            "Main Branch",
            "الفرع الرئيسي",
            new DateOnly(2026, 1, 1),
            null,
            false);

        var expired = inactive with
        {
            IsActive = true,
            EffectiveTo = new DateOnly(2026, 11, 30)
        };

        Assert.False(
            OrganizationalDimensionRules.IsAssignableOn(
                inactive,
                new DateOnly(2026, 12, 8)));
        Assert.False(
            OrganizationalDimensionRules.IsAssignableOn(
                expired,
                new DateOnly(2026, 12, 8)));
    }

    [Fact]
    public void PolicyTargetMustIdentifyExactlyOneSupportedScope()
    {
        var errors = OrganizationalDimensionRules.Validate(
            new DimensionPolicyDefinition(
                DimensionPolicyTargetType.Account,
                null,
                FinancialDocumentType.ManualJournal,
                OrganizationalDimensionType.Project,
                DimensionRequirement.Required,
                new DateOnly(2026, 1, 1),
                null,
                true));

        Assert.Contains(
            errors,
            error => error.Contains("positive AccountId", StringComparison.Ordinal));
        Assert.Contains(
            errors,
            error => error.Contains("cannot also identify a DocumentType", StringComparison.Ordinal));
    }

    [Fact]
    public void RequiredPolicyWinsAcrossAccountAndDocumentScopes()
    {
        var policies = new DimensionPolicyDefinition[]
        {
            new(
                DimensionPolicyTargetType.Account,
                4100,
                null,
                OrganizationalDimensionType.CostCenter,
                DimensionRequirement.Optional,
                new DateOnly(2026, 1, 1),
                null,
                true),
            new(
                DimensionPolicyTargetType.DocumentType,
                null,
                FinancialDocumentType.PaymentVoucher,
                OrganizationalDimensionType.CostCenter,
                DimensionRequirement.Required,
                new DateOnly(2026, 1, 1),
                null,
                true)
        };

        var requirement = OrganizationalDimensionRules.ResolveRequirement(
            OrganizationalDimensionType.CostCenter,
            4100,
            FinancialDocumentType.PaymentVoucher,
            new DateOnly(2026, 12, 8),
            policies);

        Assert.Equal(DimensionRequirement.Required, requirement);
    }

    [Fact]
    public void AssignmentRequiresEveryResolvedRequiredDimension()
    {
        var policies = new DimensionPolicyDefinition[]
        {
            new(
                DimensionPolicyTargetType.Account,
                5100,
                null,
                OrganizationalDimensionType.CostCenter,
                DimensionRequirement.Required,
                new DateOnly(2026, 1, 1),
                null,
                true),
            new(
                DimensionPolicyTargetType.DocumentType,
                null,
                FinancialDocumentType.ManualJournal,
                OrganizationalDimensionType.Department,
                DimensionRequirement.Required,
                new DateOnly(2026, 1, 1),
                null,
                true)
        };

        var errors = OrganizationalDimensionRules.ValidateAssignment(
            5100,
            FinancialDocumentType.ManualJournal,
            new DateOnly(2026, 12, 8),
            new DimensionAssignment(20, null, null, null, null),
            policies);

        Assert.DoesNotContain(
            errors,
            error => error.StartsWith("CostCenter", StringComparison.Ordinal));
        Assert.Contains(
            errors,
            error => error.StartsWith("Department is required", StringComparison.Ordinal));
    }

    [Fact]
    public void AssignmentRejectsNonPositiveIdentifiers()
    {
        var errors = OrganizationalDimensionRules.ValidateAssignment(
            5100,
            FinancialDocumentType.ManualJournal,
            new DateOnly(2026, 12, 8),
            new DimensionAssignment(0, null, null, null, null),
            Array.Empty<DimensionPolicyDefinition>());

        Assert.Contains(
            errors,
            error => error.StartsWith("CostCenter assignment", StringComparison.Ordinal));
    }
    [Fact]
    public void DefinitionAndPolicyRejectUndefinedEnums()
    {
        var definitionErrors = OrganizationalDimensionRules.Validate(
            new OrganizationalDimensionDefinition(
                (OrganizationalDimensionType)255,
                "X",
                "Invalid",
                null,
                new DateOnly(2026, 1, 1),
                null,
                true));

        Assert.Contains(
            definitionErrors,
            error => error.Contains("DimensionType is invalid", StringComparison.Ordinal));

        var policyErrors = OrganizationalDimensionRules.Validate(
            new DimensionPolicyDefinition(
                (DimensionPolicyTargetType)255,
                null,
                null,
                (OrganizationalDimensionType)255,
                (DimensionRequirement)255,
                new DateOnly(2026, 1, 1),
                null,
                true));

        Assert.Contains(policyErrors, error => error.Contains("TargetType is invalid", StringComparison.Ordinal));
        Assert.Contains(policyErrors, error => error.Contains("DimensionType is invalid", StringComparison.Ordinal));
        Assert.Contains(policyErrors, error => error.Contains("Requirement is invalid", StringComparison.Ordinal));
    }

    [Fact]
    public void DocumentPolicyRequiresValidExclusiveDocumentTarget()
    {
        var missingDocument = OrganizationalDimensionRules.Validate(
            new DimensionPolicyDefinition(
                DimensionPolicyTargetType.DocumentType,
                null,
                null,
                OrganizationalDimensionType.Department,
                DimensionRequirement.Required,
                new DateOnly(2026, 1, 1),
                null,
                true));

        Assert.Contains(
            missingDocument,
            error => error.Contains("must identify a DocumentType", StringComparison.Ordinal));

        var invalidDocument = OrganizationalDimensionRules.Validate(
            new DimensionPolicyDefinition(
                DimensionPolicyTargetType.DocumentType,
                42,
                (FinancialDocumentType)255,
                OrganizationalDimensionType.Department,
                DimensionRequirement.Optional,
                new DateOnly(2026, 1, 1),
                null,
                true));

        Assert.Contains(invalidDocument, error => error.Contains("DocumentType is invalid", StringComparison.Ordinal));
        Assert.Contains(
            invalidDocument,
            error => error.Contains("cannot also identify an AccountId", StringComparison.Ordinal));
    }

    [Fact]
    public void InactiveFutureAndExpiredPoliciesDoNotRequireDimension()
    {
        var policies = new[]
        {
            new DimensionPolicyDefinition(
                DimensionPolicyTargetType.Account,
                4100,
                null,
                OrganizationalDimensionType.Project,
                DimensionRequirement.Required,
                new DateOnly(2026, 1, 1),
                null,
                false),
            new DimensionPolicyDefinition(
                DimensionPolicyTargetType.Account,
                4100,
                null,
                OrganizationalDimensionType.Project,
                DimensionRequirement.Required,
                new DateOnly(2027, 1, 1),
                null,
                true),
            new DimensionPolicyDefinition(
                DimensionPolicyTargetType.Account,
                4100,
                null,
                OrganizationalDimensionType.Project,
                DimensionRequirement.Required,
                new DateOnly(2025, 1, 1),
                new DateOnly(2026, 11, 30),
                true)
        };

        var result = OrganizationalDimensionRules.ResolveRequirement(
            OrganizationalDimensionType.Project,
            4100,
            FinancialDocumentType.ManualJournal,
            new DateOnly(2026, 12, 8),
            policies);

        Assert.Equal(DimensionRequirement.Optional, result);
    }

    [Fact]
    public void AssignmentContextRejectsInvalidInputs()
    {
        Assert.Throws<ArgumentOutOfRangeException>(
            () => OrganizationalDimensionRules.ResolveRequirement(
                OrganizationalDimensionType.CostCenter,
                0,
                FinancialDocumentType.ManualJournal,
                new DateOnly(2026, 12, 8),
                Array.Empty<DimensionPolicyDefinition>()));

        Assert.Throws<ArgumentOutOfRangeException>(
            () => OrganizationalDimensionRules.ResolveRequirement(
                (OrganizationalDimensionType)255,
                1,
                FinancialDocumentType.ManualJournal,
                new DateOnly(2026, 12, 8),
                Array.Empty<DimensionPolicyDefinition>()));

        Assert.Throws<ArgumentOutOfRangeException>(
            () => OrganizationalDimensionRules.ValidateAssignment(
                1,
                (FinancialDocumentType)255,
                new DateOnly(2026, 12, 8),
                new DimensionAssignment(null, null, null, null, null),
                Array.Empty<DimensionPolicyDefinition>()));
    }
}
