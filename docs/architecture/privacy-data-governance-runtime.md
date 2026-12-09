# Privacy and Data Governance Runtime

## Purpose

LedgerFlow requires a reusable privacy-governance foundation before privacy-sensitive ERP capabilities can persist or expose personal, financial or documentary evidence.

This runtime is governed by the current privacy/compliance baseline and supports ERP-018 without claiming legal certification or replacing qualified professional review.

## Classification model

The domain defines stable data-classification values:

- Public;
- Internal;
- Confidential;
- Sensitive Personal;
- Restricted.

Financial information relating to a natural person can therefore be represented as Sensitive Personal data without embedding jurisdiction-specific interpretation into transaction code.

A linked record may strengthen classification but cannot downgrade the classification inherited from its parent record.

## Retention model

Retention policy is effective-dated and identified by a stable policy key.

The domain enforces:

- a positive bounded retention duration;
- valid effective-date windows;
- inheritance that cannot shorten the parent record's retention requirement;
- deterministic retention-until calculation;
- disposition eligibility only after the applicable retention period expires.

Expiry never means automatic deletion. The domain returns EligibleForDispositionReview so later application workflows can apply authorization, legal/tax/accounting conflict checks and attributable audit.

## Legal hold

Legal hold is independent from ordinary retention expiry.

An active legal hold blocks disposition even when the retention period has elapsed. Invalid hold timelines fail closed and do not authorize disposition.

## Document-management dependency

Document evidence must later inherit the classification and retention constraints of its linked business record. This prevents the document-management layer from inventing a weaker privacy policy than the source transaction.

The document binary remains outside financial rows under ADR-023; only governed metadata, linkage and integrity state belong in controlled persistence.

## Current implementation boundary

The runtime now includes the domain rules plus controlled SQL Server persistence for:

- effective-dated retention-policy definitions;
- one governed privacy record per company/record-type/record-id identity;
- persisted classification and retention-until metadata;
- explicit legal-hold placement/release state;
- same-company foreign keys and rowversion concurrency;
- database constraints that reject invalid classification, retention windows, duplicate active holds and incomplete release state.

Persistence is additive and does not authorize deletion. Retention expiry remains a review signal only.

The runtime also includes a controlled subject-request workflow for access, correction, portability, erasure/concealment, processing restriction, objection and consent withdrawal. Requests are company-scoped, rowversion-protected, permission-governed and attributable through append-only audit evidence.

Erasure/concealment requests re-evaluate retention and legal-hold conflicts before approval and completion. A conflict moves the request to a blocked state rather than deleting data. Completion records a controlled evidence reference and does not itself mutate governed accounting or source records.

The runtime additionally includes privacy-governance administration and a processing register for:

- effective-dated retention-policy creation and legal-hold placement/release;
- versioned privacy-notice identity with SHA-256 content evidence;
- processing purpose and deployment-configured legal-basis keys;
- data/data-subject/recipient/transfer/security-measure metadata;
- controller, processor and DPO identity/contact references where applicable;
- consent evidence and attributable withdrawal;
- processing-risk classification and fail-closed DPIA trigger/status/reference metadata.

These controls remain configurable evidence. They do not encode a legal conclusion about which basis, consent path, controller/processor relationship or DPIA outcome is correct for a production entity.

The final operational-assurance layer additionally provides:

- verifiable SHA-256 completion evidence for access and portability artifacts;
- a company-scoped privacy incident lifecycle with attributable assessment, notification evidence, rowversion concurrency and controlled closure;
- serious-harm notification due-state evidence derived from discovery time while leaving the legal serious-harm assessment to an authorized operator;
- fail-closed audit-view redaction for sensitive JSON keys and privacy-event reasons, while preserving the original append-only audit record in persistence;
- actual backup / isolated-restore privacy reconciliation covering classification, retention, legal hold, consent, access-export evidence and incident state;
- an authority-aligned DPIA trigger that fails closed for high-risk, Sensitive Personal, Restricted or cross-border processing.

Automated source-record correction, erasure or concealment remains intentionally outside a generic engine. Approved requests produce controlled evidence and must be fulfilled by a module-specific adapter that preserves accounting/tax/legal retention constraints. This prevents ERP-018 from silently mutating financial history.

ERP-018 is considered implemented only after the validated P21 tree is integrated to `main`, the exact main SHA passes all required CI gates, and closure evidence/readback is persisted.

## Non-regression

The foundation does not alter posted accounting history, Journal semantics, workflow approval policy, authorization floors, dependencies, package versions, analyzers or CI thresholds.
