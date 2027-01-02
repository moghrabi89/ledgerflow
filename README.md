# LedgerFlow (`v1.0.1`)

LedgerFlow is a Windows-first accounting and ERP system for a local office LAN, built around a strict double-entry accounting kernel and an API-mediated architecture (`48` ADRs).

## Current executable baseline (`v1.0.1`)

The repository implements the V1 accounting core, additive ERP expansion baseline, and `v1.0.1` production-hardened release on .NET 11 / C# 15:

- WPF Desktop / MVVM client (`32` ViewModels, `39` theme-disciplined views, `2,337` bilingual keys) with Arabic/English (`ar-JO` / `en-US`) UX, fail-closed authentication UX, global unhandled exception logging, daily journal/voucher/invoice/inventory workflows, and Soft Light Fluent Financial design system;
- ASP.NET Core 11 API with Windows Service hosting support, HTTPS/TLS 1.2+ transport hardening, and structured JSON rolling file logging;
- SQL Server 2025 Express / EF Core 11 persistence (`40` committed migrations) with `88` database-level financial and governance immutability triggers (`ADR-032`, error codes `51001`–`51088`), runtime `ledgerflow_app` least-privilege grants, and append-only audit enforcement;
- local authentication, roles, server-side permissions, user-wide session revocation, lockout, rate limiting, fresh-database initial tenant/admin bootstrap (`InitialTenantBootstrapper` / `--bootstrap-initial-tenant`), fail-closed WPF authentication UX, and PDPL write-time redaction;
- Company settings, Chart of Accounts, Parties, Organizational Dimensions, and fiscal periods (`Open` / `SoftClosed` / `Locked`);
- Manual Journal, Receipt Voucher, and Payment Voucher draft/post/reversal;
- reusable Maker/Checker approval workflow engine, Document Management & Evidence with quarantine malware scanning, and Privacy & Data Governance;
- Integration & Import Platform with constant-time HMAC-SHA256 webhooks and Windows DPAPI secret support;
- Multi-Currency & FX engine with period-end revaluation and realized gain/loss arithmetic;
- Jordan Tax / VAT-GST rules engine and tax document posting/reconciliation;
- Jordan ISTD Supplier Withholding Tax (`WHT`) and Corporate Income Tax (`CIT`) (`ADR-048`, zero hardcoded rates per `ADR-021`, fail-closed `PR-TAX` gate);
- Purchasing & Accounts Payable (supplier profiles, requisitions, purchase orders, goods receipts, supplier documents, settlements, AP aging);
- Sales & Accounts Receivable (customer profiles, quotations, sales orders, customer documents, credit-limit enforcement, receipt/advance allocations, AR aging);
- Jordan National E-Invoicing / JoFotara integration (UBL 2.1 XML, SHA-256 hashing, TLV QR decoding, outbox submission & retry/reconciliation, fail-closed `JO-ISTD-EINV`/`PR-EINV` production activation boundary);
- Cash & Treasury (treasury bank/cash/petty-cash accounts, bank statement import with SHA-256 fingerprint idempotency, bank reconciliation & matching with finalized immutability triggers, treasury transfers, adjustments, and cheque register);
- Inventory & Warehousing (warehouses, stockable/non-stockable items, UoM conversions, FIFO and Weighted Average perpetual valuation policies, goods receipts, sales issues, inter-warehouse transfers, stock adjustments, physical inventory counts with posted immutability triggers, stock ledger, and inventory-to-GL valuation reconciliation);
- Fixed Assets (asset categories, fixed asset register with sub-assets, acquisition/capitalization, Straight-Line and Declining Balance period depreciation runs, disposals/retirements, impairments, transfers, posted immutability triggers, and asset-register-to-GL reconciliation);
- Period & Year-End Closing (period-close runs with checklist evaluation, soft-close and reopen governance, year-end closing entries to Retained Earnings with finalized immutability triggers, append-only fiscal-year opening balance rollover snapshots, and close audit evidence);
- IFRS Accounting Readiness (IFRS-readiness controls implemented for versioned accounting policy governance, report-mapping templates and account-to-statement line mappings, disclosure notes, approved-state immutability triggers, fail-closed `PR-IFRS` compliance-claim boundary, and append-only audit evidence);
- Advanced IFRS Extensions (`ADR-047`: IAS 2 NRV/LCM & IAS 2.33 capped reversal, IAS 16 Revaluation Model with real OCI & IAS 36 capped impairment reversal, IAS 21 overdrawn foreign bank & `GeneralMonetary` FX, IFRS 15 deferred revenue schedules);
- Financial Statements (persisted Statement of Financial Position, Statement of Profit or Loss, Statement of Changes in Equity, and indirect-method Statement of Cash Flows derived strictly from posted/reversed GL lines and approved IFRS report-mapping templates, with comparative periods, line drill-down, immutable published snapshots with SHA-256 lineage and database immutability triggers, deterministic print/PDF output, and strict `PR-IFRS` / `PR-MARKET` compliance-claim boundaries — no blanket statutory or IFRS compliance claim is made);
- Budgeting & Forecasting (fiscal-year budget versions, rolling forecasts, monthly period allocations across accounts and organizational dimensions, budget revisions with Maker/Checker approval workflow and database immutability triggers, live Budget-vs-Actual variance analysis derived strictly from posted/reversed GL lines without mutating accounting history, deterministic print/PDF output, and strict separation between planning data and statutory accounting);
- Payroll & Employee Accounting (employee payroll master records with PDPL PII isolation and non-plaintext audit enforcement, effective-dated statutory rule versions and progressive tax brackets with zero hardcoded rates, fail-closed `PR-PAYROLL` regime activation with `<= 366`-day review validity, 3-step `Draft -> Lines -> Posted` payroll runs gated by centralized Maker/Checker workflow approval and database immutability triggers, balanced double-entry GL posting and governed reversal, deterministic bilingual payslip and payroll register print/PDF output, and strict fail-closed `PR-PAYROLL` / `PR-PRIVACY` / `PR-MARKET` statutory production activation boundaries — no statutory payroll or PDPL compliance claim is made prior to signed professional review);
- Advanced Audit & Compliance (`ERP-017`: tamper-evident SHA-256 audit chain sealing and cryptographic verification, automated compliance control scans and findings remediation lifecycle, compliance attestations tracking external professional review checkpoints, immutable audit evidence packs with SHA-256 manifest verification and database immutability triggers, deterministic bilingual compliance dashboard and evidence-pack print/PDF output, and strict technical-assurance-only non-claim boundaries — all six external `PR-*` professional review checkpoints (`PR-TAX`, `PR-EINV`, `PR-PRIVACY`, `PR-IFRS`, `PR-PAYROLL`, `PR-MARKET`) remain required for legal, statutory, or market compliance sign-off);
- Reporting & Business Intelligence (`ERP-019`: documented and reproducible operational KPI definitions and evaluations derived strictly from posted/reversed GL lines without mutating accounting history, multi-period and organizational-dimension comparative analytics, immutable published management report packs with SHA-256 lineage and database immutability triggers, deterministic bilingual KPI and management-pack print/PDF output, and strict operational-indicator vs. statutory-statement non-claim boundaries — operational management indicators are explicitly distinguished from statutory IFRS financial statements and carry no statutory or IFRS compliance claim);
- Enterprise Operations (`ERP-021`: deployment, upgrade, rollback, and restore rehearsal ledger against exact release-candidate identity, operational SLA policy governance, live runtime health and capacity telemetry, redacted support-diagnostics bundle export with database immutability triggers, and deterministic bilingual operations print/PDF output — completing 23/23 registered ERP capabilities while target-environment operational handoff and external `PR-MARKET` professional review remain explicitly required, and rehearsal evidence does not constitute a production deployment claim);
- durable financial `CommandId` idempotency, `rowversion` concurrency, and ambiguous-response recovery;
- General Journal, General Ledger, Trial Balance, Party/account statements, and zero-difference AR/AP reconciliation;
- deterministic FixedDocument printing, print preview, and off-UI-thread PDF delivery;
- administration, audit viewer, health/readiness, fail-closed maintenance mode, and coordinated SQL + document-storage backup/restore;
- native OpenAPI 3.2 generation and centralized RFC 9457 Problem Details;
- architecture, security, accounting, coverage, targeted mutation, frontend theme discipline, recovery, and governance CI gates.

