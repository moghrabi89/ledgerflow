using LedgerFlow.Domain.Workflow;

namespace LedgerFlow.Domain.Tests;

public sealed class WorkflowPolicyRulesTests
{
    [Fact]
    public void ThresholdRoutesResolveDeterministicallyAtBoundary()
    {
        var policy = Policy();

        var lower = WorkflowPolicyRules.ResolveRoute(policy, 999.999m);
        var upper = WorkflowPolicyRules.ResolveRoute(policy, 1000.000m);

        Assert.NotNull(lower);
        Assert.NotNull(upper);
        Assert.Equal(
            "Workflow.Approve.Supervisor",
            lower!.Steps.Single().RequiredPermission);
        Assert.Equal(2, upper!.Steps.Count);
        Assert.Equal(
            "Workflow.Approve.Manager",
            upper.Steps[1].RequiredPermission);
    }

    [Fact]
    public void OverlappingThresholdRoutesAreRejected()
    {
        var policy = Policy() with
        {
            Routes =
            [
                Route(0m, 2000m, "Workflow.Approve.Supervisor"),
                Route(1000m, null, "Workflow.Approve.Manager")
            ]
        };

        var errors = WorkflowPolicyRules.Validate(policy);

        Assert.Contains(
            errors,
            error => error.Contains("must not overlap", StringComparison.Ordinal));
        Assert.Null(WorkflowPolicyRules.ResolveRoute(policy, 1500m));
    }

    [Fact]
    public void ApprovalStepsMustRemainContiguous()
    {
        var policy = Policy() with
        {
            Routes =
            [
                new WorkflowThresholdRoute(
                    0m,
                    null,
                    [
                        new WorkflowApprovalStepDefinition(
                            1,
                            "Workflow.Approve.Supervisor"),
                        new WorkflowApprovalStepDefinition(
                            3,
                            "Workflow.Approve.Manager")
                    ])
            ]
        };

        var errors = WorkflowPolicyRules.Validate(policy);

        Assert.Contains(
            errors,
            error => error.Contains("contiguous", StringComparison.Ordinal));
    }

    [Fact]
    public void PayloadVersionRequiresVersionAndSha256Fingerprint()
    {
        var invalid = WorkflowPayloadVersionRules.Validate(0, "not-a-hash");
        var valid = WorkflowPayloadVersionRules.Validate(7, new string('a', 64));

        Assert.Equal(2, invalid.Count);
        Assert.Empty(valid);
    }

    private static WorkflowPolicyDefinition Policy() =>
        new(
            "manual-journal",
            "ManualJournal",
            true,
            [
                Route(
                    0m,
                    1000m,
                    "Workflow.Approve.Supervisor"),
                new WorkflowThresholdRoute(
                    1000m,
                    null,
                    [
                        new WorkflowApprovalStepDefinition(
                            1,
                            "Workflow.Approve.Supervisor"),
                        new WorkflowApprovalStepDefinition(
                            2,
                            "Workflow.Approve.Manager")
                    ])
            ]);

    private static WorkflowThresholdRoute Route(
        decimal minimum,
        decimal? maximum,
        string permission) =>
        new(
            minimum,
            maximum,
            [new WorkflowApprovalStepDefinition(1, permission)]);
}
