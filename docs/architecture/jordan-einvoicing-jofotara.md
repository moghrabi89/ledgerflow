# Jordan National E-Invoicing (JoFotara) — architecture and governance

Requirement: `ERP-004` Jordan National E-Invoicing (JoFotara). Closure condition: Local double-entry ledger integrity remains isolated from JoFotara availability while every submitted UBL 2.1 invoice and credit note satisfies the Verified-Success Invariant, preserves SQL Server immutability guards, and fails closed until `JO-ISTD-EINV` and `PR-EINV` activation evidence is recorded.

Decision authority: ADR-035, within ADR-003 (API-mediated access), ADR-004 (SQL Server Express), ADR-017 (responsibility-based naming), ADR-019 (module boundaries), ADR-020 (central financial posting), ADR-021 (effective-dated regulatory rules), ADR-022 (external integration boundary), ADR-023 (document evidence integrity), ADR-025 (currency precision), ADR-026 (Jordan Tax Engine), ADR-032 (database financial immutability guards) and ADR-034 (Sales & Accounts Receivable).

## Existing foundations consumed

| Need | Existing capability | Use |
|---|---|---|
| Posted sales invoices & credit notes | Sales & Accounts Receivable (`acct.CustomerDocument`, `acct.CustomerDocumentLine`) | Source financial documents observed after posting; never mutated to store e-invoice state |
| Seller & buyer fiscal identity | Company & Party master data | Extended with nullable, non-breaking UBL 2.1 fiscal attributes (TIN/ID scheme, income source sequence, postal/city codes) |
| Tax calculation, inclusive decomposition & rate provenance | Jordan Tax Engine (`LedgerFlow.Domain.Taxes`, `JournalLineTaxFact`) | Supplies exact line-rounded net, tax and gross amounts (`MidpointRounding.ToEven`) and tax treatment metadata |
| Durable queuing, retry, leasing & audit | Integration Platform (`integration.OutboxMessage`, `integration.InboxMessage`, `integration.DeliveryAttempt`, `integration.AuditRecord`, `EfIntegrationStateStore`, `IntegrationExecutionService`, `IntegrationRetryPolicy`) | Owns all outbox durability, lease acquisition, stuck-lease recovery, exponential backoff and delivery telemetry |
| Secret storage & redaction | Integration Platform DPAPI credential provider & secret redactor | Encrypts per-company JoFotara credentials at rest on Windows 11 x64 and scrubs secrets from all logs, errors and audit trails |
| Signed XML & QR archival | Document Management (ADR-023) | Stores immutable, hash-verified signed UBL 2.1 XML and QR evidence artifacts |
| Posted record immutability | SQL Server storage-engine triggers (`TR_CustomerDocument_ImmutablePosted`, `TR_CustomerDocumentLine_ImmutablePosted`) | Preserved intact; e-invoice state lives in a separate table and accepted invoices block in-place reversal |

## Domain state machine

The JoFotara submission lifecycle is modeled as a strict five-state machine in `LedgerFlow.Domain.EInvoicing`:

```mermaid
stateDiagram-v2
    [*] --> Pending : Posted CustomerDocument enqueued
    Pending --> Accepted : Verified-Success Invariant satisfied
    Pending --> Retry : Transient failure / timeout / 5xx / 429
    Pending --> Rejected : Deterministic validation or gateway rejection
    Pending --> ManualReview : Ambiguous 2xx / payload mismatch / invalid QR or XML

    Retry --> Accepted : Verified-Success Invariant satisfied (or readback match)
    Retry --> Retry : Transient failure within retry budget
    Retry --> Rejected : Deterministic gateway rejection
    Retry --> ManualReview : Retry budget exhausted / ambiguous outcome

    ManualReview --> Accepted : Governed readback reconciliation verified
    ManualReview --> Rejected : Governed operator confirmation of rejection
    ManualReview --> Retry : Governed operator requeue after remediation
```

### State definitions

- **`Pending`**: Created atomically with (or immediately linked to) an `integration.OutboxMessage` after a customer invoice or credit note posts in Sales & Accounts Receivable. Not yet accepted by JoFotara.
- **`Retry`**: Encountered a transient network, timeout, HTTP `429` or HTTP `5xx` failure. Scheduled for bounded exponential backoff via `IntegrationRetryPolicy`.
- **`Accepted`**: Terminal verified fiscal acceptance. Cannot revert to any other state. Locks the underlying posted customer invoice against in-place accounting reversal (requiring a governed Credit Note `381` for any subsequent correction).
- **`Rejected`**: Deterministic pre-submission UBL/fiscal validation failure or JoFotara business/schema rejection (e.g., HTTP `400`/`422` with structured ISTD error codes). Never retried blindly; requires governed correction (or a new document) before resubmission.
- **`ManualReview`**: Dead-letter / operator-intervention state entered when retries are exhausted, a response is lost after dispatch, or an HTTP `2xx` response violates the Verified-Success Invariant. Requires explicit readback reconciliation or governed resolution.

