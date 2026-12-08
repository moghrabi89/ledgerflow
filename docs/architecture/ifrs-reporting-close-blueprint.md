# IFRS Reporting & Close Blueprint

## Purpose

This blueprint governs `ERP-006`, `ERP-015` and `ERP-005`: controlled close, IFRS accounting readiness and financial statements. It supports professional reporting; it does not replace professional accounting judgment or create an “IFRS certified” product claim.

## Current authority state

The IFRS Foundation's Required 2026 material is the authoritative standard-set baseline for requirements effective at 2026-01-01. The IFRS Foundation Jordan jurisdiction profile is useful context but states a 2016 last-update date and therefore cannot by itself establish current Jordan regulatory obligations.

The Jordan Securities Commission reported in July 2026 that IFRS 18 becomes mandatory for annual periods beginning on or after **2027-01-01** for its supervised context and required supervised companies to prepare readiness plans. Therefore the IFRS/Jordan authority registry is scheduled for refresh before 2027-01-01 and before any reporting production activation.

## Accounting-policy registry

IFRS-sensitive behavior uses a versioned accounting-policy registry containing:

- policy identity and scope;
- applicable entity/reporting profile;
- source/standard reference;
- version/effective date;
- approved accounting treatment;
- mapping/report impact;
- reviewer/professional evidence reference;
- change/audit history.

Policy changes never silently rewrite posted history.

## Close engine

Close is a controlled process, not a single status toggle. It supports:

- month-end/year-end checklist;
- subsystem reconciliation gates;
- adjusting/closing entries through the central posting boundary;
- soft/hard close semantics where defined;
- opening-balance generation only through a reviewed accounting design;
- reopen/exception authorization and audit;
- evidence that closed periods reject unauthorized posting.

Close is blocked by unexplained Trial Balance, AR/AP, tax, bank, inventory, asset, payroll or other configured control differences.

## Financial statement architecture

Statements derive from posted Journal truth plus approved, versioned mappings. The suite may include Statement of Financial Position, Profit or Loss, Changes in Equity, Cash Flows, comparative periods and supporting schedules/notes data where in scope.

Every material displayed balance must support lineage/drill-down to the approved mapping and underlying posted accounting evidence.

BI/read models may optimize queries but never become a competing financial truth.

## IFRS 18 readiness seam

Before reporting periods beginning 2027-01-01 where IFRS 18 is applicable, the reporting architecture must support a professional readiness assessment covering presentation/disclosure structure, management-defined performance measures where relevant, mapping changes, comparative impact and transition requirements.

No automatic assumption is made that every Jordan entity has identical IFRS obligations; legal form, sector and regulator matter.

## Acceptance evidence

- policy version/effective-date tests;
- close checklist/reconciliation gates;
- period lock/reopen authorization/audit;
- statement-to-Trial-Balance zero-difference reconciliation;
- mapping version lineage;
- comparative-period behavior;
- cash-flow and statement drill-down where implemented;
- regression snapshots for approved templates where useful;
- professional accounting review of IFRS-sensitive mappings/policies;
- current authority refresh before release.

## Claim policy

Engineering closure may state “IFRS-readiness controls implemented” only when that exact technical scope is evidenced. “IFRS compliant/certified” or jurisdiction-wide compliance claims require specific qualified professional and regulatory basis.
