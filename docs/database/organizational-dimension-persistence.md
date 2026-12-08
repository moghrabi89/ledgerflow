# Organizational Dimension Persistence

LedgerFlow persists organizational dimensions as typed company-scoped master data while keeping the Posted/Reversed Journal as the financial source of truth.

## Tables

The accounting schema contains separate master tables for:

- CostCenter
- Department
- Branch
- Project
- ProfitCenter

Each master has a company-scoped unique code, bilingual names, effective dates, active state, audit attribution fields and rowversion concurrency.

DimensionPolicy stores effective-dated Required/Optional rules. A policy targets exactly one Account or one financial document type. Account policies use the same `(CompanyId, Id)` isolation pattern as the rest of the accounting model.

## Journal compatibility

JournalEntryLine contains nullable references for all five dimensions. Every reference uses a composite foreign key with CompanyId to the matching typed master table.

The migration intentionally does not backfill existing V1 Journal lines. Historical rows therefore remain readable with NULL organizational dimensions and unchanged debit, credit, account, Party, source-document and posting semantics.

## Migration and rollback

The additive migration is `20261208133015_AddOrganizationalDimensions`.

Forward migration:

- adds five nullable JournalEntryLine columns;
- creates the five dimension master tables and DimensionPolicy;
- creates company-scoped uniqueness and effective-date constraints;
- creates typed company-scoped foreign keys.

Controlled rollback removes only the new dimension tables, indexes, foreign keys and nullable Journal-line columns. Existing V1 tables are not dropped. SQL integration tests verify legacy Journal readback before and after upgrade, rollback and re-apply.

No NuGet dependency changes are required by this persistence extension.