### Verified-Success Invariant

An HTTP `2xx` response from the JoFotara gateway is **never** sufficient to transition a submission to `Accepted`. All three conditions must be verified and persisted:

1. **UUID match**: The UUID returned by JoFotara matches the deterministic submission UUID assigned to `(CompanyId, CustomerDocumentId)`.
2. **QR code validity**: A non-empty, structurally valid QR payload is returned and verified against the invoice fiscal totals and timestamp.
3. **Signed XML / readback integrity**: A well-formed, signed UBL 2.1 XML payload (or verified gateway readback payload) is received, parsed without schema corruption, hash-verified (SHA-256) and stored as immutable Document Management evidence.

Any HTTP `2xx` response failing one or more of these checks transitions the submission to `ManualReview` (never `Accepted`), preserving redacted diagnostics in `integration.DeliveryAttempt` and `integration.AuditRecord`.

## UBL 2.1 mapping specification

All monetary amounts are formatted as `decimal` at the currency business scale (`JOD`: 3 decimal places, `MidpointRounding.ToEven`, ADR-011/ADR-025). Floating-point types are prohibited.

| UBL 2.1 Element / Concept | LedgerFlow Source | Governance & Invariant Rules |
|---|---|---|
| `cbc:ID` | `CustomerDocument.DocumentNumber` | Unique per company; operational sales document number (ADR-008) |
| `cbc:UUID` | Submission deterministic UUID | Persisted on the e-invoice submission record before first dispatch; reused across retries and readbacks |
| `cbc:IssueDate` | `CustomerDocument.InvoiceDate` | ISO-8601 `yyyy-MM-dd` matching the posted tax point |
| `cbc:InvoiceTypeCode` | `CustomerDocument.DocumentKind` | `388` for `Invoice` (and `DebitNote`/`SupplementaryInvoice` per ISTD profile); `381` for `CreditNote` |
| `cbc:InvoiceTypeCode/@name` (Subtype) | Settlement mode & supply location | Encodes cash vs. receivable/credit and tax/supply subtype. **Credit Note invariant:** for `381` Credit Notes, cash vs. credit subtype is derived from the **original invoice's** settlement mode, because credit notes are never cash-settled in Sales & Accounts Receivable (ADR-034) |
| `cbc:DocumentCurrencyCode` | `CustomerDocument.CurrencyCode` | Base currency (`JOD`) on base-currency tax core; fails closed on unsupported currency |
| `cac:BillingReference / cac:InvoiceDocumentReference / cbc:UUID` | Referenced original invoice's verified JoFotara UUID | **Mandatory for `381` Credit Notes.** Fails closed if original invoice is missing or not in `Accepted` state |
| `cac:PaymentMeans / cbc:InstructionNote` | Governed credit note reason | **Mandatory non-empty text for `381` Credit Notes.** Fails closed if blank or whitespace |
| `cac:AccountingSupplierParty` (Seller) | `Company` + non-breaking fiscal extensions | Seller legal name, TIN, income source sequence (`SellerIncomeSourceSequence`), city/postal code, country (`JO`). Fails closed if required seller fields are null |
| `cac:AccountingCustomerParty` (Buyer) | `Party` + non-breaking fiscal extensions | Buyer name, identification scheme (`TIN`, `NIN`, `PN`), identifier, city/postal code. Required fields validated per invoice subtype |
| `cac:InvoiceLine / cbc:InvoicedQuantity` & `cac:Price / cbc:PriceAmount` | `CustomerDocumentLine.Quantity` & `UnitPrice` | When both are present, mapped directly. **Standalone non-order line invariant:** when `Quantity` and `UnitPrice` are `NULL`, deterministically synthesize `InvoicedQuantity = 1` (governed unit code) and `PriceAmount = NetAmount` |
| `cbc:LineExtensionAmount`, `cac:TaxTotal`, `cac:LegalMonetaryTotal` | Jordan Tax Engine (`JournalLineTaxFact`) | **Tax-inclusive decomposition invariant:** inclusive prices decompose via `tax = round(gross × rate / (100 + rate))`, `net = gross - tax` (`MidpointRounding.ToEven`) so `TaxExclusiveAmount + TaxAmount = TaxInclusiveAmount` matches posted GL tax facts with zero drift |
| `cac:TaxCategory / cbc:ID` | Tax code JoFotara category mapping | Explicit mapping to `S` (Standard), `Z` (Zero-rated) or `O` (Exempt / Out of scope) |
| `cac:TaxCategory / cbc:TaxExemptionReasonCode` & `cbc:TaxExemptionReason` | Tax code exemption metadata | **Mandatory when category is `Z` or `O`.** Fails closed before submission if missing |

