# Jordan national e-invoicing (JoFotara) integration boundary

- **ID:** ADR-035
- **Status:** Accepted

## Context

Jordan's national e-invoicing system (JoFotara, administered by the Income and Sales Tax Department — ISTD) requires tax-registered businesses to submit structured UBL 2.1 electronic invoices and credit notes and retain the signed XML and QR code returned by the national gateway (`ERP-004`).

LedgerFlow already provides the accounting, tax, sales, document-evidence and external-integration foundations that JoFotara must consume rather than duplicate (ADR-019, ADR-020, ADR-021, ADR-022, ADR-023, ADR-026, ADR-032, ADR-034):

- **Sales & Accounts Receivable** posts customer invoices, debit/supplementary notes and credit notes through the central financial posting boundary and protects posted `acct.CustomerDocument` and `acct.CustomerDocumentLine` records with SQL Server storage-engine immutability triggers (`TR_CustomerDocument_ImmutablePosted`, `TR_CustomerDocumentLine_ImmutablePosted`).
- **Jordan Tax Engine** (`LedgerFlow.Domain.Taxes`) owns effective-dated tax codes, rate versions, inclusive/exclusive decomposition, midpoint rounding (`MidpointRounding.ToEven` at currency scale) and the `PR-TAX` activation gate.
- **Integration Platform** provides durable outbox/inbox messaging (`integration.OutboxMessage`, `integration.InboxMessage`), delivery attempt history (`integration.DeliveryAttempt`), integration audit records (`integration.AuditRecord`), `EfIntegrationStateStore`, `IntegrationExecutionService`, `IntegrationRetryPolicy`, the Windows DPAPI credential provider and the secret redactor.
- **Document Management** (ADR-023) provides immutable, hash-verified storage for supporting evidence artifacts.

Without an explicit architectural boundary, external JoFotara availability could block or corrupt local double-entry accounting, transport/outbox mechanics could be duplicated outside the Integration Platform, posted customer documents could be mutated to store external submission state, or an HTTP 2xx response could be mistaken for verified fiscal acceptance.

## Decision

Jordan national e-invoicing is implemented as a dedicated domain and integration adapter module (`LedgerFlow.Domain.EInvoicing` and its persistence, application, API and Desktop adapters) strictly bounded from core ledger posting.

### Separation of local ledger integrity from external JoFotara availability

- Local double-entry posting of customer invoices and credit notes succeeds atomically through the central financial posting boundary (ADR-020) regardless of whether the JoFotara gateway is reachable.
- External submission state is never part of the general ledger and cannot mutate, delay or roll back a posted `JournalEntry` or `acct.CustomerDocument`.
- Outages, timeouts, malformed responses or gateway rejections surface as explicit, recoverable e-invoicing submission states rather than ambiguous accounting outcomes (ADR-022).

### Mandatory reuse of the Integration Platform

- JoFotara dispatch, durability, retry scheduling, dead-lettering, readback correlation and audit MUST reuse the existing Integration Platform components without creating parallel outbox, transport-retry, credential or audit tables:
  - `integration.OutboxMessage` for durable, lease-based submission queuing and offline queue drain;
  - `integration.InboxMessage` for idempotent inbound gateway responses and readback reconciliation payloads;
  - `integration.DeliveryAttempt` for per-attempt transport telemetry, status codes and bounded failure diagnostics;
  - `integration.AuditRecord` for attributable integration lifecycle events;
  - `EfIntegrationStateStore`, `IntegrationExecutionService` and `IntegrationRetryPolicy` for lease acquisition, stuck-lease recovery, exponential backoff and poison-message isolation;
  - Windows DPAPI credential provider for encrypting per-company JoFotara client credentials (`Client-Id`, `Secret-Key`) at rest;
  - Secret redactor to strip credentials, keys and authorization headers from logs, `DeliveryAttempt` diagnostics, `AuditRecord` payloads and API error responses.

### Per-company fiscal configuration and fail-closed production activation gate

- E-invoicing configuration is scoped per company and environment (`Sandbox` vs. `Production`), with separate endpoint URIs, credential references and UBL profile metadata.
- Production submission is guarded by a fail-closed activation gate (ADR-021) that requires **both**:
  1. a current official ISTD technical guide reference (`JO-ISTD-EINV`) with capture/verification date; and
  2. a completed professional review reference (`PR-EINV`) with validity window.
