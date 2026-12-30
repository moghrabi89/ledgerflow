# LedgerFlow 0.15.1 (`v1.0.0-rc1`) — Release Candidate Notes

## Release status

The LedgerFlow 0.15.1 (`v1.0.0-rc1` Post-Roadmap Hardening & Production Polish) integrated accounting core and ERP expansion baseline is **Release Candidate frozen**.

The frozen candidate identity is the immutable Git commit containing this manifest/notes state on PR #25. Its exact SHA is recorded by GitHub PR/CI evidence and the controlled Google Drive P14 closure checkpoint rather than self-embedded in this commit: embedding a commit's own SHA would necessarily create a different commit SHA.

## Version identity

- Application version: `0.15.1` (GitHub Release tag: `v1.0.0-rc1`)
- API version: `1.0`
- Minimum compatible Desktop version: `0.15.1`
- OpenAPI contract: `3.2.0`
- .NET SDK: `11.0.100`
- Runtime target: `net11.0`
- Language baseline: C# 15
- Database platform: SQL Server 2025 Express
- Validated SQL Server engine baseline: `17.0.5065.9`
- Desktop compatibility baseline: Windows 11 x64

## Database and schema

The expected current schema version is:

`20261230112207_AddFinalPersistenceImmutabilityHardening` (35 committed migrations; 65 SQL Server financial immutability triggers with error codes `51001`–`51065`).

Committed migrations, in order:

1. `20261206102910_InitialLedgerSchema`
2. `20261206110000_AddPersistenceIntegrityGuards`

The release requires no pending EF model changes and requires successful generation/review of the forward idempotent migration script.

Database text semantics remain:

- database/human-language collation: `Arabic_100_CI_AS_SC_UTF8`;
- invariant business/security identifiers: `Latin1_General_100_BIN2`.

## Functional release scope

LedgerFlow 0.15.1 (`v1.0.0-rc1`) includes:

- Post-Roadmap Hardening & Production Polish (`0.15.1` / `v1.0.0-rc1`: final persistence immutability hardening migration `20261230112207_AddFinalPersistenceImmutabilityHardening` completing 65 SQL Server immutability triggers `51001`–`51065` across 35 committed migrations, expanded governance validation across all 46 accepted architecture decisions `ADR-001`–`ADR-046`, refreshed regulatory authority verification dates and `PR-*` professional-review checkpoint descriptions, and synchronized `0.15.1` runtime/manifest/deployment-control identity);

- Enterprise Operations (`ERP-021`: deployment, upgrade, rollback, and restore rehearsal ledger against exact release-candidate identity, operational SLA policy governance, live runtime health and capacity telemetry, redacted support-diagnostics bundle export with database immutability triggers, deterministic bilingual operations print/PDF output, completing 23/23 registered ERP capabilities with strict rehearsal-evidence-only non-claim boundaries — target-environment operational handoff and external `PR-MARKET` professional review remain required, and no production deployment or blanket statutory compliance claim is made);
- Reporting & Business Intelligence (`ERP-019`: documented and reproducible operational KPI definitions and evaluations derived strictly from posted/reversed GL lines without mutating accounting history, multi-period and organizational-dimension comparative analytics, immutable published management report packs with SHA-256 lineage and database immutability triggers, deterministic bilingual KPI and management-pack print/PDF output, and strict operational-indicator vs. statutory-statement non-claim boundaries — operational management indicators are explicitly distinguished from statutory IFRS financial statements and carry no statutory or IFRS compliance claim);
- Advanced Audit & Compliance (`ERP-017`: tamper-evident SHA-256 audit chain sealing and cryptographic verification, automated compliance control scans and findings acknowledgment/resolution lifecycle, compliance attestations tracking external professional review checkpoints, immutable audit evidence packs with SHA-256 manifest verification and database immutability triggers, deterministic bilingual compliance dashboard and evidence-pack print/PDF output, and strict technical-assurance-only non-claim boundaries — all six external `PR-*` professional review checkpoints (`PR-TAX`, `PR-EINV`, `PR-PRIVACY`, `PR-IFRS`, `PR-PAYROLL`, `PR-MARKET`) remain required for legal, statutory, or market compliance sign-off, and no blanket statutory compliance claim is made);
- Payroll & Employee Accounting (`ERP-016`: employee payroll master records with PDPL PII isolation and non-plaintext audit enforcement, effective-dated statutory rule versions and progressive tax brackets with zero hardcoded rates, fail-closed `PR-PAYROLL` regime activation with `<= 366`-day review validity, 3-step `Draft -> Lines -> Posted` payroll runs gated by centralized Maker/Checker workflow approval and database immutability triggers, balanced double-entry GL posting and governed reversal, deterministic bilingual payslip and payroll register print/PDF output, and strict fail-closed `PR-PAYROLL` / `PR-PRIVACY` / `PR-MARKET` statutory production activation boundaries — no statutory payroll or PDPL compliance claim is made prior to signed professional review);
- Budgeting & Forecasting (`ERP-012`: fiscal-year budget versions, rolling forecasts, monthly period allocations across accounts and organizational dimensions, budget revisions with Maker/Checker approval workflow and database immutability triggers, live Budget-vs-Actual variance analysis derived strictly from posted/reversed GL lines without mutating accounting history, deterministic print/PDF output, and strict separation between planning data and statutory accounting);

