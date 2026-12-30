# ERP Expansion Requirements & Traceability Baseline

## Status and purpose

This document registers the 23 approved ERP expansion additions as stable, additive requirements before business-feature coding begins.

- Requirement family: `ERP`
- Status: controlled pre-implementation traceability baseline
- Primary execution authority: controlled ERP Expansion Master Plan (LF-18)
- Traceability authority: Requirements Traceability & Definition of Done (LF-15)
- Frozen product baseline: LedgerFlow V1 Accounting Core
- Historical delivery boundary: archived P00–P15 evidence remains immutable history

The `ERP-xxx` identifier is the durable requirement identity. Stage identifiers such as `P26` are planning metadata only and must not determine final code, namespace, API, database-object or permanent product-artifact names.

## Classification vocabulary

Every expansion requirement is classified using only the controlled categories required by the expansion plan:

`ACCOUNTING`, `TAX`, `SECURITY`, `PRIVACY`, `INTEGRATION`, `UX`, `OPERATIONS`, `REPORTING`.

Multiple classifications are permitted where an addition crosses controlled boundaries.

## Dependency classes

| Dependency class | Meaning |
|---|---|
| ENGINEERING_GATE | Must raise the engineering/verification gate before broad feature expansion |
| SHARED_FOUNDATION | Shared platform capability consumed by multiple downstream modules |
| REGULATORY_FOUNDATION | Policy/regulatory foundation requiring authoritative-source and professional-review boundaries |
| WORKFLOW_EVIDENCE_CONTROL | Cross-cutting workflow, approval or supporting-evidence control |
| TRANSACTION_MODULE | Business transaction/subledger module with downstream accounting consequences |
| REGULATED_INTEGRATION | External regulated boundary with local/external state separation |
| CLOSE_REPORTING_PLANNING | Close, statutory/management reporting or planning layer derived from governed accounting truth |
| ASSURANCE_CONTROL | Cross-module audit/compliance control over implemented capabilities |
| ENTERPRISE_OPERATIONS | Deployment, upgrade, recovery, capacity and supportability controls |

## Ownership rule

The source plan does not assign individual people. Therefore “Functional owner” below identifies the accountable bounded module/capability. Human assignees may be added later without changing the stable requirement ID or acceptance statement.

## Source-authority keys

| Key | Authority |
|---|---|
| LF-02 | Accounting Core Blueprint |
| LF-03 | Database ERD & Schema |
| LF-04 | Application Architecture & Modules |
| LF-05 | API Contracts & Accounting Workflows |
| LF-08 | UI/UX & Print Design System |
| LF-09 | Test Strategy & Acceptance Master Plan |
| LF-10 | Security Threat Model & ASVS Matrix |
| LF-11 | Operations, Deployment, Backup & Recovery Runbook |
| LF-12 | Local Development Environment & Toolchain |
| LF-13 | Architecture Decisions & Governance |
| LF-14 | GitHub CI/CD & Quality Gates |
| LF-15 | Requirements Traceability & Definition of Done |
| LF-16 | Compliance Assurance & Professional Review |
| LF-17 | Data Collation & Text Semantics Decision |
| LF-18 | Market-Ready ERP Expansion Master Plan |
| JOR-ISTD | Current official Jordan Income and Sales Tax Department tax/e-invoicing authority referenced by LF-18; current-state verification is mandatory before implementation/release claims |
| JOR-PDPL | Current official Jordan personal-data-protection authority referenced by LF-18; current-state verification is mandatory before implementation/release claims |
| IFRS | Current IFRS Foundation standards/jurisdiction authority referenced by LF-18; professional accounting review remains required for claims |

## Registered expansion requirements

