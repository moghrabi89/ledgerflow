# Approval Workflow Engine

LedgerFlow uses one reusable, company-scoped approval workflow engine for business operations that require maker/checker control. The engine is a shared platform capability; business modules supply the subject identity, amount and canonical material payload, while workflow policy, routing, authorization, delegation, decision state and audit remain centralized.

## State model

The shared state model is:

- Draft;
- Submitted;
- Approved;
- Rejected;
- Returned;
- Posted where a source type supports posting;
- Cancelled where the source lifecycle permits cancellation.

Business modules must not invent parallel approval-state machines when the shared engine applies.

## Policy and routing

Workflow policy is effective-dated and identified by a stable policy key plus subject type. Each policy contains non-overlapping amount routes. A route contains a contiguous approval sequence starting at step 1.

Each approval step names a controlled approval permission. Those permissions are part of the central security catalog and are assigned through LedgerFlow roles, so approval chains remain role-governed without coupling workflow persistence to a particular role record.

The initial controlled approval permissions are:

- `Workflow.Approve.Supervisor`;
- `Workflow.Approve.Manager`.

Later modules may reuse the engine with additional controlled approval permissions instead of copying workflow logic.

## Segregation of duties

When a policy requires maker/checker separation, the creator of the workflow subject cannot approve their own submission.

The inbox is server-filtered. A submitted workflow is actionable only when the authenticated user:

- is not excluded by maker/checker separation;
- holds the current step permission directly; or
- has a currently effective delegation for that permission.

Desktop visibility is not an authorization boundary.

## Delegation

Delegation is company-scoped, permission-specific and time-bounded. The controlled interval is `ValidFromUtc <= now < ValidToUtc`.

Delegation administration requires `Workflow.Delegate`. The persisted decision records the acting user and, where delegation is used, the delegating user. Expired or inactive delegation cannot satisfy an approval step.

## Emergency override

Emergency override is not an ordinary approval route. It requires the dedicated `Workflow.Override` permission, an explicit reason, optimistic-concurrency evidence and append-only audit.

The override path remains visible in the workflow record and must not be used to bypass payload integrity or ordinary authorization.

## Exact payload binding

Approval is bound to the exact persisted business payload.

`WorkflowPayloadBindingFactory` requires an 8-byte SQL Server rowversion. It derives:

- a positive payload version from that persisted rowversion; and
- a lowercase SHA-256 hash over the module-supplied canonical material payload.

A business module must recompute the binding from its current persisted state before relying on approval. If payload version or hash differs from the approved workflow, the approval is stale and the operation fails closed.

This prevents an approval obtained for one material version of a transaction from authorizing a later edit.

## Persistence and audit

Workflow persistence is company-scoped and uses SQL Server rowversion for optimistic concurrency. Policies, routes, steps, workflow instances, workflow decisions and delegations are stored independently of source-module tables so later modules can reuse the same orchestration boundary.

Submission, decisions, delegation administration, policy administration and emergency override produce attributable audit evidence through the existing append-only audit boundary.

The application database principal remains subject to the existing audit immutability controls.

## Current reusable proof

Two materially different business paths prove reuse:

### Manual Journal

Manual Journal exposes an explicit Submit for Approval operation.

When an effective Manual Journal workflow policy exists, posting is permitted only when the latest workflow for that Journal is Approved for the exact current payload binding. Missing, pending, rejected, returned or stale approval blocks posting.

If no effective workflow policy exists, the historical pre-workflow posting behavior remains unchanged.

### Supplier creation

When an effective supplier-creation policy exists, a new Supplier or Both Party is persisted inactive and pending approval.

Pending approval cannot be bypassed through ordinary Party activation. Activation after approval requires the exact current payload binding and uses the dedicated approved-activation persistence path with audit evidence.

These integrations intentionally reuse the same workflow engine rather than embedding separate approval implementations in Journal and Party services.

## API and Desktop boundary

The API remains authoritative for workflow authorization and state transitions. Desktop provides an approval inbox and decision commands but never writes workflow state directly.

The reusable HTTP contract is documented in [Workflow Approvals API](../api/workflow-approvals.md).

## Historical release boundary

The original V1 release notes and manifest record that Maker/Checker was deferred from the frozen V1 release. Those artifacts remain immutable historical evidence.

The ERP expansion requirement for the reusable Maker/Checker workflow is now implemented. This additive expansion does not rewrite the historical V1 release claim.
