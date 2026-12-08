# ERP Data Model & Migration Strategy

## Purpose

This strategy governs additive schema evolution from the frozen LedgerFlow V1 database into the ERP expansion. The current database remains a development baseline during expansion governance; this document does not authorize a schema mutation by itself.

## Core rules

- avoid big-bang ERP migrations;
- prefer one coherent migration intent per implementation stage;
- migration names describe behavior, never planning-stage labels;
- preserve readable V1 financial history without destructive rewrite;
- money remains decimal, never float/double;
- effective-dated rules use explicit validity boundaries;
- same-company ownership, financial foreign keys and uniqueness constraints are reviewed explicitly;
- ordinary expansion migrations do not use destructive `DROP`/`TRUNCATE` against financial history;
- pre-upgrade backup, forward verification, integrity diagnostics and rollback/restore evidence are mandatory when persistence changes.

## Data ownership

Each business module owns its source facts but not independent financial truth. Journal persistence remains authoritative for financial balances. Cross-module references use stable identifiers/contracts rather than duplicating authoritative rows.

Document binary content is outside financial rows; governed persistence stores metadata, linkage, classification, integrity hash and lifecycle state.

External integration state is explicit and separate from local accounting state. Durable inbox/outbox records may be used where transport recovery requires them.

## Additive compatibility policy

The default migration strategy is expand-before-contract:

1. introduce additive nullable/default-safe structures;
2. deploy code that can safely coexist with the pre-expansion shape where required;
3. backfill deterministically with auditable/verified rules;
4. validate constraints and reconciliation;
5. make stricter constraints only after representative upgrade evidence proves safety;
6. remove obsolete compatibility seams only under a later governed migration with restore evidence.

A new non-null column requires a safe default/backfill strategy. A new uniqueness rule must be tested against representative existing data before enforcement.

## Historical compatibility

Existing V1 Journal, Voucher, Party, Account, Fiscal Period, Audit and CommandExecution history must remain semantically readable. Expansion migrations may add linkage/dimensions but may not silently recalculate or reinterpret posted amounts.

Financial-history correction is an accounting action, not a schema rollback script.

## Migration rehearsal contract

Every persistence-changing stage records:

- predecessor schema/version;
- exact migration identifier(s);
- representative pre-change data assumptions;
- pre-migration COPY_ONLY backup;
- forward migration result;
- EF model-drift/migration consistency result;
- DB integrity diagnostics;
- application read/write compatibility checks;
- affected accounting reconciliations;
- isolated restore/rollback result;
- known limitations and production-environment controls.

## Rollback semantics

Schema rollback and financial-data rollback are different concepts.

- A failed pre-commit deployment can restore the verified pre-migration backup when required.
- Posted financial history created after a successful release is never “rolled back” by deleting/mutating accounting rows; it is corrected through governed accounting mechanisms.
- Contract downgrade is prohibited if the old application cannot safely understand the migrated schema/data.

## Collation and identifiers

ADR-015 remains authoritative. Human-language text and invariant business/security identifiers retain their approved comparison/canonicalization semantics. Collation changes after financial data exists require explicit ADR, migration and recovery evidence.

## Capacity and SQL Server edition

SQL Server 2025 Express remains the controlled SME baseline while measured capacity is within documented limits. Database growth, CPU/memory pressure and migration time are monitored. A Standard-edition migration path must preserve schema, accounting integrity and restore evidence.

## Backward-compatibility classification

Every persistence change is classified:

- **BC-A Additive:** old data remains readable and compatible; preferred.
- **BC-B Coordinated:** safe only with ordered application/schema rollout and explicit compatibility window.
- **BC-C Breaking:** requires ADR, migration/restore plan, client compatibility gate and explicit approval.

No BC-C change may be hidden inside an ordinary feature migration.

## Feature flags and schema

Feature flags never hide unsafe schema incompatibility. A disabled feature may leave additive dormant schema, but migrations must still be safe for the deployed application version. Authorization, accounting integrity, data retention and migration safety cannot be bypassed by a flag.

## Verification

SQL integration, clean migration, prior-release upgrade, model consistency, idempotent deployment SQL where supported, backup/restore and affected financial reconciliation are required whenever the owning implementation changes persistence.
