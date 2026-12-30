# Enterprise operations rehearsal ledger, SLA policy governance, redacted diagnostics bundles, live health aggregation, and rehearsal certificates

- **ID:** ADR-046
- **Status:** Accepted

## Context

Enterprise Operations (`ERP-021`) delivers persisted, cryptographically traceable deployment, upgrade, rollback, and backup/restore rehearsal governance, company-scoped operational SLA policy management, secret- and PII-redacted diagnostics bundle generation, live health, capacity, and `DatabaseIntegrityDiagnostics.SuiteSql` aggregation, and bilingual operational rehearsal certificates. Its closure guarantee is that **deployment, upgrade, rollback, and restore are rehearsed against the exact release candidate**, every persisted rehearsal record is immutably bound to exact source and artifact provenance (`GitCommitSha`, `ArtifactSha256`, `SchemaVersion`), zero financial drift (`0.000` Trial Balance, AR, and AP reconciliation differences), and zero database integrity issues (`0`), diagnostics bundles structurally exclude secrets and personal data, Maintenance Mode remains strictly configuration-controlled (`ADR-033`), and all capabilities execute entirely on the local Windows 11 x64 LAN baseline with SQL Server 2025 Express (`ADR-004`)—with zero cloud telemetry dependencies, zero Windows Server-only assumptions, and strict non-claim boundaries (`production_deployment_completed = false`, `PR-MARKET`, and the seven target-environment handoff obligations).

LedgerFlow already provides the accounting, release, readiness, transport security, privacy, output rendering, and storage-engine immutability foundations that Enterprise Operations must consume and extend rather than duplicate (`ADR-003`, `ADR-004`, `ADR-005`, `ADR-007`, `ADR-010`, `ADR-011`, `ADR-012`, `ADR-013`, `ADR-014`, `ADR-015`, `ADR-016`, `ADR-017`, `ADR-019`, `ADR-023`, `ADR-024`, `ADR-028`, `ADR-031`, `ADR-032`, `ADR-033`, `ADR-044`, `ADR-045`):

- **Core Accounting & General Ledger (`acct`, `ADR-005`, `ADR-011`):** Defines `acct.JournalEntry` and `acct.JournalEntryLine` as the sole financial source of truth and establishes exact `decimal(19,3)` financial closure invariants (`0.000` Trial Balance, AR, and AP reconciliation differences).
- **Controlled Deployment & Readiness Foundations (`ApplicationReleaseService`, `ISystemReadinessProbe`, `DatabaseIntegrityDiagnostics.SuiteSql`):** Provide `core.ApplicationRelease` tracking, live database reachability and schema compatibility checks, SQL Server integrity diagnostics, and the ordered controlled-deployment sequence (`docs/release/deployment-control.json`, `docs/operations/deployment-assurance.md`, `docs/release/deployment-closure.md`).
- **Transport Security, Opaque Sessions & Maintenance Mode (`ADR-033`):** Enforces configuration-controlled `Operations:MaintenanceMode` at process startup (immutable via HTTP API), short-circuiting mutating HTTP requests with HTTP `503` (`MAINTENANCE_MODE_ACTIVE`) while keeping read-only diagnostics, `/health/live`, `/api/v1/system/version`, and post-restore reconciliation queries available.
- **Privacy & Data Governance (`ERP-018`, `ADR-031`, `PR-PRIVACY`) & Audit Separation (`ADR-012`, `ADR-044`):** Govern Jordan PDPL personal-data boundaries and prohibit leaking credentials, `DPAPI`-protected secrets, connection strings, `IConfiguration` trees, password hashes, employee PII (`acct.PayrollEmployee`), party PII (`acct.Party`), or raw security audit payloads (`audit.AuditEvent`) into operational diagnostics.
- **Output Rendering & PDF Export (`ADR-028`):** Establishes WPF `FixedDocument` plus the project-owned deterministic raster PDF writer as the sole print and PDF output pipeline without third-party PDF packages.
- **Database Financial Immutability Guards (`ADR-032`, `ADR-039`–`ADR-045`):** SQL Server triggers `51001`–`51048` protect audit events, posted journals, subledgers, closing records, IFRS mappings, financial statements, budgets, payroll runs, compliance records, and analytics sidecars.

Implementing enterprise operations without explicit architectural boundaries introduces six critical failure modes:

