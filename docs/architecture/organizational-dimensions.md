# Organizational Dimensions

LedgerFlow uses one shared organizational-dimension model for Cost Center, Department, Branch, Project and, where a business case exists, Profit Center.

## Accounting invariant

Dimensions annotate financial truth. They never create, rebalance or replace debit/credit values and they never form a second ledger.

Historical V1 Journal history remains semantically valid when no organizational dimension is present. New dimension requirements therefore apply prospectively through effective-dated policy rather than by reinterpreting old postings.

## Master-data lifecycle

Each dimension definition has:

- a stable dimension type;
- a company-scoped code at persistence time;
- English and optional Arabic display names;
- an effective-from date and optional effective-to date;
- an active/inactive state.

A dimension is assignable only while active and inside its effective window. Deactivation prevents new assignment; it must not destroy historical references.

## Requirement policy

Requirement policy is effective-dated and may target either:

- a specific account; or
- a financial document type.

For the same dimension and transaction context, Required is stricter than Optional and therefore wins when multiple applicable policies overlap. If no active effective policy requires a dimension, the dimension is optional.

Policy records must identify exactly one target scope. An account policy cannot also carry a document type, and a document-type policy cannot also carry an account identifier.

## Assignment model

The shared assignment contract carries nullable references for:

- Cost Center;
- Department;
- Branch;
- Project;
- Profit Center.

A provided identifier must be positive. The application/persistence boundary is responsible for resolving the referenced master record, enforcing company isolation and verifying that the master record is active and effective for the transaction date.

## Persistence model

Persistence uses separate company-scoped master tables for Cost Center, Department, Branch, Project and Profit Center. This deliberately gives each Journal-line reference a typed composite foreign key `(CompanyId, DimensionId)`, so a value from one dimension family cannot satisfy another dimension family and a record from another company cannot be referenced.

Dimension policy is stored separately from dimension master values. Account-targeted policies use a company-scoped composite foreign key to Account; document-targeted policies remain independent of a source-document table so later ERP modules can reuse the same policy boundary.

The migration adds nullable dimension references to Journal history. Existing V1 rows therefore retain their exact debit, credit, Party, account and source-link meaning with all new organizational dimensions absent rather than backfilled or inferred.

## Controlled follow-on work

API and Desktop work expose permission-controlled CRUD, searchable pickers and safe activation/deactivation. Assignment validation will resolve active/effective master records and effective policies before posting. Reporting then consumes the same Journal-line references for grouping while retaining Posted/Reversed Journal history as the financial source of truth.


## Reporting projection

Organizational-dimension reporting is a read model over the existing Posted/Reversed Journal-line source of truth. The reporting layer groups movement by the selected Cost Center, Department, Branch, Project or Profit Center reference and never creates a second balance store.

Historical V1 Journal lines with null dimension references are deliberately grouped as **Unassigned**. No report query backfills, infers or rewrites historical dimensions. Deactivated masters remain resolvable for historical reports; lifecycle state controls new assignment, not historical readability. Period-level dimension-report debit and credit totals must reconcile exactly to the same balanced Journal projection.
