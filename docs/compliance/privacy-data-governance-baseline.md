# Privacy & Data Governance Baseline

## Purpose

This baseline governs `ERP-018` and privacy-sensitive ERP capabilities, especially Payroll, Parties, Documents, Audit and integrations.

## Current Jordan authority state

Jordan Personal Data Protection Law No. 24 of 2023 and current Ministry of Digital Economy and Entrepreneurship materials are registered in `authority-registry.md`.

The Ministry's current FAQ states that the law took effect on **2024-03-17** and treats financial information as sensitive personal data. The Ministry currently publishes 2025 regulations/instructions/guidance covering disclosure, DPO accreditation, Council operations, controller/processor/DPO registers, technical/organizational security measures, privacy-policy guidance and DPIA guidance/forms.

Applicability/interpretation for a production entity remains subject to qualified Jordan legal/privacy review.

## Data governance model

The ERP expansion must maintain:

- personal/sensitive-data inventory;
- data classification;
- processing purpose/legal-basis metadata where applicable;
- consent record where legally required;
- privacy notice/version linkage;
- controller/processor/DPO governance metadata where applicable;
- retention schedule and legal hold;
- subject access/correction/export request workflow;
- deletion/hiding request workflow with accounting/tax/legal-retention conflict checks;
- breach/incident workflow;
- masking/redaction in UI/logs/diagnostics;
- privacy audit evidence;
- backup/restore privacy reconciliation;
- DPIA trigger for high-risk processing.

## Financial-retention conflict rule

A privacy request may not silently destroy accounting/tax/legal evidence that must be retained. Conflicts are explicitly classified, blocked from automatic deletion and routed to authorized professional/legal decision.

Posted accounting history retains ADR-014/ADR-023 protections.

## Privacy by module

- **Payroll:** employee identity, compensation, deductions, financial/possibly other sensitive data; strict least privilege and masking.
- **Parties:** natural-person customer/supplier data is classified and purpose/retention governed.
- **Documents:** attachments inherit classification/retention/legal-hold policy from linked records.
- **Audit:** event evidence avoids unnecessary secret/sensitive payload while preserving attribution.
- **Integrations:** only required data is transmitted; secrets and sensitive diagnostics are redacted.
- **Backups:** retention/access/restore processes must reconcile privacy policy with financial evidence obligations.

## Security baseline

Authenticated-by-default API, server-side authorization, least privilege, maker/checker where applicable, no secrets in logs, secure attachment handling, malware-scanning hook, input validation, TLS deployment, dependency audit, SAST/CodeQL, release provenance and incident workflow remain applicable.

## Acceptance evidence

Privacy-sensitive implementation must test:

- authorization and least privilege;
- masking/redaction;
- classification/retention inheritance;
- subject-request workflow states;
- retention/legal-hold deletion block;
- audit attribution;
- backup/restore reconciliation;
- DPIA trigger/configuration where applicable;
- breach/incident workflow;
- export correctness and unauthorized access rejection.

## Claim policy

The baseline is an engineering control. Production PDPL-compliance claims require current authority refresh and qualified Jordan privacy/legal review for the exact deployment, data flows and organization.
