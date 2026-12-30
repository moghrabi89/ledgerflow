# Enterprise Operations — architecture, rehearsal ledger, SLA governance, and redacted diagnostics invariants

Requirement: `ERP-021` Enterprise Operations. Closure condition: Deployment, upgrade, rollback, and restore are rehearsed against the exact release candidate with **3 additive `acct` sidecar tables** (`acct.OperationalRehearsalRun`, `acct.OperationalSlaPolicy`, `acct.OperationalDiagnosticsBundle`), **zero `AddColumn` on pre-existing tables**, and **Day-1 SQL Server triggers `51049`–`51051`** (leaving `51001`–`51048` untouched); persisted append-only rehearsal runs bound to exact 40-char `GitCommitSha`, 64-char `ArtifactSha256`, `SchemaVersion`, `0.000` Trial Balance/AR/AP financial diffs, `0` integrity issues, and `CommandId` idempotency; mutable-until-archived company-scoped SLA policies with a filtered unique active policy per company; append-only secret- and PII-redacted diagnostics bundles sealed with 32-byte `ManifestSha256` and zero `IConfiguration`/`ConnectionStrings`/`DPAPI`/`PasswordHash`/`PayrollEmployee`/`Party` exposure; live health, SQL Server 2025 Express capacity, and `DatabaseIntegrityDiagnostics.SuiteSql` aggregation; full compatibility with `ADR-033` config-controlled Maintenance Mode and granular `Operations.*` permissions (`ADR-010`); bilingual `FixedDocument` + deterministic raster PDF rehearsal certificates (`ADR-028`); and strict non-claim boundaries (`production_deployment_completed = false`, `PR-MARKET`, and all 7 target-environment handoff obligations) operating end-to-end on the local Windows 11 x64 LAN baseline.

Decision authority: ADR-046, within ADR-003 (API-mediated access), ADR-004 (SQL Server 2025 Express), ADR-005 (journal lines as financial source of truth), ADR-007 (posted immutability & reversal), ADR-010 (local auth & policy authorization), ADR-011 (JOD precision), ADR-012 (audit separation), ADR-013 (financial command idempotency), ADR-014 (posted history retention), ADR-015 (bilingual collation), ADR-016 (GitHub CI closure gate), ADR-017 (responsibility-based naming), ADR-019 (ERP module boundaries), ADR-023 (document storage & evidence integrity), ADR-024 (bilingual localization), ADR-028 (PDF export renderer), ADR-031 (privacy & data governance), ADR-032 (database financial immutability guards), ADR-033 (transport security & Maintenance Mode), ADR-044 (advanced audit & compliance), and ADR-045 (reporting & business intelligence).

## Existing foundations consumed

| Need | Existing capability | Use |
|---|---|---|
| Accounting closure invariants | `acct.JournalEntry`, `acct.JournalEntryLine`, Trial Balance, AR/AP reconciliation (`ADR-005`, `ADR-011`) | Supplies exact `decimal(19,3)` reconciliation deltas (`0.000`) required before any rehearsal run may be recorded as `Passed` |
| Database readiness & schema check | `ISystemReadinessProbe` (`EfSystemReadinessProbe`), `core.ApplicationRelease` (`ApplicationReleaseService`) | Supplies live database reachability, schema compatibility, expected vs. applied migration versions, and latest recorded release metadata |
| Database integrity diagnostics | `DatabaseIntegrityDiagnostics.SuiteSql` | Executed read-only during live health checks and rehearsals to verify zero structural, double-entry, or subledger integrity issues (`IntegrityIssueCount = 0`) |
| Config-controlled Maintenance Mode | `MaintenanceModeMiddleware`, `Operations:MaintenanceMode`, `FinancialWriteMetadata.Instance` (`ADR-033`) | Enforces startup-only Maintenance Mode (no HTTP toggle), returning HTTP `503` (`MAINTENANCE_MODE_ACTIVE`) on mutating `/api/v1/operations/*` endpoints while keeping read-only diagnostics available |
| Controlled deployment & handoff rules | `docs/release/deployment-control.json`, `docs/operations/deployment-assurance.md`, `docs/release/deployment-closure.md` | Governs the 16-step controlled deployment sequence, `production_deployment_completed = false`, `PR-MARKET`, and the 7 target-environment handoff obligations |
| Jordan PDPL privacy & audit boundary | `[privacy]` governance runtime (`ERP-018`, `ADR-031`, `PR-PRIVACY`) & `audit.AuditEvent` separation (`ADR-012`, `ADR-044`) | Enforces structural exclusion of `IConfiguration`, `ConnectionStrings`, `DPAPI`, `PasswordHash`, `acct.PayrollEmployee`, `acct.PayrollRunLine`, `acct.Party`, `[privacy].*`, and raw `audit.AuditEvent` payloads from diagnostics bundles |
| Bilingual print & deterministic PDF output | `PrintLayoutDocument` -> `FixedDocumentRenderer` -> project-owned raster PDF writer (`ADR-028`) | Renders bilingual English/Arabic operational rehearsal certificates directly from server-approved immutable `acct.OperationalRehearsalRun` DTOs |
| SQL storage-engine immutability | Existing SQL triggers `51001`–`51048` (`ADR-012`, `ADR-032`, `ADR-039`–`ADR-045`) | Preserved completely unmodified; complemented by Day-1 triggers `51049`–`51051` on the 3 additive `acct.Operational*` tables |

