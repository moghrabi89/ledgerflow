# Advanced Audit & Compliance — architecture and governance invariants

Requirement: `ERP-017` Advanced Audit & Compliance. Closure condition: Append-only SHA-256 hash-chain sealing (`audit.AuditChainSeal`, SQL trigger `51042`) and tamper-evident auditor evidence packs (`audit.AuditEvidencePack`, SQL trigger `51043`) in `SCHEMA::[audit]` with **zero `AddColumn` on `audit.AuditEvent`** and **SQL trigger `51001` untouched**; deep recursive Jordan PDPL PII and secret JSON redaction (`ERP-018`, `ADR-031`, `PR-PRIVACY`); mutable compliance findings (`acct.ComplianceFinding`, SQL trigger `51044`) and professional-review attestations (`acct.ComplianceAttestation`, SQL trigger `51045`) isolated in `SCHEMA::[acct]` to preserve least-privilege `ledgerflow_app` `SELECT, INSERT` grants on `SCHEMA::[audit]`; cross-module Segregation of Duties (SoD) and anomaly detection over live actor columns (`WorkflowInstance`/`WorkflowInstanceStep`, `JournalEntry`, `PeriodCloseRunRecord`, `PayrollRun`, etc.); unified readiness aggregation across all six professional review checkpoints (`PR-TAX`, `PR-EINV`, `PR-IFRS`, `PR-PAYROLL`, `PR-PRIVACY`, `PR-MARKET`) without claiming external legal sign-off; granular `Audit.*`/`Compliance.*` permissions (`ADR-010`); Maintenance Mode write blocking (`ADR-033`); and bilingual `FixedDocument` + deterministic raster PDF executive compliance summary output (`ADR-028`) operate end-to-end on the local Windows 11 x64 LAN baseline.

Decision authority: ADR-044, within ADR-003 (API-mediated access), ADR-004 (SQL Server 2025 Express), ADR-007 (posted immutability & reversal), ADR-010 (local auth & policy authorization), ADR-012 (audit separation), ADR-013 (financial command idempotency), ADR-014 (posted history retention), ADR-015 (bilingual collation), ADR-017 (responsibility-based naming), ADR-019 (ERP module boundaries), ADR-021 (effective-dated regulatory rules), ADR-023 (document storage & evidence integrity), ADR-024 (bilingual localization), ADR-028 (PDF export renderer), ADR-030 (approval workflow engine), ADR-031 (privacy & data governance), ADR-032 (database financial immutability guards), ADR-033 (transport security & Maintenance Mode), ADR-035 (Jordan national e-invoicing), ADR-039 (period/year-end closing), ADR-040 (IFRS accounting readiness), and ADR-043 (payroll & employee accounting).

## Existing foundations consumed

| Need | Existing capability | Use |
|---|---|---|
| Append-only audit event stream | `audit.AuditEvent`, SQL trigger `51001`, `ledgerflow_app` `SELECT, INSERT` on `SCHEMA::[audit]` (`ADR-012`) | Serves as the immutable source stream sealed in contiguous ranges by `audit.AuditChainSeal` without altering `audit.AuditEvent` or trigger `51001` |
| Least-privilege SQL Server schema isolation | `SCHEMA::[audit]` (`SELECT, INSERT`) vs `SCHEMA::[acct]` (`SELECT, INSERT, UPDATE, DELETE`) for `ledgerflow_app` (`ADR-004`, `ADR-032`) | Keeps append-only seals/packs in `SCHEMA::[audit]` while placing mutable governance tables (`ComplianceFinding`, `ComplianceAttestation`) in `SCHEMA::[acct]` |
| Live operational actor columns | `WorkflowInstance`, `WorkflowInstanceStep`, `acct.JournalEntry`, `acct.PeriodCloseRunRecord`, `acct.PayrollRun` (`ADR-005`, `ADR-030`, `ADR-039`, `ADR-043`) | Inspected read-only by the cross-module SoD & anomaly engine to detect maker/checker, creator/poster, and close/payroll actor conflicts |
| PDPL privacy & data governance | `[privacy]` schema runtime (`ERP-018`, `ADR-031`, `PR-PRIVACY`) | Feeds privacy readiness signals and underpins the deep recursive PII + secret redaction policy for auditor evidence packs |
| Deterministic evidence hashing | SHA-256 canonical payload integrity (`ADR-023`, `ADR-030`) | Seals `audit.AuditChainSeal` links and post-redaction `audit.AuditEvidencePack` manifests with reproducible lowercase SHA-256 digests |
| Bilingual print & deterministic PDF output | `PrintLayoutDocument` -> `FixedDocumentRenderer` -> project-owned raster PDF writer (`ADR-028`) | Renders bilingual English/Arabic executive compliance summaries directly from server-approved DTOs with zero third-party PDF packages |
| SQL storage-engine immutability | Existing SQL triggers `51001`–`51041` (`ADR-012`, `ADR-032`, `ADR-039`–`ADR-043`) | Preserved completely unmodified; complemented by Day-1 triggers `51042`–`51045` |
| Maintenance Mode write protection | `MaintenanceModeMiddleware` & `FinancialWriteMetadata.Instance` (`ADR-033`) | Fails closed with HTTP `503` (`MAINTENANCE_MODE_ACTIVE`) on all mutating `/api/v1/compliance/*` endpoints |