- Financial Statements (`ERP-005`: persisted Statement of Financial Position, Statement of Profit or Loss, Statement of Changes in Equity, and indirect-method Statement of Cash Flows derived strictly from posted/reversed GL lines and approved IFRS report-mapping templates, with comparative periods, line drill-down, immutable published snapshots with SHA-256 lineage and database immutability triggers, deterministic print/PDF output, and strict `PR-IFRS` / `PR-MARKET` compliance-claim boundaries — no blanket statutory or IFRS compliance claim is made);
- IFRS Accounting Readiness (`ERP-015`: IFRS-readiness controls implemented for versioned accounting policy governance, report-mapping templates and account-to-statement line mappings, disclosure notes, immutable approved-state database triggers, and fail-closed `PR-IFRS` compliance-claim boundary — no blanket statutory or IFRS compliance claim is made);
- Period & Year-End Closing (`ERP-006`: period-close runs with checklist evaluation, soft-close/reopen governance, year-end closing entries to Retained Earnings with finalized immutability triggers, append-only fiscal-year opening balance rollover snapshots, and close audit evidence);
- Fixed Assets (`ERP-009`: asset categories, fixed asset register with sub-assets, acquisition/capitalization, Straight-Line and Declining Balance period depreciation runs, disposals/retirements, impairments, transfers, posted immutability triggers, and asset-register-to-GL reconciliation);
- Inventory & Warehousing (`ERP-008`: warehouses, items, UoM conversions, FIFO and Weighted Average perpetual valuation policies, goods receipts, sales issues, inter-warehouse transfers, stock adjustments, physical inventory counts with posted immutability triggers, stock ledger, and inventory-to-GL valuation reconciliation);
- Cash & Treasury (`ERP-007`: treasury bank/cash/petty-cash accounts, bank statement import, bank reconciliation & matching with finalized immutability triggers, treasury transfers, adjustments, and cheque register);
- Jordan National E-Invoicing / JoFotara integration (`ERP-004`, fail-closed production activation boundary pending `JO-ISTD-EINV` and `PR-EINV`);

- Company settings, Chart of Accounts, Parties and fiscal periods;
- Manual Journal Draft/Post/Reverse lifecycle;
- Receipt Voucher Draft/Post/Reverse;
- Payment Voucher Draft/Post/Reverse, including direct-expense payments;
- server-side official numbering;
- durable financial `CommandId` idempotency and ambiguous-response recovery;
- rowversion concurrency;
- General Journal and General Ledger;
- Trial Balance;
- Party/account statements;
- AR/AP reconciliation;
- deterministic print models, preview and PDF delivery;
- administration, user/role permissions and audit viewer;
- health/readiness and maintenance mode;
- backup/restore and migration rehearsal controls;
- native OpenAPI generation and RFC 9457-compatible error behavior.

The financial source of truth is Posted/Reversed Journal history.

## Acceptance state

Automated evidence currently establishes:

- 20 release-blocking accounting scenarios mapped to executable evidence;
- 302 automated tests passing in the latest controlled deployment-assurance validation run;
- SQL Server persistence, migration/model consistency and recovery validation;
- OpenAPI runtime validation;
- locked restore and NuGet Audit;
- formatting/analyzers;
- CodeQL;
- professional-review gate satisfied by repository-owner attestation of completed external review.

**Human UAT is Accepted — repository owner attested.** The owner gave explicit final-release acceptance after being informed that Human UAT was the remaining gate. The sign-off is recorded in `docs/testing/user-acceptance-signoff.md`. This does not fabricate task-level manual artifacts that were not supplied; deployment-specific physical and machine checks remain target-deployment operational obligations.

## Known limitations

1. Sales and Purchase invoicing are not implemented in V1.
2. Jordan National E-Invoicing runtime integration is outside the V1 executable scope; this release makes no invoice-system compliance claim.
3. Maker/Checker is deferred.
4. Binary attachment storage is deferred; V1 records source-document references/metadata instead.
5. Windows 11 x64 is the controlled Desktop baseline. A specific Windows Server release is not represented as supported.
6. Physical printer behavior remains a human/deployment verification item.
7. Windows Service account behavior, office-LAN routing/TLS trust, Windows Task Scheduler execution, production backup-volume permissions and secondary-copy infrastructure are deployment-specific checks.
8. Task-level manual UAT artifacts are not stored in the repository; owner acceptance is explicit, while machine-specific and physical deployment checks remain target-deployment operational obligations.

## Deferred decisions

The following capabilities are intentionally outside the V1 release baseline and require controlled future change:

- Maker/Checker workflow;
- managed binary attachment storage;
- Sales/Purchase invoicing and Jordan National E-Invoicing runtime integration.

## Security and compliance notes

- Package restore is locked and subject to NuGet Audit.
- Release configuration build, analyzers, formatting checks and CodeQL are required gates.
- Posted financial history is not corrected by destructive editing; correction uses reversal/new correct entry.
- The Jordan professional-review gate is satisfied based on the repository owner's attestation that external professional review was completed with favorable feedback.
- That review-gate completion does **not** create an unrestricted marketing assertion that every LedgerFlow deployment is fully or statutorily compliant with all Jordanian requirements. Claim scope remains limited to the actual reviewed deployment/scope.

## Backup and restore prerequisite

Production deployment requires a verified backup/recovery posture. At minimum:

- create the appropriate pre-migration `CHECKSUM + COPY_ONLY` backup;
- execute `RESTORE VERIFYONLY WITH CHECKSUM`;
- preserve the documented backup/restore evidence;
- use the controlled migration rehearsal and rollback procedure;
- validate restore into an isolated database when recovery evidence applies;
- execute DBCC and LedgerFlow integrity diagnostics after restore;
- confirm AR/AP reconciliation, Trial Balance equality and durable CommandExecution preservation.

Operational references:

- `docs/operations/backup-policy.md`
- `docs/operations/restore-runbook.md`
- `docs/operations/migration-rehearsal.md`
- `docs/testing/recovery-assurance-validation.md`

## Release Candidate freeze rule

The release is **frozen**.

Freeze rules:

- the exact frozen Git commit is the commit containing this manifest/notes state and is recorded in PR/CI/Drive closure evidence;
- every required workflow must be green on that exact candidate before merge;
- Human UAT is accepted by repository-owner attestation;
- no unresolved Critical/Blocker defect may remain;
- release metadata must reconcile with executable version/schema state;
- no feature additions are allowed after freeze;
- any approved release-blocking defect fix invalidates the current candidate identity and requires complete revalidation.

The machine-readable companion is `docs/release/release-manifest.json`.


## Deployment-assurance closure

The repository release-engineering and controlled-deployment-assurance scope is closed only after the exact merged `main` SHA passes Build/Test, Governance and CodeQL. This closure does **not** assert that a production Windows Service, office-LAN TLS path, Windows Task Scheduler job, production backup volume, secondary-copy path, local WPF interaction or physical printer was exercised from the connected environment.

Those machine-specific controls are transferred as explicit target-deployment operational obligations. CI evidence may prove the release artifact, application/runtime contracts, SQL Server recovery path, accounting smoke, audit behavior and compatibility contracts, but it may not substitute for target-machine evidence.
