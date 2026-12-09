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

It does not yet add:

- privacy policy administration endpoints;
- automated personal-data export/correction/redaction execution adapters;
- controller/processor/DPO registers;
- DPIA or breach workflows;
- UI masking;
- backup/restore privacy reconciliation.

Those surfaces remain required before ERP-018 can be marked implemented.

## Non-regression

The foundation does not alter posted accounting history, Journal semantics, workflow approval policy, authorization floors, dependencies, package versions, analyzers or CI thresholds.