## Operational rehearsal provenance, zero-diff invariants & non-claim boundaries

All rehearsal validation, SLA evaluation, diagnostics redaction, live health aggregation, and certificate DTO preparation execute strictly server-side within company tenant boundaries. Client-side fabrication of rehearsal outcomes or client-side recalculation of financial diffs is prohibited.

- **Exact release-candidate provenance:** Every `acct.OperationalRehearsalRun` record requires:
  - `GitCommitSha`: exact 40-character lowercase hexadecimal Git commit SHA (`[0-9a-f]{40}`).
  - `ArtifactSha256`: exact 64-character lowercase hexadecimal SHA-256 digest (`[0-9a-f]{64}`) of the rehearsed release artifact.
  - `SchemaVersion`: exact applied schema/migration version string matching the rehearsed database.
  - `CommandId`: unique idempotency key (`ADR-013`) preventing duplicate rehearsal records on retry.
- **Fail-closed `Passed` closure gate:** A rehearsal run may only be recorded with `Outcome = Passed` when all four closure invariants hold simultaneously:
  - `TrialBalanceDiff == 0.000` (`decimal(19,3)`)
  - `ArReconciliationDiff == 0.000` (`decimal(19,3)`)
  - `ApReconciliationDiff == 0.000` (`decimal(19,3)`)
  - `IntegrityIssueCount == 0` (from `DatabaseIntegrityDiagnostics.SuiteSql`)
- **Strict non-claim boundaries (`production_deployment_completed = false`, `PR-MARKET`, and 7 handoff obligations):**
  - Repository automation and rehearsal ledger records unconditionally assert `production_deployment_completed = false` (`production_deployment_claim = false`).
  - Passing `ERP-021` rehearsals never constitutes a production deployment claim and never replaces `PR-MARKET` (the integrated Jordan accounting/tax/legal/privacy market-ready release review).
  - Target-environment/operator evidence remains explicitly required outside repository automation for all seven operational handoff controls:
    1. Windows Service installation and service-account behavior;
    2. Office-LAN routing and TLS trust;
    3. Windows Task Scheduler execution;
    4. Production backup-volume permissions;
    5. Independent/secondary-copy infrastructure;
    6. Local WPF interaction;
    7. Physical printer behavior.

## Persistence schema (3 additive `acct` sidecar tables + SQL triggers `51049`–`51051`)

To preserve strict schema isolation (`ADR-046`), **zero `AddColumn` migrations** are permitted on `core.Company`, `core.ApplicationRelease`, `acct.JournalEntry`, `acct.JournalEntryLine`, `audit.AuditEvent`, or any other pre-existing table. SQL Server triggers `51001`–`51048` remain completely untouched.