| ID | Addition | Classification | Dependency class | Functional owner | Primary stage | Main prerequisites | Acceptance statement | Source authorities | Status |
|---|---|---|---|---|---|---|---|---|---|
| ERP-001 | Purchasing & AP | ACCOUNTING | TRANSACTION_MODULE | Purchasing & AP | P26 | P18–P25 applicable foundations | AP aging and supplier subledger reconcile exactly to GL. | LF-18; LF-02; LF-03; LF-04; LF-05; LF-09; LF-15; LF-16 | IMPLEMENTED — P26 |
| ERP-002 | Sales & AR | ACCOUNTING | TRANSACTION_MODULE | Sales & AR | P27 | P18–P25 applicable foundations | Customer balances, AR aging and GL control accounts reconcile exactly. | LF-18; LF-02; LF-03; LF-04; LF-05; LF-09; LF-15; LF-16 | IMPLEMENTED — P27 |
| ERP-003 | Jordan Tax / VAT-GST Engine | TAX | REGULATORY_FOUNDATION | Jordan Tax Rules Engine | P25 | P16–P18/P17 | Tax subledger/report totals reconcile to posted GL tax-control accounts. | LF-18; LF-02; LF-03; LF-05; LF-09; LF-15; LF-16; JOR-ISTD | IMPLEMENTED — P25 |
| ERP-004 | JoFotara | TAX / INTEGRATION | REGULATED_INTEGRATION | JoFotara Integration Adapter | P28 | P23, P25, P27, P20 | Every locally eligible e-invoice has a provable external state and no retry can produce duplicate local financial effect. | LF-18; LF-04; LF-05; LF-09; LF-10; LF-15; LF-16; JOR-ISTD | IMPLEMENTED — P28 (production activation fail-closed pending JO-ISTD-EINV & PR-EINV) |
| ERP-005 | Financial Statements | REPORTING / ACCOUNTING | CLOSE_REPORTING_PLANNING | Financial Statements | P34 | P29, P32, P33 | Statements reconcile to Trial Balance and approved mappings with zero unexplained difference. | LF-18; LF-02; LF-05; LF-08; LF-09; LF-15; LF-16; IFRS | IMPLEMENTED — P34 |
| ERP-006 | Period / Year-End Closing | ACCOUNTING / OPERATIONS | CLOSE_REPORTING_PLANNING | Period Close | P32 | P28–P31 | Close is reproducible and all configured reconciliations pass. | LF-18; LF-02; LF-03; LF-05; LF-09; LF-15 | IMPLEMENTED — P32 |
| ERP-007 | Cash & Treasury | ACCOUNTING | TRANSACTION_MODULE | Cash & Treasury | P29 | P23, P24, P26, P27 | Bank-book balance and reconciliation statement are reproducible from evidence. | LF-18; LF-02; LF-03; LF-05; LF-09; LF-11; LF-15 | IMPLEMENTED — P29 |
| ERP-008 | Inventory & Warehousing | ACCOUNTING | TRANSACTION_MODULE | Inventory & Warehousing | P30 | P18, P24–P27 | Inventory valuation and inventory-control GL accounts reconcile. | LF-18; LF-02; LF-03; LF-04; LF-05; LF-09; LF-15 | IMPLEMENTED — P30 |
| ERP-009 | Fixed Assets | ACCOUNTING | TRANSACTION_MODULE | Fixed Assets | P31 | P18, P20, P24–P26 | Asset register cost, accumulated depreciation and net book value reconcile to GL. | LF-18; LF-02; LF-03; LF-04; LF-05; LF-09; LF-15; LF-16 | IMPLEMENTED — P31 |
| ERP-010 | Multi-Currency & FX | ACCOUNTING | SHARED_FOUNDATION | Multi-Currency & FX | P24 | P16–P18/P17 | FX balances reconcile to GL and repeated revaluation cannot duplicate financial effect. | LF-18; LF-02; LF-03; LF-05; LF-09; LF-15 | IMPLEMENTED — P24 |
| ERP-011 | Cost Centers / Projects / Branches | ACCOUNTING / REPORTING | SHARED_FOUNDATION | Organizational Dimensions & Master Data | P18 | P16/P17 | Dimensions can be attached end-to-end without changing historical V1 financial meaning. | LF-18; LF-02; LF-03; LF-04; LF-05; LF-09; LF-15 | IMPLEMENTED — P18 |
| ERP-012 | Budgeting & Forecasting | REPORTING / ACCOUNTING | CLOSE_REPORTING_PLANNING | Budgeting & Forecasting | P35 | P18, P19, P34 | Budgets are independently governed and reconcile to the same account/dimension taxonomy used by actuals. | LF-18; LF-02; LF-05; LF-09; LF-15 | IMPLEMENTED — P35 |
| ERP-013 | Maker/Checker Workflow | SECURITY / OPERATIONS | WORKFLOW_EVIDENCE_CONTROL | Workflow Engine | P19 | P17/P18 | Workflow is reusable and policy-driven, not copied into each business module. | LF-18; LF-04; LF-05; LF-09; LF-10; LF-13; LF-15 | IMPLEMENTED — P19 |
| ERP-014 | Document Management | OPERATIONS / SECURITY | WORKFLOW_EVIDENCE_CONTROL | Document Management & Evidence | P20 | P19/P21 | An auditor can navigate from a transaction to its supporting evidence with verifiable integrity. | LF-18; LF-03; LF-04; LF-05; LF-09; LF-10; LF-15; LF-16 | IMPLEMENTED — P20 |
| ERP-015 | IFRS Accounting Readiness | ACCOUNTING / REPORTING | REGULATORY_FOUNDATION | IFRS Accounting Readiness | P33 | P24/P31/P32 | Accounting policies are explicit, versioned, reviewable and linked to report mappings. | LF-18; LF-02; LF-05; LF-09; LF-15; LF-16; IFRS | IMPLEMENTED — P33 |
| ERP-016 | Payroll & Employee Accounting | ACCOUNTING / TAX / PRIVACY | TRANSACTION_MODULE | Payroll & Employee Accounting | P36 | P19–P21, P24/P25 | Payroll register, liabilities and GL reconcile; current statutory configuration has documented professional validation before production. | LF-18; LF-02; LF-03; LF-05; LF-09; LF-10; LF-15; LF-16; JOR-ISTD; JOR-PDPL | IMPLEMENTED — P36 (technical implementation complete; statutory production activation fail-closed pending signed PR-PAYROLL & PR-PRIVACY professional review) |
| ERP-017 | Advanced Audit & Compliance | SECURITY / OPERATIONS | ASSURANCE_CONTROL | Audit & Compliance | P37 | All material transaction modules | Every release-blocking controlled action has attributable evidence and no critical audit gap remains. | LF-18; LF-09; LF-10; LF-13; LF-15; LF-16 | IMPLEMENTED — P37 (technical assurance and compliance controls complete; external PR-* professional review checkpoints remain required for legal/market sign-off) |
| ERP-018 | Privacy & Data Governance | PRIVACY | REGULATORY_FOUNDATION | Privacy & Data Governance | P21 | P16/P17 | Privacy controls are enforceable, auditable and deployment-configurable. | LF-18; LF-10; LF-15; LF-16; JOR-PDPL | IMPLEMENTED — P21 |
| ERP-019 | Reporting & BI | REPORTING | CLOSE_REPORTING_PLANNING | Reporting & BI | P38 | P34–P37 | KPI definitions are documented, reproducible and distinguish operational indicators from statutory statements. | LF-18; LF-02; LF-05; LF-08; LF-09; LF-15 | IMPLEMENTED — P38 (operational KPIs, multi-period/dimensional analytics, and management packs complete; explicitly distinguished from statutory IFRS statements) |
| ERP-020 | Quality Engineering & Global Gates | OPERATIONS | ENGINEERING_GATE | Quality Engineering | P17 | P16 | Quality gates are enforced in CI before major ERP feature coding proceeds. | LF-18; LF-09; LF-10; LF-14; LF-15 | IMPLEMENTED — P17 CLOSED |
| ERP-021 | Enterprise Operations | OPERATIONS | ENTERPRISE_OPERATIONS | Enterprise Operations | P39 | P17/P23/P38 | Deployment, upgrade, rollback and restore are rehearsed against the exact release candidate. | LF-18; LF-11; LF-12; LF-14; LF-15 | IMPLEMENTED — P39 (rehearsal ledger, SLA policies, live health/capacity, and redacted diagnostics complete; target-environment handoff and PR-MARKET remain required) |
| ERP-022 | Integration Platform | INTEGRATION | SHARED_FOUNDATION | Integration Platform | P23 | P17/P21 | External integrations can fail without corrupting local accounting state. | LF-18; LF-04; LF-05; LF-09; LF-10; LF-15 | IMPLEMENTED — P23 |
| ERP-023 | Arabic/English Jordan UX | UX | SHARED_FOUNDATION | Bilingual UX Foundation | P22 | P18/P21 | All later module screens inherit the bilingual design system rather than building localization separately. | LF-18; LF-08; LF-09; LF-15; LF-17 | IMPLEMENTED — P22 |

## Bidirectional traceability rule

The matrix is intentionally bidirectional:

- addition number and title resolve to one stable `ERP-xxx` requirement;
- each `ERP-xxx` requirement resolves to one functional owner and one primary implementation stage;
- each owner stage retains the prerequisite graph from LF-18;
- each acceptance statement is the owner-stage closure statement from LF-18;
- every requirement carries its source-authority set;
- implementation, test IDs, migration evidence, code locations and exact-SHA release evidence are added when the owning stage executes.

No requirement may be marked Implemented merely because a screen, endpoint or class exists. The applicable domain rules, accounting effects, persistence, API, desktop workflow, security, audit, documentation, tests, migration/recovery behavior and closure evidence must reconcile.

## Coverage reconciliation

- Approved additions expected: 23
- Stable requirement IDs registered: 23
- Addition numbers covered: 1–23
- Orphan additions: 0
- Duplicate stable IDs: 0
- Business-feature implementation in this registration batch: none

This registration does not close the parent ERP expansion-governance stage and does not authorize bypassing later architecture, regulatory, migration, professional-review or exact-SHA CI gates.
