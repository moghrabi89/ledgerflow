# Sales Source Persistence

## Scope

Migration `20261217072830_AddSalesSourcePersistence` adds eight additive tables in the existing `acct` schema (consuming existing `ledgerflow_app`, `ledgerflow_migration`, and `ledgerflow_readonly` grants without modifying any prior table, column, constraint, or row):

1. `[acct].[CustomerSalesProfile]` — one sales/credit profile per `Customer`/`Both` Party (`Origin`, `DefaultCurrencyCode`, `NetPaymentTermsDays` `0..365`, optional `CreditLimit`, `CreditPolicy`, `RowVersion`).
2. `[acct].[SalesQuotation]` — customer quotation header (`Status` `1..8`, `ValidUntilDate >= QuotationDate`, non-negative totals, optional `ConvertedSalesOrderId`, `RowVersion`).
3. `[acct].[SalesQuotationLine]` — quotation lines (`LineNo >= 1`, `Quantity > 0`, `UnitPrice >= 0`, `LineAmount >= 0`, company-scoped FKs to revenue account and optional tax code).
4. `[acct].[SalesOrder]` — customer sales order header (`Status` `1..8`, optional `SalesQuotationId`, snapshotted `NetPaymentTermsDays`, `CreditLimitSnapshot`, `CreditPolicySnapshot`, `RowVersion`).
5. `[acct].[SalesOrderLine]` — sales order lines (`OrderedQuantity > 0`, `InvoicedQuantity >= 0`, `UnitPrice >= 0`, `LineAmount >= 0`, `RowVersion`).
6. `[acct].[CustomerDocument]` — customer invoice, cash sale, supplementary invoice, credit note, sales return, and debit note header (`DocumentKind` `1..5`, `SettlementMode` `1..2`, `Status` `1..3`, unique `(CompanyId, CustomerPartyId, NormalizedNumber)`, unique `(CompanyId, Fingerprint)`, filtered unique `(CompanyId, JournalEntryId)` and `(CompanyId, ReversalJournalEntryId)`, `RowVersion`).
7. `[acct].[CustomerDocumentLine]` — customer document lines (explicit `IS NOT NULL` order-match CHECK constraints, company-scoped FKs to `SalesOrderLine`, revenue `Account`, and optional `TaxCode`).
8. `[acct].[CustomerSettlementAllocation]` — subledger settlement allocation linking Receipt Vouchers (`"R"`), Credit Notes, Sales Returns, or Customer Advances to posted credit-terms `CustomerDocument` rows (exactly-one-source CHECK, no self-settlement CHECK, release consistency CHECK, `RowVersion`).

## SQL Immutability Guards (ADR-032)

- `[acct].[TR_CustomerDocument_ImmutablePosted]` (`AFTER UPDATE, DELETE`, error `51010`): forbids deleting any non-Draft (`Status <> 1`) customer document and forbids modifying financial/identity payload columns once posted, permitting only governed `Posted (2) -> Reversed (3)` metadata transitions (`Status`, `ReversalJournalEntryId`, `UpdatedByUserId`, `UpdatedAtUtc`, `RowVersion`).
- `[acct].[TR_CustomerDocumentLine_ImmutablePosted]` (`AFTER UPDATE, DELETE`, error `51011`): forbids modifying or deleting lines whose parent `CustomerDocument` has `Status <> 1`.

## Collation, Indexing & Rollback Discipline

- Every foreign key is covered by an explicit key or index (no convention-only unnamed indexes).
- All CHECK constraints reference only non-text or binary-collation (`Latin1_General_100_BIN2`) columns and use explicit `IS NOT NULL` / `IS NULL` guards.
- Controlled rollback to `20261216125454_AddFinancialImmutabilityGuards` drops the two triggers first, then drops only the eight sales tables without truncating or removing retained migrations.
