# Privacy Governance Administration and Processing Register

## Purpose

This surface makes LedgerFlow privacy governance deployment-configurable and attributable without hard-coding a legal conclusion into accounting transaction code.

The registry captures:

- processing purpose and deployment-defined legal-basis key;
- data categories and data-subject categories;
- recipient and cross-border-transfer metadata;
- security-measure summary;
- data classification and retention-policy linkage;
- privacy-notice key/version/hash evidence;
- controller, processor and DPO identity/contact references where applicable;
- consent-required state and attributable consent evidence;
- processing risk level and DPIA state/reference.

The Jordan Personal Data Protection authority currently publishes register instructions, privacy-policy guidance, DPIA guidance/forms, consent/withdrawal forms, and technical/organizational security measures. LedgerFlow stores these obligations as configurable evidence fields; it does not claim that a configured value is legally sufficient without qualified review.

## Authorization

- `Privacy.Governance.View` permits read-only governance surfaces.
- `Privacy.Governance.Manage` permits retention-policy creation, legal-hold placement/release, notice registration, processing-activity registration and consent grant/withdrawal.
- application services repeat the permission checks; endpoint visibility is not an authorization boundary.

## API

- `GET/POST /api/v1/privacy/governance/retention-policies`
- `POST /api/v1/privacy/governance/legal-holds`
- `POST /api/v1/privacy/governance/legal-holds/{id}/release`
- `GET/POST /api/v1/privacy/governance/notices`
- `GET/POST /api/v1/privacy/governance/processing-activities`
- `GET/POST /api/v1/privacy/governance/consents`
- `POST /api/v1/privacy/governance/consents/{id}/withdraw`

## DPIA trigger

Risk classification is deployment-controlled. A `High` processing activity cannot be registered with `DpiaStatus=NotRequired`. A completed DPIA requires a controlled evidence reference. This is an engineering fail-closed trigger, not a statutory classification engine.

## Consent and notice integrity

A consent record must reference the exact privacy-notice version linked to the processing activity. Only one active consent per subject/activity is permitted. Withdrawal is attributable, rowversion-protected and preserves historical consent evidence.

## Audit minimization

Audit events record governance keys, states and internal references. Consent audit JSON deliberately excludes subject identity and evidence-reference payloads, and withdrawal reasons remain only on the controlled consent record rather than being copied into the audit event reason.

## Retention and legal hold

Retention policies are effective-dated and legal holds are explicit. Ordinary APIs provide no delete endpoint for these controls. Legal-hold release requires rowversion and attributable reason.