1. **Unverifiable or mutable rehearsal evidence:** Allowing rehearsal records to omit exact 40-character `GitCommitSha`, 64-character `ArtifactSha256`, or `SchemaVersion` bindings—or permitting post-hoc `UPDATE`/`DELETE`—breaks release-candidate provenance and auditability.
2. **False-positive rehearsal acceptance under financial or integrity drift:** Allowing a rehearsal run to be recorded as `Passed` when Trial Balance, AR, or AP reconciliation differences are non-zero (`!= 0.000`) or `IntegrityIssueCount != 0` violates the core accounting closure contract.
3. **Secret or PII exfiltration via diagnostics bundles:** Serializing raw `IConfiguration` sections, `ConnectionStrings`, `DPAPI` key material, `PasswordHash` values, `acct.PayrollEmployee` records, or `acct.Party` records into support bundles violates security hardening and Jordan PDPL (`ADR-031`, `PR-PRIVACY`).
4. **Bypassing configuration-controlled Maintenance Mode (`ADR-033`):** Exposing an HTTP endpoint to toggle `Operations:MaintenanceMode` or allowing unguarded operational writes during maintenance windows breaks fail-closed deployment safety.
5. **Conflicting active SLA policies or silent policy tampering:** Permitting multiple concurrent active SLA policies for the same company or allowing archived SLA policies to be overwritten or deleted undermines deterministic SLA compliance evaluation.
6. **Fabricated production deployment or market-readiness claims:** Treating repository-executed rehearsals as `production_deployment_completed = true`, claiming `PR-MARKET` sign-off, or omitting the seven target-environment handoff obligations violates `docs/release/deployment-closure.md` and `docs/operations/deployment-assurance.md`.

## Decision

Enterprise Operations (`ERP-021`) is implemented as a dedicated server-side operational assurance, SLA governance, diagnostics, and live-health module (`LedgerFlow.Domain.Operations` and its persistence, application, API, and Desktop adapters) operating strictly on-premises on Windows 11 x64 LAN hosts with SQL Server 2025 Express and **three additive sidecar tables** in `SCHEMA::[acct]`.

### Persisted append-only operational rehearsal ledger (`acct.OperationalRehearsalRun`, trigger `51049`)

1. **Strict provenance and zero-diff closure binding:**
   - Every rehearsal run recorded in `acct.OperationalRehearsalRun` MUST bind to exact release-candidate identity and accounting closure fields:
     - `GitCommitSha`: exact 40-character lowercase hexadecimal Git commit SHA (`[0-9a-f]{40}`).
     - `ArtifactSha256`: exact 64-character lowercase hexadecimal SHA-256 digest (`[0-9a-f]{64}`) of the rehearsed release artifact.
     - `SchemaVersion`: exact applied database schema/migration version string.
     - `TrialBalanceDiff`, `ArReconciliationDiff`, `ApReconciliationDiff`: `decimal(19,3)` reconciliation deltas (`ADR-011`).
     - `IntegrityIssueCount`: non-negative integer count returned by `DatabaseIntegrityDiagnostics.SuiteSql`.
     - `CommandId`: unique idempotency key (`ADR-013`) preventing duplicate rehearsal insertion on retry.
     - `ProductionDeploymentCompleted`: unconditionally `false` for repository- and rehearsal-generated runs; rehearsal runs NEVER assert production deployment completion.
2. **Fail-closed `Passed` invariant:**
   - A rehearsal run MUST NOT be accepted with `Outcome = Passed` unless `TrialBalanceDiff == 0.000m`, `ArReconciliationDiff == 0.000m`, `ApReconciliationDiff == 0.000m`, and `IntegrityIssueCount == 0`. Any non-zero financial diff or integrity issue MUST force a non-passing outcome (`Failed` or `Aborted`) or reject the command fail-closed.
3. **Append-only immutability (Day-1 SQL trigger `51049`):**
   - `acct.OperationalRehearsalRun` is strictly append-only. Day-1 SQL Server trigger `51049` (`AFTER UPDATE, DELETE`) rejects any `UPDATE` or `DELETE` unconditionally (`THROW 51049`).

### Mutable-until-archived SLA policy governance (`acct.OperationalSlaPolicy`, trigger `51050`)

1. **Governed company-scoped SLA thresholds:**
   - `acct.OperationalSlaPolicy` stores company-scoped operational SLA thresholds (`PolicyCode`, `TargetRtoMinutes`, `TargetRpoMinutes`, `MaxRehearsalAgeDays`, `MaxBackupAgeHours`, `MaxDatabaseCapacityPercent`, `MaxHostDiskPercent`, `Status` `Active`/`Archived`, `Notes`, `CommandId`, 8-byte `RowVersion`, audit attribution).
   - Threshold validation enforces positive bounds and deterministic warning/breach evaluation rules on the server.
