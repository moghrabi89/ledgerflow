# Printer and PDF Delivery Validation

## Scope

This evidence covers P10 physical printer submission and PDF export after immutable print models, template adapters and FixedDocument rendering have already completed.

## Physical printer workflow

The Desktop printer service wraps the WPF PrintDialog boundary.

Possible results are explicit:

- Submitted;
- Cancelled;
- Failed.

Printer-system, Win32, I/O and invalid-operation failures are converted into output-layer failure results. They do not call posting services, mutate the immutable model, or change Voucher/Journal lifecycle state.

The spool job name includes the output Trace Identity where available. Official accounting templates use identities such as:

```text
Voucher:{VoucherId}:{VoucherNo}
Journal:{JournalEntryId}:{JournalNo}
```

This gives the print job a stable correlation to stored document identity without rewriting financial data.

## PDF export

PDF export receives the exact FixedDocument produced for preview/printing.

The exporter:

- requires a .pdf destination;
- supports 72–300 DPI and uses 144 DPI by default;
- renders WPF FixedPage visuals before encoding;
- preserves Portrait/Landscape physical page dimensions;
- writes one PDF page for every FixedDocument page;
- embeds Trace Identity in PDF metadata;
- writes through a temporary file;
- replaces the destination only after the complete PDF is written and flushed;
- cleans temporary output after failure.

Because financial numbers are already formatted in PrintLayoutDocument and the exporter sees only rendered visuals, it has no accounting calculation surface.

## Authorization

Report PDF export uses dedicated `/export-model` endpoints protected by `Reports.Export`.

An export-only principal can obtain an immutable report export model while remaining unable to call the ordinary `Reports.View` endpoint or the `Reports.Print` model route.

Receipt/Payment PDF output continues to use the official Voucher print model and its existing `Receipt.Print` / `Payment.Print` permissions; the current permission contract does not define separate Voucher export permissions.

## Automated evidence

Windows tests verify:

- printer cancellation does not submit a job;
- successful printer flow submits the exact FixedDocument paginator;
- simulated printer I/O failure returns Failed instead of escaping into accounting workflow;
- trace identity is included in the print job name;
- multi-page PDF page count matches the FixedDocument page count;
- PDF header/trailer are emitted;
- PDF metadata contains the exact Trace Identity;
- an export failure preserves an existing destination and removes the temporary partial file;
- non-PDF destination extensions are rejected;
- `Reports.Export` is independently enforced at both HTTP and application boundaries;
- OpenAPI publishes all report export-model routes.

## Environment limitations

CI does not claim successful paper output from a real physical printer/driver because no interactive physical device is attached to the runner.

The actual WPF PrintDialog adapter is production code, while CI validates its workflow contract through an injected dialog adapter and verifies that printer failure is isolated from accounting state.

PDF generation itself is executed by Windows CI and produces real PDF bytes.

## Non-claims

This evidence does not claim:

- PDF/A conformance;
- PDF/UA/tagged accessibility conformance;
- searchable/selectable PDF text;
- validation across every printer vendor driver.

Persistent print/reprint audit is validated separately in [Reprint audit validation](reprint-audit-validation.md).
