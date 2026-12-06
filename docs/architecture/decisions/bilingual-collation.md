# Use explicit bilingual Arabic/English comparison semantics.

- **ID:** ADR-015
- **Status:** Accepted / CI-gated

## Context

Unicode storage alone does not define sorting, equality, case handling or diacritic handling. LedgerFlow stores Arabic and English human-language data while also storing invariant accounting and security identifiers that must not inherit linguistic comparison behavior accidentally.

## Decision

LedgerFlow uses two explicit SQL Server 2025 comparison classes:

- database and human-language text: `Arabic_100_CI_AS_SC_UTF8`;
- invariant business/security codes: `Latin1_General_100_BIN2` on the relevant identifier columns.

Human-language comparison is case-insensitive and accent/diacritic-sensitive. Arabic/English Unicode data remains `nvarchar`; the selected database collation supplies the comparison/sort semantics and is created explicitly by the first production-grade migration rather than inherited from the SQL Server instance default.

Invariant identifiers use deterministic binary comparison. The canonical application form for AccountCode/PartyCode-style identifiers is trimmed uppercase ASCII using the module's allowed character/length rules. Persistence stores the canonical value supplied by the application and does not silently rewrite it. Application/domain validation of those module-specific formats is introduced with the corresponding master-data workflows; the persistence layer already provides deterministic uniqueness semantics.

## Evidence

The candidate names were discovered from `sys.fn_helpcollations()` and exercised on SQL Server 2025 Express build `17.0.5065.9`. Validation covered:

- Arabic and English ordering;
- human-text case insensitivity;
- Arabic/Latin accent sensitivity;
- binary code case distinction;
- prefix and contains search behavior;
- Arabic, English and mixed-language round trips;
- migration-created database collation;
- deterministic unique-index behavior for company-scoped codes.

The migration identifier establishing the database baseline is `20261206102910_InitialLedgerSchema`. The required `persistence-sql` CI gate repeats the production-equivalent checks on every persistence change.

## Consequences

- Collation changes after financial data exists require a reviewed migration and compatibility/recovery evidence.
- No developer or deployment may substitute a workstation/server default collation silently.
- Search/report code must preserve the same comparison semantics unless a governed ADR supersedes this decision.