| # | Sidecar Table | Schema | Responsibility | Key Constraints & Immutability |
|---|---|---|---|---|
| 1 | `acct.OperationalRehearsalRun` | `[acct]` | Company-scoped **append-only** ledger of deployment, upgrade, rollback, and backup/restore rehearsals (`RehearsalCode`, `RehearsalKind`, `Outcome`, 40-char `GitCommitSha`, 64-char `ArtifactSha256`, `SchemaVersion`, `TrialBalanceDiff` `decimal(19,3)`, `ArReconciliationDiff` `decimal(19,3)`, `ApReconciliationDiff` `decimal(19,3)`, `IntegrityIssueCount`, `DurationSeconds`, `BackupVerified`, `RollbackVerified`, `ProductionDeploymentCompleted` bit constrained to `0` for rehearsals, `ManifestJson`, 32-byte `ManifestSha256`, `ExecutedByUserId`, `ExecutedAtUtc`, `Notes`, `CommandId`) | Composite FK to `core.Company`; unique `(CompanyId, RehearsalCode)` and unique `(CompanyId, CommandId)`; CHECK `LEN(GitCommitSha) = 40`, `LEN(ArtifactSha256) = 64`, `IntegrityIssueCount >= 0`, `DATALENGTH(ManifestSha256) = 32`, and CHECK enforcing `Outcome <> Passed OR (TrialBalanceDiff = 0 AND ArReconciliationDiff = 0 AND ApReconciliationDiff = 0 AND IntegrityIssueCount = 0)`; protected by **SQL Trigger `51049`** |
| 2 | `acct.OperationalSlaPolicy` | `[acct]` | Company-scoped **mutable-until-archived** operational SLA policy (`PolicyCode`, bilingual `NameEn`/`NameAr`, `TargetRtoMinutes`, `TargetRpoMinutes`, `MaxRehearsalAgeDays`, `MaxBackupAgeHours`, `MaxDatabaseCapacityPercent`, `MaxHostDiskPercent`, `Status` `Active`/`Archived`, `Notes`, `CreatedByUserId`, `CreatedAtUtc`, `UpdatedByUserId`, `UpdatedAtUtc`, `CommandId`, 8-byte `RowVersion`) | Composite FK to `core.Company`; unique `(CompanyId, PolicyCode)`; **filtered unique index `UX_OperationalSlaPolicy_ActivePerCompany` on `(CompanyId) WHERE Status = 1 (Active)`**; CHECK positive bounds (`TargetRtoMinutes > 0`, `TargetRpoMinutes > 0`, `MaxRehearsalAgeDays > 0`, `MaxBackupAgeHours > 0`, `MaxDatabaseCapacityPercent BETWEEN 1 AND 100`, `MaxHostDiskPercent BETWEEN 1 AND 100`); protected by **SQL Trigger `51050`** |
| 3 | `acct.OperationalDiagnosticsBundle` | `[acct]` | Company-scoped **append-only** secret- and PII-redacted diagnostics snapshot (`BundleCode`, `RedactionProfileVersion`, `PayloadJson`, 32-byte `ManifestSha256`, `GeneratedByUserId`, `GeneratedAtUtc`, `Notes`, `CommandId`) | Composite FK to `core.Company`; unique `(CompanyId, BundleCode)` and unique `(CompanyId, CommandId)`; CHECK `DATALENGTH(ManifestSha256) = 32`; protected by **SQL Trigger `51051`** (`AFTER UPDATE, DELETE`) |

### SQL Server immutability triggers (`51049`–`51051`)

- **Trigger `51049` (`acct.OperationalRehearsalRun`, `AFTER UPDATE, DELETE`):** Rejects any `UPDATE` or `DELETE` unconditionally (`THROW 51049`), guaranteeing strict append-only immutability of recorded rehearsal runs, provenance digests, and zero-diff closure proofs.
- **Trigger `51050` (`acct.OperationalSlaPolicy`, `AFTER UPDATE, DELETE`):** Rejects `DELETE` unconditionally (`THROW 51050`) and blocks any `UPDATE` once a policy reaches `Status = Archived` or any mutation of immutable identity columns (`CompanyId`, `PolicyCode`), while allowing threshold updates or `Active -> Archived` transitions on active policies.
- **Trigger `51051` (`acct.OperationalDiagnosticsBundle`, `AFTER UPDATE, DELETE`):** Rejects any `UPDATE` or `DELETE` unconditionally (`THROW 51051`), guaranteeing strict append-only immutability of redacted diagnostics bundles and their 32-byte `ManifestSha256` seals.
- All pre-existing SQL Server triggers (`51001`–`51048`) remain completely unmodified.

## API endpoints (`/api/v1/operations/*`) and permissions (`Operations.*`)

All endpoints enforce company-scoped authorization (`ADR-010`). Maintenance Mode (`Operations:MaintenanceMode`) remains strictly configuration-controlled at process startup (`ADR-033`) with **no HTTP toggle endpoint**. Mutating endpoints attach `FinancialWriteMetadata.Instance` (returning HTTP `503` `MAINTENANCE_MODE_ACTIVE` during Maintenance Mode) and enforce idempotency keys (`CommandId`, `ADR-013`), while read-only operational endpoints remain available during Maintenance Mode:

| Endpoint | Method | Permission | Maintenance Mode (`ADR-033`) | Purpose |
|---|---|---|---|---|
| `/api/v1/operations/health` | `GET` | `Operations.View` | **Allowed** (read-only) | Returns live aggregated operational health: `ISystemReadinessProbe`, `DatabaseIntegrityDiagnostics.SuiteSql` issue count & check summary, SQL Server 2025 Express 10 GB capacity utilization, local host disk utilization, Maintenance Mode state, latest `ApplicationRelease`, latest rehearsal provenance, and live SLA evaluation |
| `/api/v1/operations/rehearsals` | `GET` | `Operations.View` | **Allowed** (read-only) | Lists append-only `acct.OperationalRehearsalRun` records for the authenticated company |
| `/api/v1/operations/rehearsals` | `POST` | `Operations.ManageRehearsals` | **Blocked (`503`)** (`FinancialWriteMetadata.Instance`) | Records a new append-only `acct.OperationalRehearsalRun` bound to exact 40-char `GitCommitSha`, 64-char `ArtifactSha256`, `SchemaVersion`, `0.000` diffs (for `Passed`), `0` integrity issues, and `CommandId` |
| `/api/v1/operations/rehearsals/{rehearsalId}` | `GET` | `Operations.View` | **Allowed** (read-only) | Retrieves a single immutable `acct.OperationalRehearsalRun` with `ManifestSha256` verification proof |
| `/api/v1/operations/rehearsals/{rehearsalId}/certificate` | `GET` | `Operations.ExportCertificates` | **Allowed** (read-only) | Returns the server-approved bilingual rehearsal certificate DTO (including `production_deployment_completed = false`, `PR-MARKET` notice, and the 7 handoff obligations) for WPF `FixedDocument` + raster PDF rendering (`ADR-028`) |
| `/api/v1/operations/sla-policies` | `GET` | `Operations.View` | **Allowed** (read-only) | Lists company-scoped `acct.OperationalSlaPolicy` records (active and archived) |
| `/api/v1/operations/sla-policies` | `POST` | `Operations.ManageSla` | **Blocked (`503`)** (`FinancialWriteMetadata.Instance`) | Creates a new `acct.OperationalSlaPolicy` (enforcing at most one `Active` policy per company via filtered unique index) |
| `/api/v1/operations/sla-policies/{policyId}` | `PUT` | `Operations.ManageSla` | **Blocked (`503`)** (`FinancialWriteMetadata.Instance`) | Updates thresholds/notes on an `Active` SLA policy or transitions `Active -> Archived` with `RowVersion` concurrency |
| `/api/v1/operations/sla-policies/evaluate` | `GET` | `Operations.View` | **Allowed** (read-only) | Evaluates live operational metrics deterministically against the company's active `acct.OperationalSlaPolicy` |
| `/api/v1/operations/diagnostics/bundles` | `GET` | `Operations.View` | **Allowed** (read-only) | Lists append-only redacted `acct.OperationalDiagnosticsBundle` snapshots |
| `/api/v1/operations/diagnostics/bundles` | `POST` | `Operations.GenerateDiagnostics` | **Blocked (`503`)** (`FinancialWriteMetadata.Instance`) | Generates and persists a new append-only, secret/PII-redacted `acct.OperationalDiagnosticsBundle` sealed with 32-byte `ManifestSha256` |
| `/api/v1/operations/diagnostics/bundles/{bundleId}` | `GET` | `Operations.View` | **Allowed** (read-only) | Retrieves a redacted `acct.OperationalDiagnosticsBundle` with fixed-time `ManifestSha256` integrity verification |

## Live health, capacity & SLA evaluation matrix

The live health aggregator evaluates operational readiness strictly server-side from read-only probes (`ISystemReadinessProbe`, `DatabaseIntegrityDiagnostics.SuiteSql`, SQL Server Express file-size metadata, host volume telemetry, and latest rehearsal/release records) and compares observed metrics deterministically against the single `Active` `acct.OperationalSlaPolicy` for the company:

| Metric / Signal | Source | `Healthy` | `Warning` | `Breached` | When No Active Policy Exists |
|---|---|---|---|---|---|
| **Database Reachability & Schema Compatibility** | `ISystemReadinessProbe` | `DatabaseReachable == true` and `SchemaCompatible == true` | N/A | `DatabaseReachable == false` or `SchemaCompatible == false` | Evaluated unconditionally (`Breached` if not ready) |
| **Database Integrity Diagnostics** | `DatabaseIntegrityDiagnostics.SuiteSql` | `IntegrityIssueCount == 0` | N/A | `IntegrityIssueCount > 0` | Evaluated unconditionally (`Breached` if `> 0`) |
| **Rehearsal Freshness (Days)** | Latest `Passed` `acct.OperationalRehearsalRun` | `AgeDays <= MaxRehearsalAgeDays * 0.80` | `MaxRehearsalAgeDays * 0.80 < AgeDays <= MaxRehearsalAgeDays` | `AgeDays > MaxRehearsalAgeDays` or no `Passed` rehearsal exists | `NotConfigured` |
| **Recovery Time (RTO Minutes)** | Latest `Passed` restore/rollback rehearsal `DurationSeconds` | `DurationMinutes <= TargetRtoMinutes * 0.80` | `TargetRtoMinutes * 0.80 < DurationMinutes <= TargetRtoMinutes` | `DurationMinutes > TargetRtoMinutes` | `NotConfigured` |
| **Backup Freshness (RPO / Max Backup Age Hours)** | Verified backup timestamp metadata | `AgeHours <= MaxBackupAgeHours * 0.80` | `MaxBackupAgeHours * 0.80 < AgeHours <= MaxBackupAgeHours` | `AgeHours > MaxBackupAgeHours` | `NotConfigured` |
| **SQL Server 2025 Express Capacity (%)** | `sys.database_files` vs. 10 GB Express cap (`ADR-004`) | `UsedPct <= MaxDatabaseCapacityPercent * 0.80` | `MaxDatabaseCapacityPercent * 0.80 < UsedPct <= MaxDatabaseCapacityPercent` | `UsedPct > MaxDatabaseCapacityPercent` | `NotConfigured` |
| **Local Host Disk Utilization (%)** | Local Windows 11 host volume metadata | `UsedPct <= MaxHostDiskPercent * 0.80` | `MaxHostDiskPercent * 0.80 < UsedPct <= MaxHostDiskPercent` | `UsedPct > MaxHostDiskPercent` | `NotConfigured` |
| **Maintenance Mode State** | `Operations:MaintenanceMode` (`ADR-033`) | `false` (normal operation) | `true` (planned maintenance active; writes blocked with `503`) | N/A | Reported verbatim |

- Overall SLA status rolls up deterministically as `Breached` > `Warning` > `Healthy` (or `NotConfigured` for policy-dependent checks when no active `acct.OperationalSlaPolicy` exists, while readiness and `DatabaseIntegrityDiagnostics.SuiteSql` always fail closed on error).

## Secret & PII redaction contract (`ADR-031`, `PR-PRIVACY`)

`acct.OperationalDiagnosticsBundle` enforces defense-in-depth redaction so support bundles can never leak credentials, cryptographic material, or Jordan PDPL personal data:

1. **Strict allow-list payload construction:** Diagnostics builders assemble a strongly typed canonical JSON payload containing **only** operational metadata:
   - Application version, API version, expected/applied `SchemaVersion`, and runtime OS/architecture summary (Windows 11 x64);
   - `ISystemReadinessProbe` result and `Operations:MaintenanceMode` boolean flag;
   - `DatabaseIntegrityDiagnostics.SuiteSql` check names and aggregate `IntegrityIssueCount` (zero row-level financial or personal values);
   - SQL Server 2025 Express database size vs. 10 GB cap and local disk percentage;
   - Active `acct.OperationalSlaPolicy` thresholds and evaluated SLA statuses;
   - Latest `ApplicationRelease` and `acct.OperationalRehearsalRun` provenance metadata (`GitCommitSha`, `ArtifactSha256`, `SchemaVersion`, `Outcome`, `0.000` diffs, `production_deployment_completed = false`).
2. **Explicit structural denylist (zero exposure):** Diagnostics services and read stores MUST NEVER query, reference, or serialize:
   - `IConfiguration` root/section dumps or raw process environment variables;
   - `ConnectionStrings` or SQL authentication credentials;
   - `DPAPI` protected payloads, key rings, or certificate private keys;
   - `PasswordHash`, password salts, opaque bearer tokens, or session SHA-256 digests;
   - `acct.PayrollEmployee`, `acct.PayrollRunLine`, `acct.Party`, `[privacy].*`, or raw `audit.AuditEvent` payloads.