2. **Filtered unique active policy per company:**
   - A filtered unique index on `(CompanyId) WHERE Status = 1 (Active)` enforces at the database engine that **at most one `Active` SLA policy exists per company** at any time. Activating a new policy requires archiving the prior active policy first.
3. **Mutable-until-archived storage guard (Day-1 SQL trigger `51050`):**
   - Day-1 SQL Server trigger `51050` (`AFTER UPDATE, DELETE`) rejects `DELETE` unconditionally (`THROW 51050`) and blocks any `UPDATE` once `Status = Archived` or any mutation of immutable identity columns (`CompanyId`, `PolicyCode`), while allowing controlled threshold updates and `Active -> Archived` transitions on active policies.

### Append-only secret- and PII-redacted diagnostics bundle (`acct.OperationalDiagnosticsBundle`, trigger `51051`)

1. **Strict allow-list redaction & zero secret/PII exposure (`ADR-031`, `PR-PRIVACY`):**
   - `acct.OperationalDiagnosticsBundle` persists company-scoped, sanitized operational diagnostics snapshots (`BundleCode`, `RedactionProfileVersion`, `PayloadJson`, 32-byte `ManifestSha256` verified via fixed-time comparison, `GeneratedByUserId`, `GeneratedAtUtc`, `Notes`, `CommandId`).
   - Bundle assembly MUST use an explicit allow-list of operational metadata (application/API/schema versions, readiness status, `DatabaseIntegrityDiagnostics.SuiteSql` summary counts, SQL Server Express capacity telemetry, Maintenance Mode status, active SLA compliance summary, latest rehearsal provenance, and sanitized non-PII diagnostic counters).
   - Bundle assembly MUST NEVER read, serialize, or include:
     - `IConfiguration` trees or raw environment variables;
     - `ConnectionStrings` or SQL authentication credentials;
     - `DPAPI` protected payloads, encryption keys, or machine key material;
     - `PasswordHash` values, bearer tokens, or session digests;
     - `acct.PayrollEmployee`, `acct.PayrollRunLine`, `acct.Party`, `[privacy].*`, or raw `audit.AuditEvent` payloads.
   - Server-side redaction verification rejects bundle generation fail-closed if any prohibited secret/PII pattern or field key appears in the candidate payload.
2. **Append-only immutability (Day-1 SQL trigger `51051`):**
   - `acct.OperationalDiagnosticsBundle` is strictly append-only. Day-1 SQL Server trigger `51051` (`AFTER UPDATE, DELETE`) rejects any `UPDATE` or `DELETE` unconditionally (`THROW 51051`), protecting `PayloadJson` and `ManifestSha256` integrity permanently.

### Three additive `acct` sidecar tables & Day-1 SQL triggers (`51049`–`51051`)

- **Zero `AddColumn` on pre-existing tables:** Enterprise Operations MUST NOT execute `AddColumn` or alter `core.Company`, `core.ApplicationRelease`, `acct.JournalEntry`, `acct.JournalEntryLine`, `audit.AuditEvent`, or any other pre-existing table.
- All operational assurance state resides exclusively in the **3 additive `acct` sidecar tables** (`acct.OperationalRehearsalRun`, `acct.OperationalSlaPolicy`, `acct.OperationalDiagnosticsBundle`), protected by Day-1 SQL triggers `51049`–`51051`.
- **Existing SQL triggers untouched:** SQL Server triggers `51001`–`51048` remain completely unmodified.

### Live health, capacity & `DatabaseIntegrityDiagnostics.SuiteSql` aggregation

- The server-side operational health aggregator composes live, read-only operational telemetry without mutating financial or audit state:
  - `ISystemReadinessProbe` (`DatabaseReachable`, `SchemaCompatible`, `ExpectedSchemaVersion`, `AppliedSchemaVersion`);
  - Live execution of `DatabaseIntegrityDiagnostics.SuiteSql` returning exact check results and total `IntegrityIssueCount`;
  - SQL Server 2025 Express capacity utilization against the local 10 GB database limit (`ADR-004`) and local Windows 11 host storage/runtime telemetry;
  - Active `Operations:MaintenanceMode` state (`ADR-033`);
  - Latest `ApplicationRelease` and `acct.OperationalRehearsalRun` provenance evaluated deterministically against the active `acct.OperationalSlaPolicy`.