- Missing, inactive, not-yet-effective or expired `JO-ISTD-EINV` or `PR-EINV` evidence blocks production submission with a deterministic domain/gate failure while keeping sandbox testing strictly isolated.
- **Explicit compliance boundary:** Software implementation, schema validation and sandbox testing do **not** constitute statutory production compliance. Production compliance is claimed only after live ISTD technical verification (`JO-ISTD-EINV`) and independent professional sign-off (`PR-EINV`) are recorded for the target company.

### Five-state submission machine and Verified-Success Invariant

Each e-invoice submission tracks an explicit five-state lifecycle:

- `Pending` — queued durably in `integration.OutboxMessage` after local customer document posting, awaiting dispatch.
- `Retry` — transient transport failure, gateway timeout, rate limit or server error scheduled for bounded retry via `IntegrationRetryPolicy`.
- `Accepted` — terminal verified fiscal acceptance by JoFotara.
- `Rejected` — deterministic validation or business rejection returned by JoFotara (or pre-submission schema/rule rejection) requiring governed remediation before any new submission.
- `ManualReview` — ambiguous outcome (exhausted retries, lost response pending readback reconciliation, malformed gateway payload, UUID mismatch, missing QR code or invalid signed XML) requiring operator inspection and explicit readback or resolution.

**Verified-Success Invariant:** An HTTP `2xx` status code from JoFotara is **never** sufficient to mark a submission `Accepted`. Transition to `Accepted` requires all of the following to be verified and persisted:

1. the returned invoice UUID matches the deterministic submission UUID generated for the customer document;
2. a non-empty QR code payload is present and structurally valid; and
3. a well-formed, signed UBL 2.1 XML payload (or verified gateway readback confirmation) is received, hash-verified and persisted as immutable evidence.

If HTTP `2xx` is returned without all three verifications passing, the submission MUST NOT transition to `Accepted`; it transitions to `ManualReview` (or `Retry` when readback reconciliation is pending) and records full redacted diagnostics.

### Resolution of the six core architectural invariants

1. **Non-breaking master data extensions on `Company` and `Party`:**
   - UBL 2.1 seller fiscal attributes (such as seller tax/income source sequence, postal/city code, registration scheme) and buyer fiscal attributes (identification scheme such as TIN/National ID/Passport, tax number, postal/city code) are added as nullable, non-breaking extensions to `Company` and `Party` master data rather than introducing shadow seller/buyer tables.
   - Pre-submission UBL validation fails closed when a required seller or buyer attribute for the active invoice subtype is missing.

2. **Dedicated e-invoice submission table preserving SQL immutability and reference ownership:**
   - Submission state lives in a dedicated e-invoicing persistence table referencing `(CompanyId, CustomerDocumentId)` and `OutboxMessageId` (plus submission UUID, document type/subtype, state, QR payload reference, signed XML evidence reference, hashes and rowversion).
   - Posted `acct.CustomerDocument` and `acct.CustomerDocumentLine` rows are never updated to store e-invoicing state, preserving `TR_CustomerDocument_ImmutablePosted` and `TR_CustomerDocumentLine_ImmutablePosted` (ADR-032) and leaving `SourceDocumentReference` ownership constraints intact.
   - Signed XML and QR evidence artifacts are stored through Document Management (ADR-023) and linked by immutable content hash and evidence identifier.

3. **Deterministic UBL 2.1 line synthesis for standalone non-order lines:**
   - Sales & Accounts Receivable permits standalone non-order customer document lines where `Quantity` and `UnitPrice` are `NULL` and only monetary totals are captured.
   - When mapping such lines to UBL 2.1 `cac:InvoiceLine`, the mapper deterministically synthesizes `InvoicedQuantity = 1` (with governed unit code) and `cac:Price/cbc:PriceAmount = NetAmount` (at currency business scale), ensuring valid UBL arithmetic (`LineExtensionAmount = Quantity × PriceAmount - Allowance`) without mutating source rows.

4. **Mandatory original invoice JoFotara UUID and Credit Note reason (`InstructionNote`):**
   - UBL 2.1 Credit Notes (type code `381`) require both:
     - `cac:BillingReference/cac:InvoiceDocumentReference/cbc:UUID` populated from the referenced original customer invoice's verified JoFotara `Accepted` UUID; and
     - `cac:PaymentMeans/cbc:InstructionNote` populated with a non-empty governed credit note reason.
   - Issuing or submitting a Credit Note without an `Accepted` original invoice UUID or without a valid `InstructionNote` fails closed.

