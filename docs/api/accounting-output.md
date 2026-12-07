# Accounting Document Output API

Official Receipt, Payment and Journal output is server-authoritative. The Desktop receives an immutable, enriched print model and renders it without querying master data or recalculating accounting totals.

## Endpoints

- `GET /api/v1/receipts/{id}/print-model`
- `GET /api/v1/payments/{id}/print-model`
- `GET /api/v1/journals/{id}/print-model`

Receipt output requires `Receipt.Print`. Payment output requires `Payment.Print`. Journal output uses the existing `Journal.View` authority defined by the current permission matrix.

Draft objects are not eligible for official output. A Draft request returns a conflict instead of producing paper that could be confused with an official posted document.

## Immutable output model

Voucher output contains:

- Company identity and frozen JOD three-decimal policy;
- Voucher type, official number, document date, posting date and lifecycle state;
- Cash/Bank Account identity;
- primary Party/counterparty, reference, payment method and description;
- server-stored Voucher amount and counterpart allocation lines;
- linked official Journal identity and enriched accounting lines;
- server-stored Debit/Credit totals;
- Prepared, Posted and Printed user/timestamp context.

Journal output contains the same Company and generated context plus official Journal number, Journal type, dates, reference, description, lifecycle state, accounting lines and server-stored Debit/Credit totals.

Reversal Journal output also carries the original Journal ID and persisted reversal reason. Those fields come from the authoritative Journal row; the output layer does not infer them from descriptions or numbering.

## Integrity gates

Official output fails closed when any required source is missing or inconsistent. Examples include:

- missing Company profile or non-JOD / non-three-decimal monetary policy;
- missing official number or posting attribution;
- Voucher without allocation lines;
- missing linked Voucher Journal;
- linked Journal type/number inconsistent with the Voucher;
- linked Journal totals inconsistent with the Voucher amount;
- missing Account, Party or User identity needed for the output;
- unbalanced Journal;
- Reversal Journal without original-Journal identity or reversal reason.

The output model enriches Account and Party IDs with their stored bilingual master-data identity. It never asks the WPF template to resolve those IDs independently.

## Rendering boundary

```text
authoritative accounting stores
→ immutable document print model
→ API response
→ WPF template adapter
→ PrintLayoutDocument
→ FixedDocumentRenderer
→ Preview
→ later Printer/PDF target
```

The template adapter formats supplied money with exactly three decimal places but does not sum lines, derive a balance, alter lifecycle state or manufacture official identity.

Physical-printer behavior and PDF export remain downstream from the immutable model. Successful official document delivery is recorded through the append-only output-audit boundary described below.

## Printer and PDF delivery

Official Voucher/Journal output is rendered once into FixedDocument and can then be submitted either to the WPF printer dialog or to the project-owned PDF exporter.

Accounting-document templates set a stable Trace Identity:

```text
Voucher:{VoucherId}:{VoucherNo}
Journal:{JournalEntryId}:{JournalNo}
```

The printer service includes that identity in the spool job description. The PDF exporter stores it in PDF metadata.

Printer/PDF delivery is downstream from posting. Delivery failure therefore returns an output-layer failure and never changes Voucher/Journal posting state.

PDF export is rasterized from the exact WPF FixedPage visuals. It uses no third-party PDF runtime package and performs no accounting recalculation.

## Persistent output audit and reprint semantics

Successful official Voucher/Journal delivery is recorded after the Desktop confirms the local output action.

Endpoints:

- `POST /api/v1/output-audit/vouchers/{id}`
- `POST /api/v1/output-audit/journals/{id}`

Each request must supply a non-empty GUID `X-Correlation-ID`. For output delivery this GUID is the stable `DeliveryId`: retrying the same audit request with the same DeliveryId is idempotent and returns the original durable audit event.

The server re-resolves the stored document and validates the exact Trace Identity before appending audit evidence. A client cannot convert an arbitrary identity into an official output record.

Event types are:

```text
DOCUMENT_PRINT_SUBMITTED
DOCUMENT_REPRINT_SUBMITTED
DOCUMENT_PDF_EXPORTED
```

The first successful printer submission for a stored document is `DOCUMENT_PRINT_SUBMITTED`. A later distinct printer submission is `DOCUMENT_REPRINT_SUBMITTED`. Retrying the same DeliveryId after an unknown network response does not become a reprint.

The next official print model reads prior print audit evidence and sets `Context.IsReprint = true`; the Voucher/Journal row itself is not updated. Therefore the visible `REPRINT` marker is derived from append-only audit history rather than mutable financial state.

PDF audit requires the Desktop-computed SHA-256 of the completed PDF artifact. The audit row stores the stored-document identity, output kind, trace identity, application version, optional client machine, artifact hash evidence and DeliveryId.

Cancelled/failed printer attempts do not create a successful output audit event. If local output succeeds but audit confirmation is temporarily unavailable, the Desktop workflow retains the pending audit material and retries the audit only; it does not print/export the document again.

