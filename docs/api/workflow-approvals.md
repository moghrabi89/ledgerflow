# Workflow Approvals API

Workflow approval endpoints are authenticated, company-scoped and server-authorized.

## Runtime workflows

Base route: `/api/v1/workflows`

| Method | Route | Permission | Purpose |
|---|---|---|---|
| GET | `/{workflowId}` | `Workflow.View` | Read one workflow |
| GET | `/inbox` | `Workflow.Decide` | List actionable submitted workflows for the authenticated reviewer |
| GET | `/subjects/{subjectType}/{subjectId}/latest?policyKey=...` | `Workflow.View` | Read the latest workflow for a business subject |
| POST | `/` | `Workflow.Submit` | Submit a new workflow from an exact payload binding |
| POST | `/{workflowId}/decision` | `Workflow.Decide` | Approve, Reject or Return the current step |
| POST | `/{workflowId}/override` | `Workflow.Override` | Perform an explicitly privileged emergency override |

Decision and override requests carry the current workflow rowversion plus the payload version/hash approved by the caller. Stale workflow concurrency or stale business payload returns a conflict rather than silently accepting the action.

Reject and Return require a reason. Emergency override always requires a reason.

## Administration

Base route: `/api/v1/workflow-administration`

| Method | Route | Permission | Purpose |
|---|---|---|---|
| GET | `/policies` | `Workflow.ManagePolicies` | List company workflow policies |
| POST | `/policies` | `Workflow.ManagePolicies` | Create an effective-dated policy |
| POST | `/policies/{policyId}/deactivate` | `Workflow.ManagePolicies` | Deactivate a policy with reason and rowversion |
| GET | `/delegations` | `Workflow.Delegate` | List company delegations |
| POST | `/delegations` | `Workflow.Delegate` | Create a bounded approval delegation |
| POST | `/delegations/{delegationId}/deactivate` | `Workflow.Delegate` | Deactivate delegation with reason and rowversion |

Policy routes use an inclusive minimum amount and optional exclusive maximum amount. Steps are contiguous and each step references one controlled approval permission.

## Error behavior

Workflow endpoints use RFC 9457-compatible Problem Details and fail closed for:

- unauthenticated access;
- missing permission;
- invalid command data;
- missing company-scoped workflow/resource;
- duplicate or overlapping controlled resources;
- optimistic-concurrency conflict;
- stale payload;
- invalid workflow state.

The API never relies on Desktop visibility to enforce authorization.

## Module integration

Manual Journal and Supplier/Both Party creation consume the same workflow engine through their own application services. Business-module APIs submit or evaluate approvals without creating a second workflow implementation.