## Domain rules, hash-chain sealing, SoD & anomaly detection, and compliance governance

All hash-chain computations, recursive JSON redaction, SoD/anomaly evaluations, and `PR-*` readiness aggregations execute strictly server-side within company tenant boundaries. Client-side hash calculation, redaction, or readiness overrides are prohibited.

### Append-only SHA-256 hash-chain sealing (`audit.AuditChainSeal`)

- **Contiguous range sealing:** Each company maintains a strictly sequential chain (`SequenceNumber = 1, 2, ...`) in `audit.AuditChainSeal` covering contiguous `audit.AuditEvent` rows (`FromAuditEventId`..`ToAuditEventId`, `EventCount > 0`).
- **Deterministic canonical chain digest:**
  - Genesis (`SequenceNumber = 1`) anchors to a fixed 64-character zero hex string (`PreviousChainHash`).
  - Each subsequent seal links to the immediately preceding seal's `ChainHash`.
  - `ChainHash` is computed as lowercase SHA-256 over the canonical serialization of `(CompanyId, SequenceNumber, PreviousChainHash, FromAuditEventId, ToAuditEventId, EventCount)` combined with the ordered canonical per-event digest of every `audit.AuditEvent` row in the range (`Id`, `CompanyId`, `UserId`, `EventType`, `EntityType`, `EntityId`, `DocumentNo`, `OccurredAtUtc`, `CorrelationId`, `PayloadHash` / canonical JSON digest).
- **Fail-closed verification:** Verification walks the company's seal chain from genesis to head, recomputing every `ChainHash` from live `audit.AuditEvent` rows and reporting exact mismatch diagnostics (broken link, missing event, altered payload, or unsealed tail count) if any divergence is detected.

### Tamper-evident auditor evidence packs (`audit.AuditEvidencePack`)

- **Deterministic redacted bundle:** Generates a company-scoped, date-bounded evidence pack containing:
  1. Pack header metadata (`PackCode`, `CompanyId`, `PeriodFromUtc`, `PeriodToUtc`, `GeneratedAtUtc`, `GeneratedByUserId`, `RedactionPolicyVersion`, `RedactedFieldCount`);
  2. Verified hash-chain seal proofs (`audit.AuditChainSeal` summaries and verification result);
  3. Deep-redacted `audit.AuditEvent` entries for the selected window;
  4. Active/historical `acct.ComplianceFinding` and `acct.ComplianceAttestation` snapshots; and
  5. Unified `PR-*` readiness snapshot with explicit non-claim boundaries.
- **Cryptographic sealing:** `PackSha256` is computed strictly over the **post-redaction** canonical JSON payload and stored immutably in `audit.AuditEvidencePack`, enabling independent tamper verification without exposing raw PII or secrets.

### Cross-module Segregation of Duties (SoD) & anomaly detection

The compliance scanner inspects live persisted actor columns across ERP modules within the target company:

| Detection Domain | Live Tables & Actor Columns Inspected | Conditions Flagged |
|---|---|---|
| **Approval Workflows (`ADR-030`)** | `WorkflowInstance`, `WorkflowInstanceStep` (`RequestedByUserId`, `DecidedByUserId`, `Status`) | Maker/requester self-approval (`RequestedByUserId == DecidedByUserId`), bypassed approval steps, or repeated rejected-to-approved overrides |
| **General Ledger (`ADR-005`, `ADR-020`)** | `acct.JournalEntry` (`CreatedByUserId`, `PostedByUserId`, `ReversedByUserId`, `PostingDate`, `PostedAtUtc`) | Creator-equals-poster conflicts under SoD policy, backdated postings outside tolerance, abnormal reversal spikes, or off-hours posting clusters |
| **Period & Year-End Closing (`ADR-039`)** | `acct.PeriodCloseRunRecord`, `acct.YearEndCloseRunRecord` (`InitiatedByUserId`, `CompletedByUserId`, `ReopenedByUserId`, `ClosedByUserId`) | Same-actor period close initiation and completion or reopening, repeated period reopenings, or unapproved close overrides |
| **Payroll Runs (`ADR-043`)** | `acct.PayrollRun`, `acct.PayrollRegimeActivation` (`CreatedByUserId`, `ApprovedByUserId`, `PostedByUserId`, `ReversedByUserId`) | Single-actor payroll run creation/approval/posting conflicts, payroll reversal spikes, or expired/missing `PR-PAYROLL` activation attempts |
| **Audit Chain Integrity (`ADR-012`, `ADR-044`)** | `audit.AuditEvent`, `audit.AuditChainSeal` (`Id`, `OccurredAtUtc`, `ToAuditEventId`, `ChainHash`) | Unsealed audit-event backlog exceeding threshold, seal sequence gaps, or failed cryptographic chain verification |

Findings are persisted deterministically into `acct.ComplianceFinding` with non-PII entity references, severity (`Low`/`Medium`/`High`/`Critical`), and governed remediation workflows.

## Persistence schema (4 additive sidecar tables + SQL triggers `51042`–`51045`)

To preserve strict schema isolation (`ADR-044`), **zero `AddColumn` migrations** are permitted on `audit.AuditEvent`, `core.Company`, `acct.JournalEntry`, `[wf].*`, `[privacy].*`, or any other pre-existing table. SQL Server trigger `51001` and triggers `51002`–`51041` remain completely untouched.

### Schema placement rationale (`SCHEMA::[audit]` vs `SCHEMA::[acct]`)

- `ledgerflow_app` holds **`GRANT SELECT, INSERT ON SCHEMA::[audit]`** (with no `UPDATE` or `DELETE`) and **`GRANT SELECT, INSERT, UPDATE, DELETE ON SCHEMA::[acct]`**.
- Strictly append-only tables (`audit.AuditChainSeal`, `audit.AuditEvidencePack`) are placed in `SCHEMA::[audit]`, inheriting least-privilege append-only RBAC plus Day-1 SQL immutability triggers (`51042`–`51043`).
- Governed mutable lifecycle tables (`acct.ComplianceFinding`, `acct.ComplianceAttestation`) are placed in `SCHEMA::[acct]` so the application can execute governed remediation, dismissal, supersession, and revocation transitions under `ledgerflow_app` without weakening `SCHEMA::[audit]` permissions, while Day-1 SQL triggers (`51044`–`51045`) enforce immutable historical evidence and block deletes.