The authoritative accounting source of truth remains Posted/Reversed Journal history. Desktop clients do not access SQL Server directly.

## Production projects

- LedgerFlow.Domain
- LedgerFlow.Application
- LedgerFlow.Contracts
- LedgerFlow.Infrastructure
- LedgerFlow.Reporting
- LedgerFlow.Api
- LedgerFlow.Desktop

## Supported V1 platform baseline

- Windows 11 x64 Desktop workstations;
- designated Windows office host for the ASP.NET Core 11 Windows Service;
- .NET 11;
- SQL Server 2025 Express x64;
- HTTPS over the office LAN.

A specific Windows Server release is not currently part of the controlled compatibility baseline and must not be represented as supported without an explicit reviewed compatibility change.

## Source authority

Controlled project contracts remain linked through `planning/source-manifest.md` to the Google Drive engineering baseline. The completed initial V1 implementation plan is archived as historical delivery evidence; future feature plans are additive and versioned rather than rewriting the closed delivery record.

## Security

Never commit production credentials, real customer/supplier financial data, database backups, private keys, tokens, confidential documents, or organization-specific source records.

## License

This project is licensed under the [MIT License](LICENSE).

Copyright (c) 2026 Eng. Saeed Almoghrabi / KeeperXTech ([kxbase.com](https://kxbase.com) | support@kxbase.com).