### Full compatibility with `ADR-033` config-controlled Maintenance Mode & granular `Operations.*` permissions

- **Config-controlled Maintenance Mode preserved (`ADR-033`):** `Operations:MaintenanceMode` remains strictly process-startup configuration (never mutable over HTTP). No `/api/v1/operations/*` endpoint may toggle Maintenance Mode.
- **Maintenance Mode request handling:** All mutating `/api/v1/operations/*` endpoints attach `FinancialWriteMetadata.Instance` and fail closed with HTTP `503` (`MAINTENANCE_MODE_ACTIVE`) when Maintenance Mode is active, while read-only health, integrity, SLA, rehearsal-history, and diagnostics-inspection endpoints (`GET /api/v1/operations/*`) remain available for post-restore verification.
- **Granular authorization (`ADR-010`):** All `/api/v1/operations/*` endpoints enforce company-scoped `Operations.*` permissions separating health/ledger viewing, rehearsal recording, SLA policy administration, diagnostics bundle generation, and rehearsal certificate export (`Operations.View`, `Operations.ManageRehearsals`, `Operations.ManageSla`, `Operations.GenerateDiagnostics`, `Operations.ExportCertificates`).

### Bilingual `FixedDocument` + deterministic raster PDF rehearsal certificates (`ADR-028`)

- Desktop clients render bilingual (English/Arabic, `ADR-024`) operational rehearsal certificates exclusively from server-approved immutable `acct.OperationalRehearsalRun` DTOs through `PrintLayoutDocument -> FixedDocumentRenderer -> project-owned deterministic raster PDF writer` (`ADR-028`), with zero third-party PDF packages and zero client-side recalculation.
- Every certificate prominently displays exact `GitCommitSha`, `ArtifactSha256`, `SchemaVersion`, `0.000` Trial Balance / AR / AP diffs, `0` integrity issues, `production_deployment_completed = false`, the `PR-MARKET` boundary notice, and the seven target-environment handoff obligations.

### Strict non-claim boundaries (`PR-MARKET` & 7 target-environment handoff obligations)

- **Repository automation boundary:** Automated tests, CI gates, and rehearsal runs MUST always record `production_deployment_completed = false` (`production_deployment_claim = false`). Passing `ERP-021` rehearsals never constitutes a production deployment claim.
- **`PR-MARKET` boundary:** Enterprise Operations closure does **not** grant or replace `PR-MARKET` (the integrated Jordan accounting/tax/legal/privacy market-ready release review).
- **Seven target-environment handoff obligations:** Target-machine/operator evidence remains explicitly external and required before any production deployment claim for all seven controls (`docs/release/deployment-closure.md`, `docs/operations/deployment-assurance.md`):
  1. Windows Service installation and service-account behavior;
  2. Office-LAN routing and TLS trust;
  3. Windows Task Scheduler execution;
  4. Production backup-volume permissions;
  5. Independent/secondary-copy infrastructure;
  6. Local WPF interaction;
  7. Physical printer behavior.

## Invariants

- **Exact provenance & zero-diff rehearsal gate:** Every `acct.OperationalRehearsalRun` binds to a 40-char `GitCommitSha`, 64-char `ArtifactSha256`, `SchemaVersion`, and `CommandId`; `Outcome = Passed` requires `TrialBalanceDiff == 0.000`, `ArReconciliationDiff == 0.000`, `ApReconciliationDiff == 0.000`, and `IntegrityIssueCount == 0`.
- **Single active SLA policy per company & mutable-until-archived lifecycle:** Filtered unique index enforces at most one `Active` `acct.OperationalSlaPolicy` per company; trigger `51050` blocks `DELETE` and post-archive mutation.
- **Zero secret/PII exposure in diagnostics bundles:** `acct.OperationalDiagnosticsBundle` never exposes `IConfiguration`, `ConnectionStrings`, `DPAPI`, `PasswordHash`, `acct.PayrollEmployee`, `acct.PayrollRunLine`, `acct.Party`, `[privacy].*`, or raw `audit.AuditEvent` payloads; 32-byte `ManifestSha256` seals canonical payloads and trigger `51051` enforces append-only immutability.
- **Zero `AddColumn` on pre-existing tables & Day-1 SQL triggers `51049`–`51051`:** Only the 3 additive `acct.Operational*` tables are added; SQL triggers `51001`–`51048` remain untouched.
- **Config-controlled Maintenance Mode (`ADR-033`):** Maintenance Mode is never togglable via HTTP; mutating `/api/v1/operations/*` endpoints fail closed with HTTP `503` (`MAINTENANCE_MODE_ACTIVE`), while read-only health/integrity queries remain accessible.
- **Honest non-claim boundaries:** `production_deployment_completed = false` in repository automation; `PR-MARKET` and all 7 target-environment handoff obligations remain explicitly unfulfilled until external professional/operator evidence is recorded.

