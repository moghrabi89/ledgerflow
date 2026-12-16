# Database

Database implementation follows the controlled SQL Server/EF Core contract: same-company ownership, explicit constraints, rowversion concurrency, append-only audit evidence, server-side numbering foundations, no destructive mutation of Posted history, and production-equivalent bilingual collation testing.

The implemented schema, migration, role, diagnostic and verification contract is documented in [Database and Persistence Foundation](persistence-foundation.md).

ERP expansion persistence is governed by [ERP Data Model & Migration Strategy](erp-data-model-migration-strategy.md), including additive compatibility classes, representative upgrade rehearsal and financial-history rollback boundaries.


Multi-currency storage is documented in [Multi-currency persistence foundation](currency-persistence.md). It preserves the existing Journal debit/credit truth while adding company-scoped currency masters, rate provenance and Journal-line FX evidence.


Period-end FX revaluation persistence and its one-active-effect/reversal/idempotency boundaries are documented in [FX revaluation lifecycle](fx-revaluation-lifecycle.md).


Tax code, effective-dated rate version and Journal-line tax evidence storage is documented in [Tax rules persistence](tax-rules-persistence.md).


Purchasing source state (supplier purchasing terms, requisitions, purchase orders, goods receipts and supplier documents with duplicate-invoice control) is documented in [Purchasing source persistence](purchasing-source-persistence.md).
