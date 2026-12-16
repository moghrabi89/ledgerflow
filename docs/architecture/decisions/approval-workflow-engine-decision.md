# Centralized maker/checker approval workflow engine with exact payload binding

- **ID:** ADR-030
- **Status:** Accepted

## Context

Financial and master-data governance across LedgerFlow modules (party onboarding, purchasing orders, supplier documents, and future ERP workflows) requires configurable maker/checker approvals, multi-step amount routing, delegation, and emergency override controls.

Embedding separate approval state machines inside each business module would duplicate authorization logic, risk inconsistent segregation-of-duties checks, and allow a draft record to be modified after approval without invalidating the approval decision.

## Decision

### Shared `[wf]` persistence and state machine

LedgerFlow provides one reusable, company-scoped approval engine in the `[wf]` schema (`Policy`, `ApprovalRoute`, `ApprovalRouteStep`, `Workflow`, `WorkflowStep`, `Delegation`).

Business modules supply the subject identity, monetary amount, and canonical material payload; the workflow engine owns policy resolution, routing, step state (`Draft`, `Submitted`, `Approved`, `Rejected`, `Returned`, `Posted`, `Cancelled`), authorization, delegation, and append-only audit.

### Permission-governed routing and segregation of duties

- Policies are effective-dated per `(PolicyKey, SubjectType)` with non-overlapping amount routes and contiguous step sequences starting at step 1.
- Each step names a central security permission (initially `Workflow.Approve.Supervisor` and `Workflow.Approve.Manager`) rather than coupling workflow routes to hardcoded role IDs.
- When maker/checker separation is enabled, the submitting user cannot approve their own submission. Inbox queries are server-filtered; UI visibility is never an authorization boundary.
- Delegations are company-scoped, permission-specific, and strictly time-bounded (`ValidFromUtc <= now < ValidToUtc`), administered under `Workflow.Delegate`. Acting and delegating user identities are both recorded.
- Emergency override requires `Workflow.Override`, a mandatory reason, optimistic-concurrency verification, and append-only audit.

### Exact payload binding

`WorkflowPayloadBindingFactory` derives a binding from the persisted 8-byte SQL Server `RowVersion` and a lowercase SHA-256 hash of the module's canonical material payload. Before executing a gated action (such as posting or issuing), the consuming module recomputes the binding from current persisted state; any mismatch fails closed as a stale approval.

## Consequences

- Every gated business module inherits consistent segregation of duties, delegation, override auditing, and tamper-evident payload binding.
- Modifying a draft after approval automatically invalidates the approval without requiring per-module ad-hoc invalidation triggers.
- Consuming modules must define deterministic canonical material payloads and maintain `RowVersion` concurrency tokens.