3. **Fail-closed redaction verification & 32-byte `ManifestSha256` sealing:** Before persisting `acct.OperationalDiagnosticsBundle`, a deterministic redaction verifier scans the canonical JSON payload for prohibited keys/markers (`ConnectionStrings`, `PasswordHash`, `DPAPI`, `IConfiguration`, `Bearer `, SQL Server connection-string credentials, `PayrollEmployee`, `NationalId`, `Iban`) and rejects generation fail-closed if any violation is detected. The verified canonical JSON is sealed with a deterministic 32-byte SHA-256 hash (`ManifestSha256`) verified via fixed-time comparison (`CryptographicOperations.FixedTimeEquals`, `ADR-023`).

## WPF Desktop workspace and bilingual rehearsal certificate PDF pipeline (`ADR-028`)

The Desktop Enterprise Operations console communicates exclusively through `/api/v1/operations/*` (`ADR-003`) and provides bilingual (English/Arabic, `ADR-024`) operational views:

- **Live Health, Capacity & SLA Dashboard:** Displays `ISystemReadinessProbe` status, `DatabaseIntegrityDiagnostics.SuiteSql` summary, SQL Server 2025 Express 10 GB capacity gauge, Maintenance Mode banner (`ADR-033`, read-only indicator with zero toggle button), and active SLA policy compliance badges.
- **Rehearsal Ledger, SLA Policy & Diagnostics Workbench:** Lists immutable `acct.OperationalRehearsalRun` history, manages `acct.OperationalSlaPolicy` (`Active -> Archived`), generates/verifies redacted `acct.OperationalDiagnosticsBundle` snapshots, and displays the permanent seven-item target-environment handoff checklist.
- **Bilingual Rehearsal Certificate Print / Raster PDF Pipeline (`ADR-028`):**
  ```text
  server-approved OperationalRehearsalRun certificate DTO (/api/v1/operations/rehearsals/{id}/certificate)
  -> rehearsal certificate template adapter
  -> PrintLayoutDocument
  -> FixedDocumentRenderer (WPF bilingual English/Arabic shaping)
  -> exact FixedPage visuals
  -> project-owned deterministic raster PDF writer (atomic temp-file swap)
  ```
  Zero third-party PDF packages are used, the Desktop client performs zero recalculation, and every rendered certificate page preserves exact `GitCommitSha`, `ArtifactSha256`, `SchemaVersion`, `0.000` diffs, `0` integrity issues, `production_deployment_completed = false`, the `PR-MARKET` boundary notice, and all 7 target-environment handoff obligations.

## Mandatory verification matrix (acceptance tests)

Every implementation and closure gate for Enterprise Operations (`ERP-021`) must verify all seven mandatory acceptance scenarios through automated domain, persistence, SQL Server, API, and end-to-end tests:

