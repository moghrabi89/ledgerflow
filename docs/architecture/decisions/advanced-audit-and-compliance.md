# Advanced audit hash-chain sealing, auditor evidence packs, SoD anomaly detection, and compliance readiness governance

- **ID:** ADR-044
- **Status:** Accepted

## Context

Advanced Audit & Compliance (`ERP-017`) delivers cryptographic hash-chain sealing over the append-only accounting audit trail, tamper-evident auditor evidence packs with deep recursive Jordan PDPL PII and secret redaction, cross-module Segregation of Duties (SoD) and anomaly detection across live transactional actor columns, governed compliance findings and professional-review attestation tracking, unified readiness aggregation across all six professional review checkpoints (`PR-TAX`, `PR-EINV`, `PR-IFRS`, `PR-PAYROLL`, `PR-PRIVACY`, `PR-MARKET`), and bilingual executive compliance summary printing and raster PDF export. Its closure guarantee is that external and internal auditors can cryptographically verify continuous `audit.AuditEvent` integrity and export redacted, tamper-evident evidence packs while operational governance surfaces SoD conflicts, anomalies, and `PR-*` checkpoint readiness **without** mutating `audit.AuditEvent`, altering prior immutability triggers, leaking personal data or secrets, or making unauthorized legal/regulatory certification claims.

LedgerFlow already provides the append-only audit trail, SQL Server RBAC and immutability guards, workflow engine, privacy governance runtime, document evidence integrity, output rendering, and operational foundations that Advanced Audit & Compliance must consume rather than duplicate (`ADR-003`, `ADR-004`, `ADR-007`, `ADR-010`, `ADR-012`, `ADR-013`, `ADR-014`, `ADR-015`, `ADR-017`, `ADR-019`, `ADR-021`, `ADR-023`, `ADR-024`, `ADR-028`, `ADR-030`, `ADR-031`, `ADR-032`, `ADR-033`, `ADR-035`, `ADR-039`, `ADR-040`, `ADR-043`):

- **Append-Only Audit Separation (`ADR-012`):** `audit.AuditEvent` captures same-transaction business and security events (`Id`, `CompanyId`, `UserId`, `EventType`, `EntityType`, `EntityId`, `DocumentNo`, `OccurredAtUtc`, `ClientMachine`, `CorrelationId`, `Reason`, `BeforeJson`, `AfterJson`, `PayloadHash`) protected by SQL Server trigger `51001` (`'audit.AuditEvent is append-only.'`) and least-privilege `ledgerflow_app` permissions (`GRANT SELECT, INSERT ON SCHEMA::[audit]` with `DENY UPDATE, DELETE ON OBJECT::[audit].[AuditEvent]`).
- **Database Financial Immutability Guards (`ADR-032`, `ADR-039`–`ADR-043`):** SQL Server triggers `51002`–`51041` enforce storage-engine immutability across posted journals, subledgers, period/year-end closes, IFRS mappings, financial statements, budgets, and payroll records.
- **Approval Workflow Engine (`ERP-013`, `ADR-030`):** `WorkflowInstance` and `WorkflowInstanceStep` persist authoritative maker, requester, and approver actor identities alongside `RowVersion` + SHA-256 payload bindings.
- **Privacy & Data Governance Runtime (`ERP-018`, `ADR-031`, `PR-PRIVACY`):** The `[privacy]` schema governs classification tiers, effective-dated retention, legal holds, and data-subject workflows aligned to Jordan PDPL.
- **Document Storage & Evidence Integrity (`ADR-023`):** Establishes deterministic SHA-256 integrity hashing and tamper-evident artifact lineage.
- **Output Rendering & PDF Export (`ADR-028`):** Establishes WPF `FixedDocument` plus the project-owned deterministic raster PDF writer for bilingual executive compliance summaries without third-party PDF packages.
- **Transport Security & Maintenance Mode (`ADR-033`):** Enforces fail-closed write blocking (`FinancialWriteMetadata.Instance`) with HTTP `503` (`MAINTENANCE_MODE_ACTIVE`) during maintenance windows.

Implementing advanced audit and compliance capabilities without explicit architectural boundaries introduces five severe failure modes:

