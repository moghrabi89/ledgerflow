# Purchasing source persistence

Migration `20261216090000_AddPurchasingSourcePersistence` stores purchasing source state (ADR-027). It is additive: no existing table, column, constraint or row is changed, and no Journal is created by these tables. Accounting effects remain the responsibility of the central financial posting boundary (ADR-020).

All tables live in `acct`, are company-scoped and carry a `(CompanyId, Id)` alternate key so that every reference is enforced within one company by composite foreign keys.

## Tables

| Table | Purpose | Key integrity rules |
|---|---|---|
| `SupplierPurchasingProfile` | purchasing terms of a `Supplier`/`Both` Party | one profile per Party; origin 1–2; matching mode 1–3; net terms 0–365; credit limit null or ≥ 0; tolerances 0–100 (`decimal(7,4)`); default currency is a company currency |
| `PurchaseRequisition` | requisition header | number unique per company (binary collation); status 1–6 |
| `PurchaseRequisitionLine` | requested items | line number unique per requisition and > 0; quantity > 0 (`decimal(19,4)`); estimated price null or ≥ 0 (`decimal(19,6)`) |
| `PurchaseOrder` | order header | number unique per company; supplier Party and currency within the company; optional source requisition; status 1–8; matching mode two-way or three-way only; expected date not before order date; tolerance snapshot taken from the supplier terms |
| `PurchaseOrderLine` | ordered items | line number unique per order; quantity > 0; unit price ≥ 0; received and invoiced quantities ≥ 0; optional input tax code |
| `GoodsReceipt` | receipt header | number unique per company; belongs to one order |
| `GoodsReceiptLine` | received quantities | quantity > 0; the receipt and the order line must belong to the same order (composite keys on `PurchaseOrderId`); one line per order line per receipt |
| `SupplierDocument` | supplier invoice, supplementary invoice or credit note | kind 1–3; settlement credit/cash; a credit note is never cash-settled; invoices have no original, adjustments must reference the original document; due date not before invoice date; gross amount > 0 (`decimal(19,6)`); `SettlementAccountId` names the payable control account (credit) or the cash/bank account (cash) the posting credits; `Draft` has no Journal and `Posted`/`Reversed` must reference one Journal (unique when present) |
| `SupplierSettlementAllocation` | links a payment voucher or credit note to an open invoice | source kind 1 (payment, voucher required) or 2 (credit note, credit document required), exactly one source; amount > 0; status active/released with release user and date only when released, not before the allocation date; a document cannot settle itself |
| `SupplierDocumentLine` | document lines | line number unique per document; amount > 0; an order-matched line carries quantity > 0 and unit price ≥ 0, an unmatched line carries neither; tax code required |

## Duplicate supplier invoice control

The database backs the domain identity rules with two unique indexes on `SupplierDocument`:

- `(CompanyId, SupplierPartyId, NormalizedNumber)` — the same supplier cannot reuse a normalized invoice number;
- `(CompanyId, Fingerprint)` — an exact replay (same company, supplier, number, date, currency and gross amount) cannot be stored twice.

## Collation

Business numbers, normalized invoice numbers, fingerprints and currency codes use `Latin1_General_100_BIN2`. Check constraints reference only binary-collation or non-text columns, so `DBCC CHECKCONSTRAINTS WITH ALL_CONSTRAINTS` cannot hit a collation conflict. Free-text descriptions keep the database collation and are validated at the application boundary.

## Rollback

The controlled rollback to `20261215180000_AddTaxComplianceControls` drops only the ten purchasing tables. CI generates the rollback script and rejects any foreign table drop, any truncation and any removal of the retained tax-compliance migration. A SQL Server integration test applies, rolls back and re-applies the migration over a database with existing Party data and verifies that prior data and the tax-compliance tables are untouched.