## Consequences

- Operators and auditors gain a tamper-evident, SQL-enforced ledger of deployment, upgrade, rollback, and restore rehearsals directly tied to exact Git commit SHAs, artifact SHA-256 digests, schema versions, and `0.000` financial reconciliation proofs.
- Support diagnostics can be captured and shared safely without risking credential leakage or Jordan PDPL violations (`ADR-031`, `PR-PRIVACY`).
- Live health aggregation surfaces SQL Server 2025 Express 10 GB capacity limits, `DatabaseIntegrityDiagnostics.SuiteSql` results, and SLA policy compliance in one read-only operational view that continues working during Maintenance Mode (`ADR-033`).
- Bilingual rehearsal certificates provide verifiable, printable/PDF release-readiness artifacts while preventing misleading production-deployment or `PR-MARKET` claims.
- **Local Windows 11 x64 LAN deployment constraints:** All 3 additive `acct` sidecar tables (`acct.OperationalRehearsalRun`, `acct.OperationalSlaPolicy`, `acct.OperationalDiagnosticsBundle`), Day-1 SQL Server triggers (`51049`–`51051`), live health and `DatabaseIntegrityDiagnostics.SuiteSql` aggregation, redacted diagnostics serializer, `/api/v1/operations/*` endpoints, and WPF `FixedDocument` + project-owned deterministic raster PDF rehearsal certificate rendering (`ADR-028`) run entirely on-premises on Windows 11 x64 workstations/LAN hosts with SQL Server 2025 Express (`ADR-004`). No cloud observability service, external APM/SaaS platform, third-party PDF library, or Windows Server-only component is required.

## Compliance with platform invariants

- **ADR-003 (API-mediated access):** Desktop clients access operational health, rehearsal runs, SLA policies, diagnostics bundles, and certificate DTOs exclusively through `/api/v1/operations/*` REST endpoints.
- **ADR-004 (SQL Server 2025 Express):** All 3 additive `acct` sidecar tables, filtered unique index, CHECK constraints, Day-1 SQL triggers `51049`–`51051`, and 10 GB database capacity telemetry run natively on SQL Server 2025 Express on Windows 11 x64.
- **ADR-005 & ADR-011 (Ledger truth & JOD precision):** Rehearsal closure diffs (`TrialBalanceDiff`, `ArReconciliationDiff`, `ApReconciliationDiff`) are stored at `decimal(19,3)` and must equal `0.000` for any `Passed` rehearsal; Enterprise Operations never posts synthetic ledger entries.
- **ADR-007 & ADR-032 (Immutability & SQL guards):** Day-1 triggers `51049`–`51051` enforce storage-engine immutability on rehearsal runs, archived SLA policies, and diagnostics bundles without modifying triggers `51001`–`51048`.
- **ADR-010 (Policy authorization):** All `/api/v1/operations/*` endpoints enforce granular company-scoped `Operations.*` permissions.
- **ADR-012, ADR-013 & ADR-014 (Audit separation, idempotency & retention):** Mutating operational commands enforce idempotency keys (`CommandId`) and emit non-PII audit events; rehearsal runs and diagnostics bundles are permanently retained and append-only; diagnostics bundles never read raw `audit.AuditEvent` payloads.
- **ADR-015 & ADR-024 (Bilingual collation & localization):** Rehearsal notes, SLA policy descriptions, operational dashboards, and rehearsal certificate print/PDF outputs support English and Arabic natively.
- **ADR-016 (GitHub CI closure gate):** Rehearsal runs bind to exact 40-character `GitCommitSha` and 64-character `ArtifactSha256` release provenance while preserving `production_deployment_completed = false` in repository automation.
- **ADR-017 (Responsibility-based naming):** All domain types, sidecar tables, API routes, permissions, and permanent documentation use responsibility-based domain names without planning-stage identifiers.
- **ADR-023 (Document evidence integrity):** Diagnostics bundles and rehearsal manifests seal canonical JSON payloads with deterministic 32-byte SHA-256 (`ManifestSha256`) verified via fixed-time comparison.
- **ADR-028 (PDF export renderer):** Bilingual rehearsal certificates render through WPF `FixedDocument` + the project-owned deterministic raster PDF writer with zero third-party PDF packages and zero client-side recalculation.
- **ADR-031 (Privacy & data governance):** Diagnostics bundle generation enforces zero access to `acct.PayrollEmployee`, `acct.PayrollRunLine`, `acct.Party`, `[privacy].*`, credentials, `DPAPI`, `ConnectionStrings`, `IConfiguration`, or `PasswordHash` (`PR-PRIVACY`).
- **ADR-033 (Transport security & Maintenance Mode):** `Operations:MaintenanceMode` remains strictly process-startup config-controlled (no HTTP toggle); mutating `/api/v1/operations/*` endpoints attach `FinancialWriteMetadata.Instance` and return HTTP `503` (`MAINTENANCE_MODE_ACTIVE`), while read-only health/integrity queries remain available.