1. **Mutating `audit.AuditEvent` or weakening trigger `51001`:** Adding hash-chain columns (`AddColumn`) directly onto `audit.AuditEvent` or modifying trigger `51001` to backfill chain hashes would violate strict append-only audit semantics (`ADR-012`), break schema isolation, and undermine auditor confidence in historical audit rows.
2. **Schema-RBAC mismatch on mutable governance state:** Placing mutable compliance findings or attestation lifecycle tables inside `SCHEMA::[audit]` would either fail at runtime because `ledgerflow_app` holds `SELECT, INSERT` only on `SCHEMA::[audit]`, or force broadening `UPDATE` privileges on `SCHEMA::[audit]` and weakening audit-schema isolation.
3. **PDPL PII and secret leakage in exported auditor evidence packs:** Exporting raw `audit.AuditEvent.BeforeJson` / `AfterJson` or operational snapshots directly into auditor bundles risks exposing employee national IDs, IBANs, personal contact information, individual salaries, authentication tokens, password hashes, or integration secrets (`ADR-031`, `PR-PRIVACY`).
4. **Superficial SoD checks disconnected from live actor columns:** Evaluating Segregation of Duties only against static role assignments misses runtime self-approval, maker-equals-poster, or initiator-equals-completer violations across `WorkflowInstance`/`WorkflowInstanceStep`, `JournalEntry`, `PeriodCloseRunRecord`, and `PayrollRun`.
5. **Conflating technical readiness with external legal certification:** Presenting an internal readiness dashboard as legal, tax, e-invoicing, IFRS, payroll, privacy, or market certification would violate non-claim governance boundaries across `PR-TAX`, `PR-EINV`, `PR-IFRS`, `PR-PAYROLL`, `PR-PRIVACY`, and `PR-MARKET`.

## Decision

Advanced Audit & Compliance (`ERP-017`) is implemented as a dedicated governance and assurance module (`LedgerFlow.Domain.Compliance` and its persistence, application, API, and Desktop adapters) built strictly on four additive sidecar tables split across `SCHEMA::[audit]` and `SCHEMA::[acct]`, preserving `audit.AuditEvent` and triggers `51001`–`51041` completely untouched.

### Append-only hash-chain sealing sidecar (`audit.AuditChainSeal`, trigger `51042`)

1. **Zero `AddColumn` on `audit.AuditEvent` and trigger `51001` untouched:**
   - `audit.AuditEvent` receives **zero** schema alterations (`AddColumn` prohibited) and trigger `51001` remains completely unmodified.
2. **Deterministic SHA-256 hash-chain sealing in `audit.AuditChainSeal` (`SCHEMA::[audit]`):**
   - Company-scoped seal records (`audit.AuditChainSeal`) seal contiguous, monotonically ordered `audit.AuditEvent` ranges (`FromAuditEventId` through `ToAuditEventId`, `EventCount`, `SequenceNumber`) per company.
   - Each seal computes a deterministic lowercase SHA-256 `ChainHash` over the canonical previous seal hash (`PreviousChainHash`, or a fixed zero-genesis digest for `SequenceNumber = 1`), company identifier, bounded event range, and canonical per-event cryptographic digest (`Id`, `CompanyId`, `UserId`, `EventType`, `EntityType`, `EntityId`, `DocumentNo`, `OccurredAtUtc`, `CorrelationId`, `PayloadHash` / canonical JSON digest).
   - Chain verification recomputes every seal link in sequence from genesis through the latest seal and verifies both seal-to-seal linkage and underlying `audit.AuditEvent` row integrity, failing closed with exact tamper/gap diagnostics if any sealed row was altered, deleted, or diverged.
   - Because `audit.AuditChainSeal` is strictly append-only (`SELECT, INSERT` only for `ledgerflow_app`), it resides in `SCHEMA::[audit]` and is guarded from Day 1 by **SQL Server trigger `51042`** (`AFTER UPDATE, DELETE`) rejecting any modification or deletion.

### Tamper-evident auditor evidence packs (`audit.AuditEvidencePack`, trigger `51043`) & deep recursive PDPL PII + secret redaction (`ADR-031`)