5. **Reversal guard on JoFotara-accepted invoices:**
   - Once a posted customer invoice has reached `Accepted` e-invoice status, in-place accounting reversal of that customer document is blocked at the application and posting boundary.
   - Corrections to a JoFotara-accepted invoice MUST be performed by issuing a governed Credit Note (UBL `381`), which posts its own balanced credit journal entry through the central financial posting boundary and submits its own linked e-invoice without mutating posted GL history (ADR-007, ADR-032, ADR-034).

6. **Tax-inclusive pricing decomposition, explicit JoFotara tax category codes (`S`/`Z`/`O`) and Credit Note subtype derivation:**
   - Customer documents entered on a tax-inclusive basis are decomposed using the Jordan Tax Engine's exact line arithmetic (`tax = round(gross × rate / (100 + rate))`, `net = gross - tax` at `MidpointRounding.ToEven`, ADR-025/ADR-026) so that UBL `TaxExclusiveAmount`, `TaxAmount` and `TaxInclusiveAmount` reconcile to the penny/fils with posted `JournalLineTaxFact` records.
   - Each tax code maps explicitly to a JoFotara UBL tax category code: `S` (Standard rated), `Z` (Zero rated) or `O` (Exempt / Out of scope). Categories `Z` and `O` require a non-empty tax exemption reason code/text; missing exemption metadata fails closed before submission.
   - For Credit Notes (`381`), the JoFotara invoice subtype code (cash vs. receivable/credit, local vs. export/special) is derived deterministically from the referenced original invoice's settlement and supply classification rather than from the credit note's own settlement flag (since credit notes are never cash-settled in Sales & Accounts Receivable, ADR-034).

## Consequences

- Local billing and double-entry accounting remain uninterrupted during JoFotara maintenance windows or LAN/WAN outages; queued submissions drain automatically once connectivity returns.
- Integration Platform investment is preserved: outbox leasing, stuck-lease recovery, bounded retries, DPAPI secret storage, secret redaction and audit trails operate uniformly across all external connectors.
- SQL Server storage-engine immutability guards on posted customer documents remain untouched and fail-closed.
- No jurisdiction-specific tax rate or statutory claim is hard-coded; production activation remains gated behind `JO-ISTD-EINV` and `PR-EINV`.
- **Local Windows 11 x64 LAN deployment constraints:** All components run on-premises on Windows 11 x64 workstations/LAN hosts with SQL Server Express (ADR-004). No cloud hosting, external message brokers, Azure Key Vault or Windows Server-only services are required; credentials rely on local Windows DPAPI machine/service scope, queuing relies on SQL Server `integration.OutboxMessage`, and outbound traffic consists solely of initiated HTTPS calls to the configured ISTD/JoFotara endpoint.

## Compliance with platform invariants

- **ADR-003 (API-mediated access):** Desktop clients view status, trigger eligible retries/readbacks and download evidence exclusively through REST API endpoints.
- **ADR-005 & ADR-020 (Journal source of truth & central posting):** E-invoicing observes posted customer documents and never creates or mutates ledger entries directly.
- **ADR-007 & ADR-032 (Posted immutability & SQL guards):** Separate submission persistence and the accepted-invoice reversal guard preserve posted `JournalEntry` and `acct.CustomerDocument` immutability.
- **ADR-011 & ADR-025 (Decimal precision):** All UBL monetary amounts, prices, allowances and tax totals use `decimal` at currency business scale (`JOD` 3 decimals, `MidpointRounding.ToEven`); floating-point arithmetic is prohibited.
- **ADR-012, ADR-013 & ADR-014 (Audit, idempotency & retention):** Deterministic submission UUIDs, outbox/inbox idempotency keys and `integration.AuditRecord` provide full non-repudiable history retention.
- **ADR-017 (Responsibility-based naming):** All types, tables, endpoints and permanent documentation use responsibility-based domain names.
- **ADR-021 & ADR-026 (Regulated rules & tax engine):** Effective-dated tax facts and the dual `JO-ISTD-EINV`/`PR-EINV` activation gate prevent unverified production claims.
- **ADR-022 (External integration boundary):** Strict isolation, Verified-Success Invariant, bounded retry, dead-letter/`ManualReview` handling and secret redaction.
- **ADR-023 (Document evidence integrity):** Signed XML and QR artifacts are stored with cryptographic hashes and immutable references.
- **ADR-034 (Sales & Accounts Receivable):** Consumes posted customer documents, preserves non-cash credit-note semantics and enforces accepted-invoice reversal protection.
