# Database

Database implementation follows the controlled SQL Server/EF Core contract: same-company ownership, explicit constraints, rowversion concurrency, append-only audit evidence, server-side numbering foundations, no destructive mutation of Posted history, and production-equivalent bilingual collation testing.

The implemented schema, migration, role, diagnostic and verification contract is documented in [Database and Persistence Foundation](persistence-foundation.md).

ERP expansion persistence is governed by [ERP Data Model & Migration Strategy](erp-data-model-migration-strategy.md), including additive compatibility classes, representative upgrade rehearsal and financial-history rollback boundaries.