1. **Immutable evidence pack ledger (`audit.AuditEvidencePack`, `SCHEMA::[audit]`):**
   - Auditor evidence packs bundle company-scoped, time-bounded audit events, hash-chain seal proofs, compliance findings, SoD/anomaly scan summaries, and `PR-*` readiness/attestation metadata into a deterministic canonical JSON manifest.
   - `audit.AuditEvidencePack` persists the pack metadata, scope window, redaction policy version, redaction count, canonical `PackSha256` digest, and immutable redacted payload/manifest reference in `SCHEMA::[audit]`, guarded from Day 1 by **SQL Server trigger `51043`** (`AFTER UPDATE, DELETE`) enforcing strict append-only immutability.
2. **Deep recursive PDPL PII + secret JSON redaction (`ADR-031`, `PR-PRIVACY`):**
   - Before any `BeforeJson`, `AfterJson`, or domain snapshot is serialized into an auditor evidence pack, a mandatory deep recursive JSON redaction pipeline traverses every nested JSON object, array, and embedded JSON string.
   - Redaction replaces sensitive keys and pattern-matched values—including Jordan PDPL personal identifiers (national IDs, passport numbers, IBANs, bank account numbers, personal emails, phone numbers, home addresses, employee names/individual salary fields) and technical secrets (passwords, password hashes, bearer/session tokens, API keys, client secrets, signing keys, connection strings)—with deterministic redaction markers (`"[REDACTED]"`) while preserving structural audit lineage and non-PII operational identifiers (`CompanyId`, entity IDs, document numbers, timestamps, event types, actor IDs).
   - The pack's tamper-evident `PackSha256` hash is computed strictly over the **post-redaction** canonical JSON payload so independent verification reproduces the exact hash without ever storing or exporting raw PII or secrets.

### Schema split for mutable governance tables (`SCHEMA::[acct]`, triggers `51044`–`51045`)

- Because `ledgerflow_app` holds `SELECT, INSERT` only on `SCHEMA::[audit]` (never `UPDATE` or `DELETE`), mutable compliance governance state MUST NOT reside in `SCHEMA::[audit]`.
- Both governance lifecycle tables reside in `SCHEMA::[acct]`, consuming existing least-privilege `ledgerflow_app` grants without widening `SCHEMA::[audit]` permissions:
  1. **`acct.ComplianceFinding` (Day-1 SQL trigger `51044`):** Persists company-scoped compliance, audit-chain, SoD, and anomaly findings (`FindingCode`, `Category`, `Severity`, `SourceModule`, `SubjectEntityType`, `SubjectEntityId`, `Status` such as `Open`/`Acknowledged`/`Remediated`/`Dismissed`, remediation notes, `RowVersion`, and attribution). Trigger `51044` blocks `DELETE` unconditionally and rejects unauthorized mutations of terminal (`Remediated`/`Dismissed`) findings while permitting governed status transitions on open/acknowledged findings.
  2. **`acct.ComplianceAttestation` (Day-1 SQL trigger `51045`):** Persists company-scoped professional-review and governance attestation records linked to one of the six `PR-*` checkpoints (`PR-TAX`, `PR-EINV`, `PR-IFRS`, `PR-PAYROLL`, `PR-PRIVACY`, `PR-MARKET`), capturing reviewer/firm reference, authoritative scope, `AttestedAtUtc`, `ExpiresAtUtc`, status (`Active`/`Superseded`/`Revoked`), `RowVersion`, and immutable evidence hash. Trigger `51045` blocks `DELETE` unconditionally and rejects mutation of historical attestation evidence columns (permitting only governed `Active -> Superseded` or `Active -> Revoked` status transitions).

### Cross-module Segregation of Duties (SoD) & anomaly detection over actual actor columns