| # | Sidecar Table | Schema | Responsibility | Key Constraints & Immutability |
|---|---|---|---|---|
| 1 | `audit.AuditChainSeal` | `[audit]` | Company-scoped append-only SHA-256 hash-chain seal over contiguous `audit.AuditEvent` ranges (`SequenceNumber`, `FromAuditEventId`, `ToAuditEventId`, `EventCount`, `PreviousChainHash`, `ChainHash`, `SealedAtUtc`, `SealedByUserId`) | Composite FK to `core.Company`; unique `(CompanyId, SequenceNumber)`; CHECK `ToAuditEventId >= FromAuditEventId` and `EventCount > 0`; `ledgerflow_app` `SELECT, INSERT` only; protected by **SQL Trigger `51042`** (`AFTER UPDATE, DELETE`) |
| 2 | `audit.AuditEvidencePack` | `[audit]` | Company-scoped append-only tamper-evident auditor evidence pack record (`PackCode`, `PeriodFromUtc`, `PeriodToUtc`, `RedactionPolicyVersion`, `RedactedFieldCount`, `EventCount`, `FindingCount`, `PackSha256`, `CanonicalPayloadJson`, `GeneratedAtUtc`, `GeneratedByUserId`) | Composite FK to `core.Company`; unique `(CompanyId, PackCode)`; `ledgerflow_app` `SELECT, INSERT` only; protected by **SQL Trigger `51043`** (`AFTER UPDATE, DELETE`) |
| 3 | `acct.ComplianceFinding` | `[acct]` | Company-scoped compliance, audit-chain, SoD, and anomaly finding (`FindingCode`, `Category`, `Severity`, `SourceModule`, `SubjectEntityType`, `SubjectEntityId`, `Summary`, `Status` `Open`/`Acknowledged`/`Remediated`/`Dismissed`, `DetectedAtUtc`, `ResolvedAtUtc`, `ResolvedByUserId`, `ResolutionNotes`, 8-byte `RowVersion`) | Composite FK to `core.Company`; unique `(CompanyId, FindingCode)`; `ledgerflow_app` governed updates; protected by **SQL Trigger `51044`** |
| 4 | `acct.ComplianceAttestation` | `[acct]` | Company-scoped professional-review and governance attestation record linked to `PR-TAX`/`PR-EINV`/`PR-IFRS`/`PR-PAYROLL`/`PR-PRIVACY`/`PR-MARKET` (`CheckpointCode`, `AttestationReference`, `ReviewerName`, `ReviewerOrganization`, `ScopeSummary`, `EvidenceSha256`, `AttestedAtUtc`, `ExpiresAtUtc`, `Status` `Active`/`Superseded`/`Revoked`, `RecordedByUserId`, 8-byte `RowVersion`) | Composite FK to `core.Company`; CHECK valid `CheckpointCode` in the 6 `PR-*` checkpoints and `ExpiresAtUtc > AttestedAtUtc`; protected by **SQL Trigger `51045`** |

### SQL Server immutability triggers (`51042`–`51045`)

- **Trigger `51042` (`audit.AuditChainSeal`, `AFTER UPDATE, DELETE`):** Rejects any `UPDATE` or `DELETE` unconditionally (`THROW 51042`), preserving strict append-only hash-chain sealing.
- **Trigger `51043` (`audit.AuditEvidencePack`, `AFTER UPDATE, DELETE`):** Rejects any `UPDATE` or `DELETE` unconditionally (`THROW 51043`), preserving strict append-only auditor evidence packs.
- **Trigger `51044` (`acct.ComplianceFinding`, `AFTER UPDATE, DELETE`):** Rejects `DELETE` unconditionally and blocks mutation of finding identity/detection columns or any further mutation once a finding reaches terminal `Remediated` or `Dismissed` status (`THROW 51044`).
- **Trigger `51045` (`acct.ComplianceAttestation`, `AFTER UPDATE, DELETE`):** Rejects `DELETE` unconditionally and blocks mutation of immutable attestation evidence columns (`CheckpointCode`, `AttestationReference`, `ReviewerName`, `EvidenceSha256`, `AttestedAtUtc`, `ExpiresAtUtc`), permitting only governed `Active -> Superseded` or `Active -> Revoked` transitions (`THROW 51045`).
- SQL Server trigger `51001` (`audit.AuditEvent`) and triggers `51002`–`51041` remain completely untouched.

## API endpoints (`/api/v1/compliance/*`) and permissions (`Audit.*` / `Compliance.*`)

All endpoints enforce company-scoped authorization (`ADR-010`). Mutating endpoints attach `FinancialWriteMetadata.Instance` (returning HTTP `503` `MAINTENANCE_MODE_ACTIVE` during Maintenance Mode per `ADR-033`) and enforce idempotency keys (`ADR-013`):

