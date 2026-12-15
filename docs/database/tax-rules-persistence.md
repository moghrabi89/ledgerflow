# Tax rules persistence

## Purpose

The effective-dated tax rules engine (ADR-026) stores its configuration and per-line tax evidence without redefining the posted Journal as financial truth. `JournalEntryLine.Debit` and `JournalEntryLine.Credit` remain the base-currency accounting amounts; tax facts are additive evidence.

## Persistence model

### `acct.TaxCode`

Company-scoped tax code master: canonical code (1–20 uppercase ASCII letters, digits, hyphens or underscores, binary collation), English name (required) and Arabic name, direction (`1` Output, `2` Input), treatment (`1` Standard, `2` ZeroRated, `3` Exempt, `4` OutOfScope, `5` Special), supply location (`1` Domestic, `2` Import, `3` Export), active state and rowversion. Codes are unique per company. Name content is validated by the application boundary rather than by a check constraint, because SQL Server integrity verification (`DBCC CHECKCONSTRAINTS`) cannot evaluate one table's constraints across mixed binary and Arabic collations.

### `acct.TaxRateVersion`

Effective-dated rate versions owned by one tax code of the same company: positive version number unique per tax code, inclusive effective-from/to dates (`EffectiveTo` may be open), `decimal(7,4)` rate and recoverable percentages between 0 and 100, lifecycle status (`1` Draft, `2` Active, `3` Withdrawn), mandatory source/provenance with optional reference, and rowversion.

The database enforces identity, ranges, interval direction and tax-code ownership. Active-interval non-overlap, version ordering and treatment/rate consistency are enforced by the shared domain rules before configuration is stored, because they depend on the full history of a tax code.

### `acct.JournalLineTaxFact`

Optional tax evidence for one Journal line: tax code, the exact rate version applied, adjustment kind (`1` Original, `2` Credit, `3` Debit), pricing basis (`1` Exclusive, `2` Inclusive), tax point date, rate date, currency, and `decimal(19,6)` net, tax, recoverable and non-recoverable amounts.

- At most one tax fact exists per Journal line.
- The rate version must belong to the same company **and** the same tax code (composite foreign key).
- The rate date may not follow the tax point date; a credit or debit adjustment therefore keeps the original rate date.
- `RecoverableTaxAmount + NonRecoverableTaxAmount = TaxAmount` is a database constraint.
- Amounts are stored unsigned; the adjustment kind carries the sign, matching the domain calculation contract.

### Tax posting account and document type

Migration `20261215120000_AddTaxDocumentPosting` adds the optional company-scoped `TaxCode.TaxAccountId` foreign key to `acct.Account` (the GL tax account a tax code posts to) and widens the JournalEntry, DocumentSequence and DimensionPolicy document-type constraints to include `TaxDocument` (7). Rolling it back removes the column, its index and foreign key and restores the previous type ranges; the rollback cannot succeed while posted tax documents exist, which is intentional because removing the type would orphan posted financial history.

### Tax compliance controls

Migration `20261215180000_AddTaxComplianceControls` adds:

- `acct.TaxPeriod`: company-scoped tax period with inclusive start/end dates (unique start per company), status (`1` Open, `2` Closed, `3` Filed), creator, the last status change (user, time and reason recorded together or not at all) and rowversion. Non-overlap and the 366-day bound are enforced by the shared domain rules under a serializable range lock.
- `acct.TaxRegimeActivation`: at most one per company, holding the active flag, tax authority reference, authority verification date, professional review reference and review validity date. The database rejects blank references and a validity window that is inverted or longer than 366 days.
- `JournalLineTaxFact.ReversalOfTaxFactId`: an optional same-company self reference that links a reversal fact to the original fact it reverses. A filtered unique index allows each original fact to be reversed at most once.

Rolling it back drops the two new tables and the reversal link. CI generates the rollback script and rejects it if it drops any other table or removes the retained tax-document migration.

## Migration and rollback

Migration `20261215090000_AddTaxRulesPersistence` is additive: it creates the three tables and changes no existing column, constraint or posted row. It fabricates no historical tax facts.

Rollback to `20261211210000_AddFxRevaluationLifecycle` drops only the three tax tables in dependency order. CI generates the rollback script and rejects it if it drops any other table or removes the retained FX-revaluation migration. SQL Server integration tests apply, roll back and re-apply the migration against a database holding a legacy Journal and verify the Journal amounts and prior currency/FX schema are unchanged.

## Not in this persistence boundary

Tax administration surfaces (API, Desktop) and the tax-subledger-to-GL reconciliation gate are owned by later tax-engine work and reuse the central financial posting boundary.
