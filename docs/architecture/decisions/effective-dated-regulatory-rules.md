# Tax and regulated configuration use versioned effective-dated rules

- **ID:** ADR-021
- **Status:** Accepted

## Context

Jordan tax, e-invoicing, payroll/statutory and other regulated configuration can change over time. Hard-coded rates or parameters would make historical behavior opaque and could apply stale rules to new transactions.

The expansion authority requires effective dates, source provenance, current-authority refresh before production activation and professional review where required.

## Decision

Tax rates and other regulated calculation/configuration parameters are represented as versioned, effective-dated rules with source provenance.

At minimum, a regulated rule version records:

- stable rule/configuration identity;
- version;
- effective date or effective interval as the owning module requires;
- authoritative source/provenance reference;
- captured source/version metadata where available;
- activation/status metadata;
- attributable configuration audit evidence.

No tax percentage, payroll/statutory rate or equivalent regulated parameter is hard-coded into UI or business logic.

Before production activation of a changed regulated rule set, the implementation must reload the current official authority, compare effective dates/technical guidance, record the delta, classify the change, run the affected test matrix, obtain professional review where required, persist source/version/effective-date evidence and complete deployment readback.

A newly effective rule does not rewrite posted historical financial payload. Historical calculations remain reproducible from the rule/configuration version that governed them.

## Invariants

- Current authoritative sources outrank stale summaries.
- Configuration changes do not bypass the central financial posting boundary.
- Posted history is not mutated to adopt a later rule version.
- Regulatory configuration activation is auditable.
- No production compliance claim is inferred merely from software implementation.

## Consequences

- Tax and statutory calculations can be reproduced by date/version.
- Rule changes become governed data/configuration changes rather than emergency code edits where the contract permits.
- Contract/accounting/legal-review changes still require the corresponding governed change path.
- Production activation can be blocked when authority or professional evidence is stale or unresolved.

## Related requirements

`ERP-003`, `ERP-004`, `ERP-016`, `ERP-015`, `ERP-017` and applicable reporting/close requirements.

## Verification

Tests must cover effective-date boundaries, prior-version reproducibility, configuration-change audit, calculation/rounding behavior, reversal/credit behavior where applicable and a fail-closed production activation path when required authority evidence is missing or stale.