| # | Mandatory Acceptance Test | Expected Verified Behavior |
|---|---|---|
| 1 | **Append-only `acct.OperationalRehearsalRun` provenance, zero-diff closure gate & trigger `51049`** | Recording a rehearsal enforces 40-char lowercase hex `GitCommitSha`, 64-char lowercase hex `ArtifactSha256`, `SchemaVersion`, and `CommandId` idempotency; `Outcome = Passed` is rejected fail-closed if any of `TrialBalanceDiff`, `ArReconciliationDiff`, `ApReconciliationDiff` is non-zero (`!= 0.000`) or `IntegrityIssueCount != 0`; `ProductionDeploymentCompleted` remains `false`; SQL `UPDATE` or `DELETE` fails closed with SQL error `51049`. |
| 2 | **Mutable-until-archived `acct.OperationalSlaPolicy`, filtered unique active policy & trigger `51050`** | At most one `Active` SLA policy per company is enforced by the filtered unique index (`WHERE Status = Active`); active policies allow governed threshold updates and `Active -> Archived` transition with `RowVersion` concurrency; SQL `DELETE`, post-archive `UPDATE`, or identity mutation fails closed with SQL error `51050`; SLA evaluation deterministically classifies `Healthy`, `Warning`, `Breached`, and `NotConfigured`. |
| 3 | **Append-only `acct.OperationalDiagnosticsBundle`, secret/PII redaction & trigger `51051`** | Generated diagnostics bundles contain only allow-listed operational telemetry with zero `IConfiguration`, `ConnectionStrings`, `DPAPI`, `PasswordHash`, `acct.PayrollEmployee`, `acct.PayrollRunLine`, `acct.Party`, `[privacy].*`, or raw `audit.AuditEvent` exposure; canonical JSON is sealed with deterministic 32-byte `ManifestSha256` verified via fixed-time comparison; SQL `UPDATE` or `DELETE` fails closed with SQL error `51051`. |
| 4 | **Live health, SQL Server 2025 Express capacity & `DatabaseIntegrityDiagnostics.SuiteSql` aggregation** | `/api/v1/operations/health` aggregates `ISystemReadinessProbe`, live `DatabaseIntegrityDiagnostics.SuiteSql` execution (`IntegrityIssueCount = 0` on clean ledger), SQL Server 2025 Express 10 GB capacity percentage, local host disk utilization, Maintenance Mode status, and SLA evaluation with zero mutation of ledger or audit tables. |
| 5 | **Zero `AddColumn` on pre-existing tables & SQL triggers `51001`–`51048` untouched** | Schema and migration verification confirms zero `AddColumn` on pre-existing tables, exactly 3 additive `acct.Operational*` sidecar tables, Day-1 triggers `51049`–`51051` installed and active, and pre-existing triggers `51001`–`51048` completely unmodified. |
| 6 | **Full `ADR-033` config-controlled Maintenance Mode compatibility & granular `Operations.*` RBAC** | No HTTP endpoint toggles Maintenance Mode; when `Operations:MaintenanceMode = true`, all mutating `/api/v1/operations/*` endpoints fail closed with HTTP `503` (`MAINTENANCE_MODE_ACTIVE`), while read-only `/api/v1/operations/*` health/rehearsal/SLA/diagnostics endpoints succeed; unauthorized callers are rejected per granular `Operations.*` permission (`ADR-010`). |
| 7 | **Bilingual `FixedDocument` + raster PDF rehearsal certificate (`ADR-028`) & strict non-claim boundaries** | Rehearsal certificates render bilingual English/Arabic pages via `FixedDocumentRenderer` + project-owned deterministic raster PDF writer with zero third-party PDF packages and preserve exact `GitCommitSha`, `ArtifactSha256`, `SchemaVersion`, `0.000` diffs, `0` integrity issues, `production_deployment_completed = false`, `PR-MARKET` boundary notice, and all 7 target-environment handoff obligations. |

## Compliance boundaries and local LAN constraints

- **Strict non-production-deployment & `PR-MARKET` boundary:** Repository automation and `acct.OperationalRehearsalRun` records unconditionally maintain `production_deployment_completed = false` (`production_deployment_claim = false`). Passing `ERP-021` rehearsals never constitutes a production deployment claim and never grants `PR-MARKET` (integrated Jordan accounting/tax/legal/privacy market-ready release sign-off).
- **Seven target-environment handoff obligations:** Target-machine and operator evidence remains external and mandatory before any production deployment claim for: (1) Windows Service installation and service-account behavior, (2) Office-LAN routing and TLS trust, (3) Windows Task Scheduler execution, (4) Production backup-volume permissions, (5) Independent/secondary-copy infrastructure, (6) Local WPF interaction, and (7) Physical printer behavior.
- **Jordan PDPL & secret isolation (`ADR-031`, `PR-PRIVACY`):** Operational diagnostics bundles structurally exclude credentials, `IConfiguration`, `ConnectionStrings`, `DPAPI`, `PasswordHash`, `acct.PayrollEmployee`, `acct.PayrollRunLine`, `acct.Party`, `[privacy].*`, and raw `audit.AuditEvent` payloads.
- **Local Windows 11 x64 LAN deployment (`ADR-004`, `ADR-028`):** All 3 additive `acct` sidecar tables (`acct.OperationalRehearsalRun`, `acct.OperationalSlaPolicy`, `acct.OperationalDiagnosticsBundle`), Day-1 SQL Server triggers (`51049`–`51051`), live health and `DatabaseIntegrityDiagnostics.SuiteSql` aggregation, redacted diagnostics serializer, `/api/v1/operations/*` endpoints, and WPF `FixedDocument` + project-owned deterministic raster PDF rehearsal certificate rendering operate entirely on-premises on Windows 11 x64 workstations/LAN hosts with SQL Server 2025 Express. No cloud observability service, external SaaS telemetry platform, third-party PDF library, or Windows Server-only component is required.