| Endpoint | Method | Permission | Purpose |
|---|---|---|---|
| `/api/v1/compliance/audit-chain/seals` | `GET` / `POST` | `Audit.Read` / `Audit.Seal` | Lists hash-chain seals or seals the next contiguous unsealed `audit.AuditEvent` range into `audit.AuditChainSeal` (`FinancialWriteMetadata.Instance`) |
| `/api/v1/compliance/audit-chain/verify` | `GET` | `Audit.Read` | Verifies full cryptographic continuity from genesis across `audit.AuditChainSeal` and live `audit.AuditEvent` rows |
| `/api/v1/compliance/evidence-packs` | `GET` / `POST` | `Audit.Read` / `Audit.ExportPack` | Lists auditor evidence packs or generates a deep-redacted, SHA-256-sealed `audit.AuditEvidencePack` (`FinancialWriteMetadata.Instance`) |
| `/api/v1/compliance/evidence-packs/{packId}` | `GET` | `Audit.ExportPack` | Retrieves the immutable redacted evidence pack manifest and `PackSha256` verification proof |
| `/api/v1/compliance/scans/sod-anomalies` | `POST` | `Compliance.ManageFindings` | Executes cross-module SoD & anomaly detection over live actor columns and persists findings into `acct.ComplianceFinding` (`FinancialWriteMetadata.Instance`) |
| `/api/v1/compliance/findings` | `GET` | `Compliance.Read` | Lists company-scoped compliance, audit-chain, SoD, and anomaly findings with status/severity filters |
| `/api/v1/compliance/findings/{findingId}/transition` | `POST` | `Compliance.ManageFindings` | Executes governed `Open -> Acknowledged -> Remediated/Dismissed` finding transitions with `RowVersion` concurrency (`FinancialWriteMetadata.Instance`) |
| `/api/v1/compliance/attestations` | `GET` / `POST` | `Compliance.Read` / `Compliance.ManageAttestations` | Lists or records professional-review attestations in `acct.ComplianceAttestation` (`FinancialWriteMetadata.Instance`) |
| `/api/v1/compliance/attestations/{attestationId}/revoke` | `POST` | `Compliance.ManageAttestations` | Executes governed `Active -> Revoked` or supersession transition with `RowVersion` concurrency (`FinancialWriteMetadata.Instance`) |
| `/api/v1/compliance/readiness` | `GET` | `Compliance.Read` | Returns unified `PR-*` checkpoint readiness aggregation (`PR-TAX`, `PR-EINV`, `PR-IFRS`, `PR-PAYROLL`, `PR-PRIVACY`, `PR-MARKET`) with non-claim disclaimers |
| `/api/v1/compliance/summary` | `GET` | `Compliance.Read` | Returns server-approved bilingual executive compliance summary DTO for `FixedDocument` + raster PDF rendering (`ADR-028`) |

## PDPL redaction contract and privacy controls (`ERP-018`, `ADR-031`, `PR-PRIVACY`)

Auditor evidence packs enforce a mandatory, fail-closed deep recursive JSON redaction contract before hashing or persistence:

1. **Recursive traversal:** Walks every `JsonObject`, `JsonArray`, and stringified nested JSON payload inside `audit.AuditEvent.BeforeJson`, `AfterJson`, and pack sub-sections to arbitrary nesting depth (with bounded recursion guard against malformed cycles).
2. **Sensitive key matching (case-insensitive, normalized):** Redacts values for keys matching personal identifiers (`nationalId`, `passportNumber`, `iban`, `bankAccount`, `email`, `phone`, `mobile`, `address`, `dateOfBirth`, `employeeName`, `fullName`, `baseSalary`, `netPay`, `grossPay`) and technical secrets (`password`, `passwordHash`, `secret`, `clientSecret`, `apiKey`, `token`, `accessToken`, `refreshToken`, `privateKey`, `signingKey`, `connectionString`, `authorization`).
3. **Value-pattern scrubbing:** Scans remaining string leaves for high-confidence sensitive patterns (e.g., IBAN formats, bearer/JWT tokens, embedded credential strings) and replaces matched segments deterministically.
4. **Deterministic marker & lineage preservation:** Replaces redacted values with `"[REDACTED]"` while preserving non-PII operational metadata (`CompanyId`, entity IDs, document numbers, timestamps, event types, actor user IDs) and increments `RedactedFieldCount`.
5. **Post-redaction hashing:** `PackSha256` is computed exclusively over the post-redaction canonical JSON so auditors can verify pack integrity without ever receiving plaintext PII or secrets.

## Unified `PR-*` readiness dashboard and governance boundaries

The readiness aggregator evaluates all six professional review checkpoints consistently, separating **technical software readiness** from **external professional certification**:

| Checkpoint | Technical Readiness Signals Aggregated | Attestation Linkage (`acct.ComplianceAttestation`) | Strict Non-Claim Boundary |
|---|---|---|---|
| **`PR-TAX`** | Effective-dated tax rules configured (`ADR-021`, `ADR-026`), zero hardcoded rates, open tax findings count | Active non-expired `PR-TAX` attestation reference & expiry | Technical configuration checks do **not** constitute tax-law or ISTD compliance certification |
| **`PR-EINV`** | JoFotara integration boundary health, evidence lineage, pending/failed queue findings (`ADR-035`) | Active non-expired `PR-EINV` attestation reference & expiry | Adapter readiness does **not** constitute ISTD JoFotara production certification |
| **`PR-IFRS`** | IFRS statement mapping coverage, unmapped active accounts, statement lineage integrity (`ADR-040`, `ADR-041`) | Active non-expired `PR-IFRS` attestation reference & expiry | Automated mapping/balance checks do **not** constitute external IFRS audit sign-off |
| **`PR-PAYROLL`** | Active `PayrollRegimeActivation` (`<= 366` days validity), effective-dated statutory rules, payroll SoD findings (`ADR-043`) | Active non-expired `PR-PAYROLL` attestation reference & expiry | Calculation determinism does **not** constitute Jordan labor, SSC, or income-tax compliance |
| **`PR-PRIVACY`** | `[privacy]` classification/retention/legal-hold posture, open DSR blockers, redaction policy active (`ADR-031`) | Active non-expired `PR-PRIVACY` attestation reference & expiry | Privacy runtime controls do **not** constitute legal Jordan PDPL compliance certification |
| **`PR-MARKET`** | Operational deployment posture, bilingual output governance, audit-chain verification status, open critical findings | Active non-expired `PR-MARKET` attestation reference & expiry | Internal readiness aggregation does **not** authorize commercial regulatory compliance claims |

## WPF Desktop workspace and bilingual executive compliance summary PDF pipeline (`ADR-028`)

The Desktop Advanced Audit & Compliance workspace communicates exclusively through `/api/v1/compliance/*` (`ADR-003`) and provides bilingual (English/Arabic, `ADR-024`) governance views:

- **Audit Chain & Evidence Pack Console:** Displays latest `audit.AuditChainSeal` head, unsealed event count, one-click chain verification status, and deep-redacted `audit.AuditEvidencePack` generation/export with `PackSha256` proof.
- **SoD & Anomaly Findings Workbench:** Triggers cross-module scans, filters findings by category/severity/status, and executes governed `Open -> Acknowledged -> Remediated/Dismissed` transitions.
- **Unified `PR-*` Readiness & Attestation Dashboard:** Presents all six `PR-*` checkpoints (`PR-TAX`, `PR-EINV`, `PR-IFRS`, `PR-PAYROLL`, `PR-PRIVACY`, `PR-MARKET`) with prominent non-claim governance banners and attestation lifecycle controls.
- **Executive Compliance Summary Print / Raster PDF Pipeline (`ADR-028`):**
  ```text
  server-approved ExecutiveComplianceSummary DTO
  -> compliance summary template adapter
  -> PrintLayoutDocument
  -> FixedDocumentRenderer (WPF bilingual English/Arabic shaping)
  -> exact FixedPage visuals
  -> project-owned deterministic raster PDF writer (atomic temp-file swap)
  ```
  No third-party PDF packages are used, and the Desktop client performs zero hash, redaction, or readiness recalculation.

## Mandatory verification matrix (acceptance tests)

Every implementation and closure gate for Advanced Audit & Compliance (`ERP-017`) must verify all seven mandatory acceptance scenarios through automated domain, persistence, SQL Server, API, and end-to-end tests:

| # | Mandatory Acceptance Test | Expected Verified Behavior |
|---|---|---|
| 1 | **Append-only hash-chain sealing & tamper detection (`audit.AuditChainSeal`)** | Contiguous `audit.AuditEvent` ranges seal sequentially from genesis with deterministic SHA-256 `ChainHash`; chain verification passes on intact history and fails closed with exact diagnostics if any sealed event is altered or missing. |
| 2 | **Deep recursive PDPL PII + secret JSON redaction & pack integrity (`audit.AuditEvidencePack`, `ADR-031`)** | Nested JSON objects, arrays, and stringified JSON fields containing national IDs, IBANs, emails, phones, salaries, passwords, tokens, or API keys are deterministically replaced with `"[REDACTED]"` before `PackSha256` calculation; zero raw PII or secrets appear in persisted or exported pack payloads. |
| 3 | **Cross-module SoD & anomaly detection over live actor columns** | Scanner accurately detects actor-column conflicts across `WorkflowInstance`/`WorkflowInstanceStep`, `acct.JournalEntry`, `acct.PeriodCloseRunRecord`, and `acct.PayrollRun` within strict company isolation and persists deterministic `acct.ComplianceFinding` records. |
| 4 | **Schema isolation, zero `AddColumn` on `audit.AuditEvent`, and Day-1 SQL triggers (`51042`–`51045`)** | Schema verification confirms zero `AddColumn` on `audit.AuditEvent` or any pre-existing table; trigger `51001` and triggers `51002`–`51041` remain untouched; SQL `UPDATE`/`DELETE` on `audit.AuditChainSeal` (`51042`) and `audit.AuditEvidencePack` (`51043`), destructive `DELETE`/terminal mutations on `acct.ComplianceFinding` (`51044`), and evidence-column mutations/`DELETE` on `acct.ComplianceAttestation` (`51045`) fail closed with SQL errors `51042`–`51045`; `ledgerflow_app` remains `SELECT, INSERT` only on `SCHEMA::[audit]`. |
| 5 | **Unified `PR-*` readiness aggregation & strict non-claim boundaries** | Readiness endpoint aggregates all 6 checkpoints (`PR-TAX`, `PR-EINV`, `PR-IFRS`, `PR-PAYROLL`, `PR-PRIVACY`, `PR-MARKET`) alongside `acct.ComplianceAttestation` status, surfaces expired/missing attestations accurately, and includes explicit non-claim boundaries asserting technical readiness is not external legal certification. |
| 6 | **Granular `Audit.*` / `Compliance.*` authorization & Maintenance Mode HTTP `503` (`ADR-010`, `ADR-033`)** | Unauthorized callers are rejected per granular permission (`Audit.Read`, `Audit.Seal`, `Audit.ExportPack`, `Compliance.Read`, `Compliance.ManageFindings`, `Compliance.ManageAttestations`); all mutating `/api/v1/compliance/*` endpoints attach `FinancialWriteMetadata.Instance` and return HTTP `503` (`MAINTENANCE_MODE_ACTIVE`) during Maintenance Mode. |
| 7 | **Bilingual `FixedDocument` + deterministic raster PDF executive compliance summary (`ADR-028`)** | Server-approved bilingual English/Arabic executive compliance summary DTOs render via `FixedDocumentRenderer` and the project-owned deterministic raster PDF writer with non-claim disclaimers intact, zero third-party PDF packages, and zero client-side recalculation. |

## Compliance boundaries and local LAN constraints

- **Strict professional-review non-claim boundaries (`PR-TAX`, `PR-EINV`, `PR-IFRS`, `PR-PAYROLL`, `PR-PRIVACY`, `PR-MARKET`):** Automated audit-chain verification, redacted evidence packs, SoD/anomaly scans, internal readiness dashboards, and recorded `acct.ComplianceAttestation` entries **never** constitute independent external legal, tax, e-invoicing, IFRS audit, statutory payroll, Jordan PDPL privacy, or regulatory market certification. Compliance claims require current, independent qualified professional sign-off for each respective checkpoint.
- **Local Windows 11 x64 LAN deployment (`ADR-004`, `ADR-028`):** All 4 additive sidecar tables (`audit.AuditChainSeal`, `audit.AuditEvidencePack`, `acct.ComplianceFinding`, `acct.ComplianceAttestation`), Day-1 SQL Server immutability triggers (`51042`–`51045`), recursive JSON redaction engine, cross-module SoD/anomaly scanner, `/api/v1/compliance/*` endpoints, and WPF `FixedDocument` + project-owned deterministic raster PDF executive summary rendering operate entirely on-premises on Windows 11 x64 workstations/LAN hosts with SQL Server 2025 Express. No external cloud SIEM, third-party PDF packages, or Windows Server-only components are required.