- Compliance scanning evaluates real persisted transactional actor columns across operational modules rather than relying solely on static role definitions:
  - **Approval Workflows (`WorkflowInstance` / `WorkflowInstanceStep`, `ADR-030`):** Detects maker/requester self-approval (`RequestedByUserId == DecidedByUserId`), bypassed approval chains, or stale-binding overrides.
  - **General Ledger (`JournalEntry`, `ADR-005`, `ADR-020`):** Detects creator-equals-poster conflicts (`CreatedByUserId == PostedByUserId` where maker/checker is required), backdated postings relative to period boundaries, off-hours/weekend posting spikes, and abnormal reversal ratios.
  - **Period & Year-End Closing (`PeriodCloseRunRecord`, `ADR-039`):** Detects single-actor close initiation/completion or unauthorized/repeated period reopenings (`InitiatedByUserId`, `CompletedByUserId`, `ReopenedByUserId`).
  - **Payroll Runs (`PayrollRun`, `ADR-043`):** Detects single-actor payroll creation/calculation/approval/posting or reversal conflicts and expired `PR-PAYROLL` activation attempts.
  - **Audit Integrity (`AuditEvent` / `AuditChainSeal`):** Detects unsealed audit-event lags, sequence discontinuities, or chain verification failures.
- Detected conflicts and anomalies persist deterministically as company-scoped `acct.ComplianceFinding` records with non-PII entity references and remediation tracking.

### Unified `PR-*` checkpoint readiness aggregation & strict non-claim boundary

- The compliance readiness aggregator consolidates live technical readiness indicators and recorded `acct.ComplianceAttestation` status across all **six** professional review checkpoints:
  1. **`PR-TAX`** — Tax configuration, effective-dated rate provenance (`ADR-021`, `ADR-026`), and tax-line integrity.
  2. **`PR-EINV`** — Jordan national e-invoicing (JoFotara) adapter boundary, queue hygiene, and evidence lineage (`ADR-035`).
  3. **`PR-IFRS`** — IFRS account-mapping coverage, statement derivation lineage, and unmapped-account checks (`ADR-040`, `ADR-041`).
  4. **`PR-PAYROLL`** — Effective-dated statutory payroll rule governance and `<= 366`-day regime activation gate (`ADR-043`).
  5. **`PR-PRIVACY`** — Jordan PDPL `[privacy]` classification, retention, legal-hold, DSR posture, and redaction verification (`ADR-031`).
  6. **`PR-MARKET`** — Commercial/market deployment readiness, bilingual output governance, and external disclosure controls.
- **Strict non-claim boundary:** Technical readiness indicators, passing automated scans, and internal attestation records **NEVER** constitute external legal, tax, e-invoicing, IFRS accounting, statutory payroll, Jordan PDPL privacy, or regulatory market sign-off. Every API response, Desktop dashboard view, and printed/PDF executive summary MUST explicitly label technical readiness separately from independent external professional certification.

### Granular `Audit.*` / `Compliance.*` permissions (`ADR-010`) and bilingual `FixedDocument` + raster PDF executive summary (`ADR-028`)

- **Authorization (`ADR-010`):** All `/api/v1/compliance/*` operations are gated by company-scoped granular permissions separating read, sealing, evidence-pack export, finding governance, and attestation recording (`Audit.Read`, `Audit.Seal`, `Audit.ExportPack`, `Compliance.Read`, `Compliance.ManageFindings`, `Compliance.ManageAttestations`).
- **Bilingual Executive Compliance Summary (`ADR-028`, `ADR-024`):** Desktop clients render bilingual (English/Arabic) executive compliance summaries from server-approved DTOs through `PrintLayoutDocument` -> `FixedDocumentRenderer` -> project-owned deterministic raster PDF writer, with zero third-party PDF packages and zero client-side recalculation.

## Invariants

