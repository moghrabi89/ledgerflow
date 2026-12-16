# Reusable privacy and data-governance runtime with fail-closed retention and legal-hold controls

- **ID:** ADR-031
- **Status:** Accepted

## Context

ERP capabilities process personal, financial, and documentary records that are subject to data classification, statutory retention, legal holds, and data-subject rights (ERP-018, Jordan PDPL baseline). At the same time, LedgerFlow must preserve immutable posted accounting history (ADR-007, ADR-014) and must never auto-delete financial or documentary evidence solely because a retention timer elapsed.

## Decision

### Classification, retention, and legal-hold foundation

LedgerFlow implements a reusable, company-scoped privacy runtime in the `[privacy]` schema:

- **Classification:** five ordered tiers (`Public`, `Internal`, `Confidential`, `Sensitive Personal`, `Restricted`). Linked records (such as document evidence under ADR-023) may strengthen classification but cannot downgrade the classification inherited from their parent business record.
- **Effective-dated retention:** retention policies define bounded positive durations and effective windows. Linked records cannot shorten parent retention. Reaching retention expiry transitions a record to `EligibleForDispositionReview` — never to automatic deletion.
- **Legal hold:** independent of retention expiry. An active legal hold blocks disposition unconditionally, and database constraints prevent duplicate active holds or incomplete hold-release state.

### Subject-request workflow and processing registry

- Data-subject requests (access, correction, portability, erasure/concealment, processing restriction, objection, consent withdrawal) are company-scoped, rowversion-protected, permission-governed, and fully audited.
- Erasure or concealment requests re-evaluate active retention requirements and legal holds before approval and completion. Any conflict transitions the request to a blocked state rather than deleting governed accounting or source records.
- Processing governance registry and operational assurance records track lawful basis, processing activities, and periodic review evidence without embedding jurisdiction-specific legal certification claims into application code.

## Consequences

- Privacy controls compose safely with accounting immutability and document evidence integrity.
- Retention expiry remains a governed human-review trigger rather than a destructive background job.
- Qualified legal and compliance review remains a deployment and organizational obligation (PR-PRIVACY).
