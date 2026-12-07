# Reprint Audit Validation

## Scope

This evidence closes the P10 persistent output-audit boundary for official Voucher and Journal output.

## Durable event model

LedgerFlow reuses the existing append-only `audit.AuditEvent` store. No financial table or document lifecycle column is added.

Successful output events are:

- `DOCUMENT_PRINT_SUBMITTED`;
- `DOCUMENT_REPRINT_SUBMITTED`;
- `DOCUMENT_PDF_EXPORTED`.

The audit row stores Company/User attribution, stored entity type/id, official document number, UTC timestamp, stable DeliveryId in `CorrelationId`, optional client machine, structured output metadata and a SHA-256 payload hash.

The existing audit database boundary already denies update/delete to the application identity and is protected by the append-only audit trigger.

## DeliveryId idempotency

The Desktop generates a GUID before an auditable local output action and sends it as `X-Correlation-ID` when confirming successful delivery.

The SQL store uses Serializable isolation and checks the Company + DeliveryId before appending:

- same DeliveryId + same canonical delivery material returns the existing audit event;
- same DeliveryId + different material returns `OUTPUT_DELIVERY_ID_REUSE_MISMATCH`;
- a distinct later Print for the same document becomes `DOCUMENT_REPRINT_SUBMITTED`.

This prevents a lost HTTP response from turning an audit retry into a false reprint.

## Reprint marker

Official Voucher/Journal print-model generation queries prior successful Print/Reprint audit evidence.

If prior print evidence exists:

```text
AccountingDocumentPrintContext.IsReprint = true
```

The WPF template already maps that immutable context to the visible `REPRINT` output marker.

No Voucher or Journal field is modified to represent reprint state.

## Desktop recovery boundary

The audited Desktop workflow follows:

```text
approved FixedDocument
→ local printer/PDF action
→ if local success: audit confirmation
→ if audit confirmation is unavailable: retain PendingOutputAudit
→ retry audit only with the same DeliveryId
```

Cancelled or failed printer submissions create no successful output audit request.

PDF confirmation includes the SHA-256 of the fully written PDF file. The hash is calculated before the atomic temporary-file replacement is committed to the requested destination.

## Authorization and identity validation

Voucher output audit is gated by the Receipt.Print / Payment.Print policy and rechecked against the persisted Voucher type at the application boundary.

Journal output audit requires Journal.View, matching the established official Journal output contract.

The server re-resolves the stored entity and requires an exact authoritative Trace Identity:

```text
Voucher:{VoucherId}:{VoucherNo}
Journal:{JournalEntryId}:{JournalNo}
```

Draft or missing-official-number documents fail closed.

## Automated evidence

Application tests verify:

- prior successful print audit causes the next official print model to set IsReprint;
- server-stored totals and official identity remain unchanged;
- exact TraceIdentity is required;
- dedicated Voucher print permissions remain required.

API/OpenAPI tests verify:

- GUID X-Correlation-ID is required as DeliveryId;
- same DeliveryId replay is idempotent;
- a distinct second Print is classified as Reprint;
- the next Journal print model exposes IsReprint;
- DeliveryId reuse with different material returns conflict;
- output-audit routes are published.

Windows Desktop tests verify:

- successful local print is audited;
- audit transport failure returns a pending audit;
- retrying the pending audit reuses the same DeliveryId and does not submit a second printer job;
- cancelled print does not call the audit API;
- PDF audit carries the actual SHA-256 of the generated artifact.

SQL Server integration verifies:

- first Print, idempotent retry, distinct Reprint and PDF export persist correctly;
- PDF audit payload/hash evidence is durable;
- the source Journal official number, status, Debit/Credit totals and SQL rowversion are unchanged after all output-audit writes.

## Schema impact

No migration is required.

The existing `audit.AuditEvent` schema already contains the required append-only attribution, identity, correlation, JSON and hash fields. Reusing that schema avoids introducing mutable print counters or output state into authoritative financial rows.

## Environment truth boundary

A physical printer device is not attached to CI. The audit evidence therefore means successful submission through the production WPF PrintDialog boundary as exercised through its adapter contract, not proof that a specific printer produced paper.

PDF generation and SHA-256 verification are executed in Windows CI.
