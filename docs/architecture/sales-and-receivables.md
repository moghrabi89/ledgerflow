# Sales and Accounts Receivable — capability map and coverage

Requirement: `ERP-002` Sales & AR. Closure condition: Customer balances, AR aging and GL control accounts reconcile exactly.

Decision authority: ADR-034, within ADR-019 (module boundaries), ADR-020 (central financial posting), ADR-025 (currency), ADR-026 (tax), ADR-030 (approval workflow) and ADR-032 (database financial immutability guards).

## Existing foundations consumed

| Need | Existing capability | Use |
|---|---|---|
| Customer identity, dual role, tax registration, default receivable account | Party master (`Customer`, `Both`) | customer sales profile attaches to the Party |
| Customer document Journal with output tax | shared `TaxDocumentComposer` (`Output` direction) | customer document composition delegates to it — no second ledger |
| Customer receipt posting | Receipt Vouchers (`"R"`) | settlement allocates posted Receipt Vouchers to open invoices; unapplied receipts represent customer advances |
| Customer statement | Reporting Party statement | reused; enriched with sales document references |
| Receivable control reconciliation | Reporting AR reconciliation | extended with open-item AR aging and zero-difference reconciliation |
| Foreign-currency settlement | shared FX realization arithmetic (ADR-025) | consumed when foreign-currency tax document posting is admitted |
| Approval and maker/checker | Workflow engine (ADR-030) | consumed by sales order approval, credit-limit override and document posting policies |
| Supporting attachments | Document evidence (ADR-023) | consumed by sales documents and posting journals |

## Coverage

| Area | Item | Delivery | Status |
|---|---|---|---|
| Master data | customer individual/company, tax registration, default AR control | Party master (`Customer`, `Both`) | EXISTING |
| Master data | customer sales profile (origin, currency, payment terms, credit limit, enforcement policy) | domain rules in `LedgerFlow.Domain.Sales` | IMPLEMENTED (domain rules) |
| Master data | customer sales profile persistence (`CustomerSalesProfile`) | `20261217072830_AddSalesSourcePersistence` (`acct`), `SalesConfigurations`, `SalesPersistenceTests` | IMPLEMENTED (persistence) |
| Master data | customer sales profile service, API and Desktop | `SalesOperationsService`, `EfSalesOperationsStore`, `/api/v1/sales/customers/{id}/profile` with rowversion concurrency and audit | IMPLEMENTED (service, store, API) |
| Master data | dual-role customers through Party semantics | profile requires `Customer` or `Both` | IMPLEMENTED (domain rules + store) |
| Transactions | sales quotation lifecycle | state machine (`Draft → PendingApproval → Approved → Sent → Accepted → ConvertedToOrder`, reject/expire/cancel) and segregation-of-duties rules | IMPLEMENTED (domain rules + service + store + API) |
| Transactions | sales order lifecycle | state machine (`Draft → PendingApproval → Approved → Confirmed → PartiallyInvoiced → Invoiced → Closed`, short-close/cancel guards) and segregation-of-duties rules | IMPLEMENTED (domain rules + service + store + API) |
| Transactions | quotation and sales order persistence (`SalesQuotation*`, `SalesOrder*`) | `20261217072830_AddSalesSourcePersistence` (`acct`), `SalesConfigurations`, `SalesPersistenceTests` | IMPLEMENTED (persistence) |
| Transactions | quotation and sales order operations | `SalesOperationsService`, `EfSalesOperationsStore`, rowversion concurrency, workflow approval (`sales-order-approve`) and audit | IMPLEMENTED (service + store + API) |
| Transactions | customer invoice (cash/credit), debit/supplementary note, credit note / sales return | document kind mapping to `TaxDocumentComposer` (`Output`), due-date and adjustment rules | IMPLEMENTED (domain rules + service + store + API + Desktop) |
| Transactions | customer document persistence & SQL immutability guards (ADR-032) | `CustomerDocument*` tables + `TR_CustomerDocument_ImmutablePosted` (`51010`) & `TR_CustomerDocumentLine_ImmutablePosted` (`51011`) | IMPLEMENTED (persistence + SQL triggers) |
| Transactions | customer document posting & reversal | `CustomerDocumentService`, `WorkflowCustomerDocumentApprovalGate`, `EfCustomerDocumentStore` via shared `EfTaxDocumentStore` (`Output`), credit-limit enforcement & tax-reversal guard; base-currency tax core | IMPLEMENTED (TAX ENFORCED / FX BLOCKED on base-currency tax core) |
| Controls | credit limit enforcement policy | exposure calculation and policy evaluation (`Warn`, `Block`, `RequireApproval`) in `LedgerFlow.Domain.Sales` | IMPLEMENTED (enforced at order and posting) |
| Controls | duplicate customer document fingerprint | normalized document number and deterministic SHA-256 fingerprint rules | IMPLEMENTED (domain rules) |
| Controls | duplicate fingerprint database enforcement | unique `(CompanyId, CustomerPartyId, NormalizedNumber)` & `(CompanyId, Fingerprint)` indexes | IMPLEMENTED (persistence) |
| Controls | workflow approval gates & document evidence | `sales-order-approve` / `customer-document-post` workflow policies and evidence attached to posting `JournalEntry` in Desktop `CustomerDocumentWorkspaceView` | IMPLEMENTED |
| Settlement | receipt allocation, credit-note allocation & customer advances | allocation invariants and release rules over Receipt Vouchers (`"R"`) and credit notes | IMPLEMENTED (domain rules) |
| Settlement | settlement allocation persistence (`CustomerSettlementAllocation`) | `20261217072830_AddSalesSourcePersistence` (`acct`), CHECK constraints (`IS NOT NULL`), `SalesPersistenceTests` | IMPLEMENTED (persistence) |
| Settlement | settlement service, API & Desktop | `CustomerSettlementService`, `EfCustomerSettlementStore`, `/api/v1/sales/settlements/*` (base-currency; FX settlement BLOCKED on base-currency tax core) | IMPLEMENTED (base currency / FX BLOCKED) |
| Reporting | AR aging & customer-to-GL reconciliation | as-of aging bucketing (not due, 1–30, 31–60, 61–90, over 90) and GL comparison rules | IMPLEMENTED |
| Reporting | AR aging & customer statement reporting endpoints / UI | `/api/v1/sales/aging`, `SalesApiClient`, `ReceivablesAgingViewModel` & `ReceivablesAgingView` with reconciliation badge | IMPLEMENTED |
| Surfaces | REST API & WPF Desktop | `SalesEndpoints`, `SalesApiClient` (with `FinancialCommandHttpExecutor` recovery), bilingual `ar-JO`/`en-US` `CustomerDocumentWorkspaceView` and `ReceivablesAgingView` | IMPLEMENTED |
| Closure | zero-difference AR subledger / aging / GL reconciliation & closure gate | end-to-end integration tests, Desktop ViewModel tests, `frontend-quality-policy.json` coverage, governance validation and `ERP-002` closure (`IMPLEMENTED — P27`) | IMPLEMENTED |
