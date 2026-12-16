# Organizational dimensions annotate journal truth through typed company-scoped masters and effective-dated policies

- **ID:** ADR-029
- **Status:** Accepted

## Context

Enterprise reporting requires slicing posted financial movement across organizational structures (Branch, Cost Center, Department, Profit Center, and Project) without violating the single-source-of-truth ledger invariant (ADR-005) or reinterpreting historical V1 postings.

Using a single untyped key-value dimension table or duplicating balances into a separate analytical ledger would weaken referential integrity, allow cross-family or cross-company references, and risk reporting drift against posted `JournalEntryLine` rows.

## Decision

### Separate typed master tables

Persistence stores each organizational dimension family in its own company-scoped table under `[acct]`:

- `[acct].[Branch]`
- `[acct].[CostCenter]`
- `[acct].[Department]`
- `[acct].[ProfitCenter]`
- `[acct].[Project]`

Each master table carries a company-unique `Code` (`Latin1_General_100_BIN2`), English and optional Arabic names, an effective window (`EffectiveFrom` / `EffectiveTo`), an `IsActive` flag, and a `RowVersion`.

`[acct].[JournalEntryLine]` carries five nullable dimension columns (`BranchId`, `CostCenterId`, `DepartmentId`, `ProfitCenterId`, `ProjectId`), each constrained by a composite foreign key `(CompanyId, <Dimension>Id)` to its corresponding master table. A value from one dimension family can never satisfy another family, and cross-company references are rejected at the database boundary.

### Effective-dated requirement policy

`[acct].[DimensionPolicy]` governs whether a dimension is `Optional` or `Required` for a specific `AccountId` or `DocumentType` within an effective date range. Check constraints enforce mutually exclusive target scope (account-targeted or document-targeted, never both). When multiple active policies overlap for the same transaction context, `Required` is stricter and wins over `Optional`.

### Historical preservation and reporting

- Deactivating a dimension master blocks new assignments while keeping historical references readable.
- Historical V1 `JournalEntryLine` rows with null dimension columns are never backfilled or inferred; dimension reports group them explicitly as **Unassigned**.
- Dimension reporting queries Posted/Reversed `JournalEntryLine` rows directly and reconciles exactly to the balanced trial balance projection.

## Consequences

- Referential and company-isolation integrity for all five dimension families is enforced in SQL Server as well as the application layer.
- New dimension requirements apply prospectively without mutating historical accounting truth.
- Adding a sixth dimension family in the future requires an explicit additive migration rather than an untyped schema-less attribute.
