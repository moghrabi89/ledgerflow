# Purchasing and Payables API

## Purpose

The purchasing surface exposes the governed purchasing and accounts-payable services over HTTP: supplier purchasing terms, purchase requisitions, purchase orders with maker/checker approval, goods receipts, supplier documents (invoice, supplementary invoice and credit note) with governed posting and reversal, settlement allocations and the payables aging report. Supplier document posting and reversal go through the shared tax document posting boundary; the API never writes the ledger directly and there is no second ledger.

## Authorization

Dedicated permissions are used instead of broad `Journal.Post`, `Payment.Post` or `Reports.View`. Every route requires an authenticated user; a missing permission returns `403`.

| Permission | Routes |
| --- | --- |
| `Purchasing.View` | all `GET` reads of profiles, requisitions, orders and supplier documents |
| `Purchasing.Profiles.Manage` | `PUT /suppliers/{partyId}/profile` |
| `Purchasing.Requisitions.Manage` | create, submit, return-to-draft and cancel a requisition |
| `Purchasing.Requisitions.Approve` | approve and reject a requisition |
| `Purchasing.Orders.Manage` | create, submit, return-to-draft, issue, cancel and close an order |
| `Purchasing.Orders.Approve` | approve an order |
| `Purchasing.Receipts.Record` | record a goods receipt |
| `Purchasing.SupplierDocuments.Manage` | create a supplier document draft |
| `Purchasing.SupplierDocuments.Post` | post a supplier document |
| `Purchasing.SupplierDocuments.Reverse` | reverse a posted supplier document |
| `Purchasing.Settlements.Manage` | allocate and release settlement allocations |
| `Purchasing.Payables.View` | payables aging report |

## Routes

```text
GET  /api/v1/purchasing/suppliers/{partyId}/profile
PUT  /api/v1/purchasing/suppliers/{partyId}/profile

POST /api/v1/purchasing/requisitions
GET  /api/v1/purchasing/requisitions/{requisitionId}
POST /api/v1/purchasing/requisitions/{requisitionId}/{submit|approve|reject|return-to-draft|cancel}

POST /api/v1/purchasing/orders
GET  /api/v1/purchasing/orders/{orderId}
POST /api/v1/purchasing/orders/{orderId}/{submit|approve|return-to-draft|issue|cancel|close}
POST /api/v1/purchasing/orders/{orderId}/receipts

POST /api/v1/purchasing/supplier-documents
GET  /api/v1/purchasing/supplier-documents/{documentId}
POST /api/v1/purchasing/supplier-documents/{documentId}/post
POST /api/v1/purchasing/supplier-documents/{documentId}/reverse

POST /api/v1/purchasing/settlements/allocations
POST /api/v1/purchasing/settlements/allocations/{allocationId}/release
GET  /api/v1/purchasing/payables/aging?asOfDate=YYYY-MM-DD[&supplierPartyId=N]
```

Writes are financial writes and are refused while the system is in maintenance mode.

## Conventions

- Enumerations (`Origin`, `DefaultMatchingMode`, `Kind`, `Settlement`, `PricingBasis`, `SourceKind`) are accepted only as names, case-insensitively; numeric values are rejected with `400 VALIDATION_FAILED`. Responses return names.
- Optimistic concurrency uses the Base64 8-byte `RowVersion`. Lifecycle actions, receipts (`OrderRowVersion`), supplier document posting/reversal and allocation release require the current token; a stale token returns `409 CONCURRENCY_CONFLICT`. A malformed token returns `400 VALIDATION_FAILED`. The supplier profile is created with a null `RowVersion` and updated with the current one.
- Create routes return `201` with a `Location` header where a read route exists. A receipt and an allocation return `201` with the created resource.
- Supplier document posting and reversal are idempotent by `CommandId`; a reused `CommandId` with different material returns `409`.
- Segregation of duties: the user who created a purchase order cannot approve it (`409 PURCHASING_SEGREGATION_OF_DUTIES`). When the `purchase-order-approve` or `supplier-document-post` workflow policy is active, the matching maker/checker approval is required (`409 PURCHASE_ORDER_APPROVAL_REQUIRED` / `409 MAKER_CHECKER_APPROVAL_REQUIRED`).

## Fail-closed results

| Condition | Status | `code` |
| --- | --- | --- |
| Validation failure, unknown enum name, malformed rowversion | 400 | `VALIDATION_FAILED` and the domain-specific code |
| Resource not found in the company | 404 | `RESOURCE_NOT_FOUND` |
| Duplicate requisition/order number | 409 | `PURCHASING_DUPLICATE_NUMBER` |
| Duplicate supplier invoice for the supplier | 409 | `SUPPLIER_INVOICE_DUPLICATE` / `SUPPLIER_INVOICE_EXACT_REPLAY` |
| Stale rowversion | 409 | `CONCURRENCY_CONFLICT` |
| Forbidden lifecycle transition or approval missing | 409 | `LIFECYCLE_CONFLICT` and the specific code |
| Allocation exceeds open amounts or targets an invalid document | 409 | `SUPPLIER_SETTLEMENT_ALLOCATION_REJECTED` |
| Accounting or tax period locked | 423 | `PERIOD_LOCKED` / `TAX_PERIOD_NOT_OPEN` |

Problem responses follow RFC 9457 with `code`, `traceId` and, where applicable, `errors`.

## Payables aging

`GET /api/v1/purchasing/payables/aging` returns the open supplier documents by bucket (`NotDue`, `Overdue1To30`, `Overdue31To60`, `Overdue61To90`, `OverdueOver90`), unapplied payments and credit notes, the ledger balance of the payable control accounts and the difference. `IsReconciled` is true only when the overall and every per-supplier difference is exactly zero.

## Boundaries

Foreign-currency supplier documents and foreign-currency settlement remain blocked because the tax document core is base-currency only. Desktop screens and evidence attachments are delivered separately.

## Verification evidence

Every route is covered by integration tests that run against in-memory stores and the real authorization pipeline: permission denial for a user without the dedicated permission, enum-name and rowversion validation, segregation of duties on purchase order approval, stale-token conflicts, period lock (`423`) and aging reconciliation flags.