## Integration Platform reuse boundary

JoFotara strictly delegates all transport durability, scheduling, secret handling and integration telemetry to the shared Integration Platform (ADR-022):

| Responsibility | Owner | Implementation Mechanism |
|---|---|---|
| UBL 2.1 XML generation, fiscal validation, 5-state transitions, Verified-Success verification, Credit Note & reversal guards | **Jordan National E-Invoicing** (`LedgerFlow.Domain.EInvoicing` + application adapter) | Pure domain rules + adapter orchestration |
| Outbound submission queuing & lease-based dispatch | **Integration Platform** | `integration.OutboxMessage` + `EfIntegrationStateStore` + `IntegrationExecutionService` |
| Inbound gateway response & readback deduplication | **Integration Platform** | `integration.InboxMessage` (idempotent by correlation/message key) |
| Bounded retry scheduling & backoff | **Integration Platform** | `IntegrationRetryPolicy` (exponential backoff, max attempts, dead-letter transition to `ManualReview`) |
| Attempt-level HTTP telemetry & redacted error diagnostics | **Integration Platform** | `integration.DeliveryAttempt` + secret redactor |
| Attributable integration lifecycle audit | **Integration Platform** | `integration.AuditRecord` |
| Per-company JoFotara credential encryption at rest | **Integration Platform** | Windows DPAPI credential provider (`Client-Id`, `Secret-Key`) |

No parallel outbox table, custom retry timer, plaintext credential column or unredacted HTTP logger is permitted inside the e-invoicing module.

## Persistence isolation

To uphold ADR-005, ADR-007, ADR-032 and ADR-034, e-invoicing persistence is strictly isolated from posted accounting records:

1. **Dedicated e-invoice submission table**:
   - References `(CompanyId, CustomerDocumentId)` via a unique constraint (one active submission record per posted customer document) and links to `integration.OutboxMessageId`.
   - Stores deterministic `SubmissionUuid`, UBL document type (`388`/`381`), subtype code, five-state `Status`, attempt counter, last redacted error code/message, verified QR payload reference, Document Management evidence ID and SHA-256 hash of the signed XML, correlation ID and `rowversion` concurrency token.
2. **Preservation of SQL Server immutability triggers**:
   - Posted `acct.CustomerDocument` and `acct.CustomerDocumentLine` rows are **never updated** by e-invoicing workflows.
   - `TR_CustomerDocument_ImmutablePosted` and `TR_CustomerDocumentLine_ImmutablePosted` remain unmodified and fail-closed.
   - `SourceDocumentReference` ownership constraints remain intact; e-invoicing references the posted document rather than hijacking source-document ownership.
3. **Accepted-invoice reversal guard**:
   - Before executing a customer document reversal in Sales & Accounts Receivable, the posting boundary queries the e-invoice submission record.
   - If the invoice submission status is `Accepted`, in-place reversal is refused with a deterministic domain error directing the operator to issue a governed Credit Note (`381`).
   - Invoices in `Pending`, `Retry`, `Rejected` or `ManualReview` follow governed cancellation/resolution rules so an in-flight outbox message is never dispatched for a reversed document.
4. **Evidence storage**:
   - Canonical submitted UBL XML (for diagnostics/audit) and verified signed UBL XML + QR payload returned by JoFotara are persisted through Document Management (ADR-023) with immutable SHA-256 checksums.

## Offline queue drain and stuck-lease recovery

LedgerFlow operates on local Windows 11 x64 LAN installations where internet connectivity or the external JoFotara gateway may be unavailable during business hours:

- **Offline posting & durable queuing**: Posting a customer invoice or credit note writes the accounting journal, customer document, e-invoice submission (`Pending`) and `integration.OutboxMessage` in the local SQL Server transaction. Billing proceeds immediately even when offline.
- **Queue drain**: When connectivity resumes, `IntegrationExecutionService` polls `integration.OutboxMessage` using lease acquisition, dispatches queued submissions in FIFO order per company within bounded concurrency, and drains the backlog without user re-entry.
- **Stuck-lease recovery**: If the host API process crashes, restarts or loses power mid-dispatch while holding a lease on an `integration.OutboxMessage`, the lease expires after its governed lease duration. Upon expiry, `EfIntegrationStateStore` reclaims the message safely. Because the submission carries a deterministic `SubmissionUuid` and idempotency key, reclaimed work either completes cleanly or triggers readback reconciliation without creating duplicate submissions or duplicate ledger entries.

## Readback reconciliation

When an outbound submission suffers a network timeout, socket reset, process crash after HTTP transmit, or an ambiguous/incomplete `2xx` response, the local system cannot assume either success or failure:

1. The submission is placed in `Retry` (if within automated reconciliation budget) or `ManualReview` (if ambiguous or budget exhausted).
2. Readback reconciliation queries the JoFotara gateway (or processes the inbound reconciliation payload via `integration.InboxMessage`) using the deterministic `SubmissionUuid` and company credentials.
3. If readback confirms the invoice exists on JoFotara **and** returns a matching UUID, valid QR payload and verifiable signed XML, the Verified-Success Invariant is satisfied, evidence is persisted in Document Management, and the submission transitions to `Accepted`.
4. If readback confirms the invoice was never registered, the submission may be safely retried using the same deterministic `SubmissionUuid`.
5. If readback reveals a mismatch (different totals, different UUID or corrupted signature), the submission remains in `ManualReview` with full redacted audit evidence in `integration.AuditRecord`.

## Mandatory adversarial verification scenarios

Every implementation and closure gate for Jordan National E-Invoicing must verify all nine adversarial scenarios through automated domain, persistence, integration-adapter and end-to-end tests:

| # | Adversarial Scenario | Expected Fail-Closed Behavior |
|---|---|---|
| 1 | **Network timeout / lost HTTP response after transmit** | Local ledger remains intact; submission does not falsely mark `Accepted`; enters `Retry`/`ManualReview` and resolves deterministically via readback reconciliation using the same `SubmissionUuid` without duplicate submission or duplicate GL entry. |
| 2 | **HTTP `2xx` with missing/invalid QR, mismatched UUID, or malformed/unsigned XML** | Verified-Success Invariant rejects acceptance; submission transitions to `ManualReview`, records redacted diagnostics in `integration.DeliveryAttempt` and `integration.AuditRecord`, and never marks `Accepted`. |
| 3 | **Offline LAN / JoFotara outage during local invoice posting** | Customer invoice posts atomically in GL & AR; e-invoice submission queues durably in `Pending` (`integration.OutboxMessage`); queue drains automatically and verifies cleanly once connectivity returns. |
| 4 | **Worker crash / stuck lease mid-dispatch** | Lease expires and `EfIntegrationStateStore` reclaims the outbox message; subsequent dispatch/readback completes idempotently without duplicating submissions or mutating posted `acct.CustomerDocument` rows. |
| 5 | **Attempted in-place reversal of a JoFotara-`Accepted` invoice** | Reversal guard fails closed with a deterministic error; posted GL and `acct.CustomerDocument` remain untouched; operator must issue a governed Credit Note (`381`). |
| 6 | **Credit Note (`381`) missing original `Accepted` JoFotara UUID or missing `InstructionNote`** | Fails closed before outbox dispatch; rejects credit notes referencing unaccepted invoices, missing UUIDs or blank `InstructionNote` reasons, and verifies Credit Note subtype derives from original invoice settlement mode. |
| 7 | **Production activation gate with missing, inactive, or expired `JO-ISTD-EINV` or `PR-EINV` reference** | Production submission fails closed; sandbox configuration remains strictly isolated from production endpoints and credentials. |
| 8 | **Secret / credential leakage probe** | DPAPI encrypts credentials at rest; secret redactor guarantees `Client-Id`, `Secret-Key`, bearer tokens and authorization headers never appear in logs, `integration.DeliveryAttempt`, `integration.AuditRecord` or API error responses. |
| 9 | **Tax-inclusive decomposition, standalone `NULL` `Quantity`/`UnitPrice` lines, and `Z`/`O` exemption guards** | Inclusive lines decompose with zero drift against `JournalLineTaxFact` (`net + tax = gross` at JOD 3 decimals); standalone lines with `NULL` `Quantity`/`UnitPrice` deterministically synthesize `Quantity = 1`, `PriceAmount = NetAmount`; `Z`/`O` tax categories without exemption reason fail closed. |

## `PR-EINV` compliance boundary and local LAN constraints

- **Per-company fiscal configuration**: Each company maintains independent `Sandbox` and `Production` profiles (endpoints, DPAPI-encrypted credentials, seller fiscal attributes and activation metadata).
- **Dual-reference production gate**: Production activation requires both a verified official ISTD technical specification reference (`JO-ISTD-EINV`) and a completed professional review reference (`PR-EINV`) within its valid review window (ADR-021). Either missing or expired evidence blocks production submission fail-closed.
- **Explicit non-claim of statutory production compliance**: Passing unit, persistence, adversarial and sandbox verification proves engineering readiness and contract integrity only. LedgerFlow makes **no** claim of statutory production compliance with ISTD until a live ISTD technical review (`JO-ISTD-EINV`) and independent professional review (`PR-EINV`) are completed and recorded for the deploying entity.
- **Local Windows 11 x64 LAN operation**: All persistence, queuing, DPAPI credential encryption and outbound HTTPS calls run natively on Windows 11 x64 with SQL Server Express (ADR-004). No cloud services, external message brokers or Windows Server dependencies are required.