- **Zero `AddColumn` on `audit.AuditEvent` and pre-existing tables:** No column, constraint, or trigger change is made to `audit.AuditEvent` or any prior table; SQL Server trigger `51001` and triggers `51002`–`51041` remain completely untouched.
- **Strict schema RBAC alignment:** Append-only `audit.AuditChainSeal` (trigger `51042`) and `audit.AuditEvidencePack` (trigger `51043`) live in `SCHEMA::[audit]` (`SELECT, INSERT` only for `ledgerflow_app`); mutable governance tables `acct.ComplianceFinding` (trigger `51044`) and `acct.ComplianceAttestation` (trigger `51045`) live in `SCHEMA::[acct]` without widening `SCHEMA::[audit]` grants.
- **Verifiable hash-chain continuity:** Every `audit.AuditChainSeal` chains deterministically from the prior seal's `ChainHash` (or genesis) over contiguous `audit.AuditEvent` IDs; any missing, altered, or out-of-order audit row fails verification deterministically.
- **Deep recursive PDPL PII & secret redaction:** No auditor evidence pack may contain unredacted personal identifiers, individual payroll PII, passwords, tokens, or secrets anywhere in nested JSON payloads (`ADR-031`, `PR-PRIVACY`); `PackSha256` seals the post-redaction canonical payload.
- **Actor-column SoD fidelity:** SoD and anomaly scans inspect actual persisted actor columns (`WorkflowInstance`/`WorkflowInstanceStep`, `JournalEntry`, `PeriodCloseRunRecord`, `PayrollRun`, etc.) within strict company tenant scope.
- **Strict non-claim boundary across all 6 `PR-*` checkpoints:** No readiness indicator, scan pass, or `acct.ComplianceAttestation` record implies external legal or regulatory certification for `PR-TAX`, `PR-EINV`, `PR-IFRS`, `PR-PAYROLL`, `PR-PRIVACY`, or `PR-MARKET`.
- **Fail-closed Maintenance Mode & authorization:** All mutating `/api/v1/compliance/*` endpoints attach `FinancialWriteMetadata.Instance` (HTTP `503` during Maintenance Mode per `ADR-033`) and enforce granular `Audit.*` / `Compliance.*` permissions (`ADR-010`).

## Consequences

- External and internal auditors gain cryptographic proof that `audit.AuditEvent` history is continuous and unaltered without ever touching the append-only `audit.AuditEvent` table or trigger `51001`.
- Least-privilege SQL Server security (`ledgerflow_app` restricted to `SELECT, INSERT` on `SCHEMA::[audit]`) is preserved intact while supporting governed compliance finding remediation and attestation lifecycles in `SCHEMA::[acct]`.
- Auditor evidence packs can be shared safely under Jordan PDPL (`ADR-031`, `PR-PRIVACY`) because deep recursive redaction strips personal data and secrets before cryptographic hashing and export.
- Executive stakeholders gain a unified bilingual view of SoD/anomaly posture and `PR-*` checkpoint readiness while maintaining legally accurate boundaries around external professional review.
- **Local Windows 11 x64 LAN deployment constraints:** All 4 additive sidecar tables (`audit.AuditChainSeal`, `audit.AuditEvidencePack`, `acct.ComplianceFinding`, `acct.ComplianceAttestation`), Day-1 SQL Server triggers (`51042`–`51045`), recursive redaction engine, cross-module SoD/anomaly scanner, `/api/v1/compliance/*` endpoints, and WPF `FixedDocument` + project-owned deterministic raster PDF executive summary rendering (`ADR-028`) run entirely on-premises on Windows 11 x64 workstations/LAN hosts with SQL Server 2025 Express (`ADR-004`). No external SIEM, cloud compliance service, third-party PDF library, or Windows Server-only component is required.

## Compliance with platform invariants