## Related requirements

- `ERP-021` (Enterprise Operations)
- `ERP-017` (Advanced Audit & Compliance), `ERP-018` (Privacy & Data Governance), `ERP-019` (Reporting & Business Intelligence), `ERP-020` (Quality Engineering & Global Gates)
- `ADR-003`, `ADR-004`, `ADR-005`, `ADR-007`, `ADR-010`, `ADR-011`, `ADR-012`, `ADR-013`, `ADR-014`, `ADR-016`, `ADR-017`, `ADR-023`, `ADR-024`, `ADR-028`, `ADR-031`, `ADR-032`, `ADR-033`, `ADR-044`, `ADR-045`
- Compliance & operational handoff boundaries: `PR-MARKET`, `PR-PRIVACY`, `docs/release/deployment-closure.md`, `docs/operations/deployment-assurance.md`

## Verification

Automated domain, persistence, SQL Server, API, and end-to-end acceptance tests must verify:

1. `acct.OperationalRehearsalRun` enforces exact 40-char `GitCommitSha`, 64-char `ArtifactSha256`, `SchemaVersion`, `CommandId` idempotency, and fail-closed `Passed` invariants (`0.000` Trial Balance/AR/AP diffs and `0` integrity issues), while Day-1 SQL trigger `51049` blocks any `UPDATE` or `DELETE`.
2. `acct.OperationalSlaPolicy` enforces the filtered unique active policy per company (`WHERE Status = Active`), deterministic SLA evaluation against live operational metrics, and Day-1 SQL trigger `51050` blocking `DELETE` and post-archive or identity mutation.
3. `acct.OperationalDiagnosticsBundle` seals canonical redacted payloads with deterministic 32-byte `ManifestSha256` (verified via fixed-time comparison), structurally excludes `IConfiguration`, `ConnectionStrings`, `DPAPI`, `PasswordHash`, `acct.PayrollEmployee`, `acct.PayrollRunLine`, `acct.Party`, `[privacy].*`, and raw `audit.AuditEvent` payloads, and Day-1 SQL trigger `51051` blocks any `UPDATE` or `DELETE`.
4. Live health and capacity aggregation accurately composes `ISystemReadinessProbe`, `DatabaseIntegrityDiagnostics.SuiteSql` issue counts, SQL Server 2025 Express 10 GB capacity telemetry, Maintenance Mode status, and SLA evaluation without mutating ledger rows.
5. Zero `AddColumn` on pre-existing tables; Day-1 SQL Server triggers `51049`–`51051` are installed and active while triggers `51001`–`51048` remain completely unmodified.
6. Full compatibility with `ADR-033` config-controlled Maintenance Mode (no HTTP toggle; read-only `/api/v1/operations/*` endpoints succeed while mutating `/api/v1/operations/*` endpoints fail closed with HTTP `503` `MAINTENANCE_MODE_ACTIVE`) and granular company-scoped `Operations.*` RBAC (`ADR-010`).
7. Bilingual English/Arabic rehearsal certificates render deterministically through WPF `FixedDocument` + project-owned raster PDF writer (`ADR-028`) with exact provenance, `0.000` diffs, `0` integrity issues, `production_deployment_completed = false`, `PR-MARKET` boundary notice, and all 7 target-environment handoff obligations intact.
