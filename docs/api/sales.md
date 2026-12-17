# Sales and Accounts Receivable API

## Purpose

The sales surface exposes the governed sales and accounts-receivable services over HTTP: customer sales profiles (terms, origin, credit limit and policy), sales quotations with approval lifecycle, sales orders with maker/checker approval and segregation of duties, customer documents (invoice, supplementary invoice, credit note, sales return and debit note) with governed posting and reversal, settlement allocations and the receivables aging report. Customer document posting and reversal go through the shared tax document posting boundary; the API never writes the ledger directly and there is no second ledger.

## Authorization

Dedicated `Sales.*` permissions are used instead of broad `Journal.Post`, `Receipt.Post` or `Reports.View`. Every route requires an authenticated user; an unauthenticated request returns `401` and a missing permission returns `403`.

| Permission | Routes |
| --- | --- |
| `Sales.Profile.View` | `GET /customers/{customerPartyId}/profile` |
| `Sales.Profile.Manage` | `PUT /customers/{customerPartyId}/profile` |
| `Sales.Quotations.View` | `GET /quotations/{id}` |
| `Sales.Quotations.Create` | create, submit, send, expire and cancel a quotation |
| `Sales.Quotations.Approve` | approve and reject a quotation |
| `Sales.Orders.View` | `GET /orders/{id}` |
| `Sales.Orders.Create` | create, submit, issue, close and cancel an order |
| `Sales.Orders.Approve` | approve and reject an order |
| `Sales.Documents.View` | `GET /documents/{id}` |
| `Sales.Documents.Create` | create a customer document draft |
| `Sales.Documents.Post` | post a customer document |
| `Sales.Documents.Reverse` | reverse a posted customer document |
| `Sales.Settlements.Manage` | allocate and release customer settlement allocations |
| `Sales.Aging.View` | receivables aging report |

## Routes

```text
GET  /api/v1/sales/customers/{customerPartyId}/profile
PUT  /api/v1/sales/customers/{customerPartyId}/profile

POST /api/v1/sales/quotations
GET  /api/v1/sales/quotations/{id}
POST /api/v1/sales/quotations/{id}/{submit|approve|reject|send|expire|cancel}

POST /api/v1/sales/orders
GET  /api/v1/sales/orders/{id}
POST /api/v1/sales/orders/{id}/{submit|approve|reject|issue|close|cancel}

POST /api/v1/sales/documents
GET  /api/v1/sales/documents/{id}
POST /api/v1/sales/documents/{id}/post
POST /api/v1/sales/documents/{id}/reverse

POST /api/v1/sales/settlements/allocate
POST /api/v1/sales/settlements/{allocationId}/release
GET  /api/v1/sales/aging?asOfDate=YYYY-MM-DD[&customerPartyId=N]
```

Writes are financial writes and are refused while the system is in maintenance mode.

## Conventions

- Enumerations (`Origin`, `CreditPolicy`, `Kind`, `Settlement`, `PricingBasis`, `SourceKind`) are accepted only as names, case-insensitively; numeric values are rejected with `400 VALIDATION_FAILED`. Responses return names.
- Optimistic concurrency uses the Base64 8-byte `RowVersion`. Lifecycle actions, customer document posting/reversal and allocation release require the current token; a stale token returns `409 CONCURRENCY_CONFLICT`. A malformed token returns `400 VALIDATION_FAILED`. The customer sales profile is created with a null `RowVersion` and updated with the current one.
- Create routes return `201` with a `Location` header where a read route exists. Settlement allocation returns `201` with the created resource.
- Customer document posting, reversal and settlement allocation are idempotent by `CommandId`; a reused `CommandId` with different material returns `409`.
- Segregation of duties: the user who created a sales quotation or sales order cannot approve or reject it (`409 SALES_SEGREGATION_OF_DUTIES`). When the `sales-order-approve` or `customer-document-post` workflow policy is active, the matching maker/checker approval is required (`409 SALES_ORDER_APPROVAL_REQUIRED` / `409 MAKER_CHECKER_APPROVAL_REQUIRED`).

## Fail-closed results

| Condition | Status | `code` |
| --- | --- | --- |
| Validation failure, unknown enum name, malformed rowversion | 400 | `VALIDATION_FAILED` and the domain-specific code |
| Resource not found in the company | 404 | `RESOURCE_NOT_FOUND` |
| Duplicate quotation/order number | 409 | `SALES_DUPLICATE_NUMBER` |
| Duplicate customer document for the customer | 409 | `CUSTOMER_DOCUMENT_DUPLICATE` / `CUSTOMER_DOCUMENT_EXACT_REPLAY` |
| Stale rowversion | 409 | `CONCURRENCY_CONFLICT` |
| Forbidden lifecycle transition, SoD violation or approval missing | 409 | `LIFECYCLE_CONFLICT`, `SALES_SEGREGATION_OF_DUTIES`, `SALES_ORDER_APPROVAL_REQUIRED`, `MAKER_CHECKER_APPROVAL_REQUIRED` |
| Allocation exceeds open amounts or targets an invalid document | 409 | `CUSTOMER_SETTLEMENT_ALLOCATION_REJECTED` |
| Accounting or tax period locked | 423 | `PERIOD_LOCKED` / `TAX_PERIOD_NOT_OPEN` |

Problem responses follow RFC 9457 with `code`, `traceId`, `correlationId` and, where applicable, `errors`.

## Receivables aging

`GET /api/v1/sales/aging` returns the open customer documents by bucket (`NotDue`, `Days1To30`, `Days31To60`, `Days61To90`, `Over90`), unapplied receipts and credits, the ledger balance of the receivable control accounts and the difference. `IsReconciled` is true only when the overall and every per-customer difference is exactly zero.

## Boundaries

Foreign-currency customer documents and foreign-currency settlement remain blocked because the tax document core is base-currency only. Desktop screens and evidence attachments are delivered separately.

## Verification evidence

Every route is covered by integration tests that run against in-memory stores and the real authorization pipeline: permission denial for a user without the dedicated permission, enum-name and rowversion validation, segregation of duties on quotation and order approval, stale-token conflicts, period lock (`423`), aging reconciliation flags and OpenAPI 3.2 route publication.