- **ADR-003 (API-mediated access):** Desktop clients access audit seals, evidence packs, SoD/anomaly scans, findings, attestations, `PR-*` readiness, and executive summaries exclusively through `/api/v1/compliance/*` REST endpoints.
- **ADR-004 (SQL Server 2025 Express):** All 4 additive sidecar tables, composite tenant-safe foreign keys, and Day-1 SQL Server triggers `51042`–`51045` run natively on SQL Server 2025 Express on Windows 11 x64.
- **ADR-007 & ADR-032 (Immutability & SQL guards):** Day-1 triggers `51042`–`51045` protect append-only seals/packs and governed compliance records at the storage engine boundary without modifying trigger `51001` or triggers `51002`–`51041`.
- **ADR-010 (Policy authorization):** All endpoints enforce granular company-scoped `Audit.*` and `Compliance.*` permissions.
- **ADR-012, ADR-013 & ADR-014 (Audit separation, idempotency & retention):** `audit.AuditEvent` remains untouched and append-only; mutating compliance commands enforce idempotency keys and emit non-PII audit attribution; seals, packs, and governance history are permanently retained.
- **ADR-015 & ADR-024 (Bilingual collation & localization):** Compliance findings, attestation notes, readiness labels, and executive summary outputs support English and Arabic natively.
- **ADR-017 (Responsibility-based naming):** All domain types, sidecar tables, API routes, permissions, and permanent documentation use responsibility-based domain names without planning-stage identifiers.
- **ADR-021 & ADR-023 (Regulatory governance & evidence integrity):** Deterministic SHA-256 sealing and pack digests preserve verifiable evidence lineage without embedding external regulatory certification claims.
- **ADR-028 (PDF export renderer):** Bilingual executive compliance summaries render through WPF `FixedDocument` + the project-owned deterministic raster PDF writer with zero third-party PDF packages and zero client-side recalculation.
- **ADR-030 (Approval workflow engine):** SoD detection inspects live `WorkflowInstance` and `WorkflowInstanceStep` actor columns to surface maker/checker violations.
- **ADR-031 (Privacy & data governance):** Deep recursive JSON redaction removes Jordan PDPL PII and secrets prior to evidence-pack hashing/export and respects `[privacy]` governance posture (`PR-PRIVACY`).
- **ADR-033 (Maintenance Mode):** All mutating `/api/v1/compliance/*` endpoints attach `FinancialWriteMetadata.Instance` and fail closed with HTTP `503` (`MAINTENANCE_MODE_ACTIVE`) during Maintenance Mode.

## Related requirements

- `ERP-017` (Advanced Audit & Compliance)
- `ERP-013` (Maker/Checker Workflow), `ERP-016` (Payroll & Employee Accounting), `ERP-018` (Privacy & Data Governance)
- `ADR-012`, `ADR-023`, `ADR-028`, `ADR-030`, `ADR-031`, `ADR-032`, `ADR-033`, `ADR-035`, `ADR-039`, `ADR-040`, `ADR-043`
- Compliance & professional review checkpoints: `PR-TAX`, `PR-EINV`, `PR-IFRS`, `PR-PAYROLL`, `PR-PRIVACY`, `PR-MARKET`

## Verification

Automated domain, persistence, SQL Server, API, and end-to-end acceptance tests must verify:

1. Append-only hash-chain sealing (`audit.AuditChainSeal`) produces deterministic SHA-256 chain links across contiguous `audit.AuditEvent` ranges and detects tampered or missing sealed events fail-closed.
2. Auditor evidence pack generation (`audit.AuditEvidencePack`) executes deep recursive PDPL PII and secret JSON redaction across nested objects/arrays and seals the post-redaction canonical payload with a verifiable `PackSha256` digest.
3. Cross-module SoD and anomaly detection accurately flags actor-column conflicts across `WorkflowInstance`/`WorkflowInstanceStep`, `JournalEntry`, `PeriodCloseRunRecord`, and `PayrollRun` within strict company isolation.
4. Mutable governance lifecycles (`acct.ComplianceFinding` and `acct.ComplianceAttestation`) enforce governed transitions, block destructive deletes, and preserve `SCHEMA::[audit]` least-privilege (`SELECT, INSERT` only for `ledgerflow_app`).
5. Unified `PR-*` checkpoint readiness aggregation reports all six checkpoints (`PR-TAX`, `PR-EINV`, `PR-IFRS`, `PR-PAYROLL`, `PR-PRIVACY`, `PR-MARKET`) with explicit non-claim disclaimers separating technical readiness from external legal sign-off.
6. Zero `AddColumn` on `audit.AuditEvent` or any pre-existing table; Day-1 SQL Server triggers `51042`–`51045` enforce storage-engine immutability while trigger `51001` and triggers `51002`–`51041` remain completely untouched.
7. Granular `Audit.*` / `Compliance.*` permissions, Maintenance Mode HTTP `503` blocking (`FinancialWriteMetadata.Instance`), and bilingual `FixedDocument` + deterministic raster PDF executive compliance summary rendering (`ADR-028`) succeed end-to-end.
