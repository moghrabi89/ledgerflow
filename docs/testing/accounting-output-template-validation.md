# Accounting Output Template Validation

## Purpose

This evidence covers official Receipt, Payment, Journal/Reversal and financial-report template adapters built on the immutable print models and the validated WPF FixedDocument rendering foundation.

## Document model evidence

Application tests verify that:

- Receipt output requires `Receipt.Print`;
- Payment output requires `Payment.Print`;
- Journal output uses the established `Journal.View` permission;
- Draft Vouchers are rejected for official output;
- missing master data fails closed;
- Company policy must be JOD with three-decimal business precision;
- Prepared, Posted and Printed identities are resolved from authoritative user records;
- Voucher accounting effect comes from the linked official Journal;
- Reversal Journal output preserves the persisted original-Journal ID and reversal reason.

One adversarial test deliberately supplies accounting lines whose numeric sum is `1.000` while the authoritative server total is `500.000`. The print snapshot and template must retain the server-provided `500.000` total. This demonstrates that the output layer does not recalculate financial totals.

## Template coverage

The Desktop has template adapters for:

- Receipt Voucher;
- Payment Voucher;
- Journal Voucher;
- Reversal Journal;
- General Journal;
- General Ledger;
- Trial Balance;
- Account Statement;
- Customer/Supplier Party Statement;
- Accounts Receivable / Accounts Payable reconciliation.

Voucher and Journal templates use A4 Portrait. General Ledger and statements use A4 Portrait by default. General Journal, Trial Balance and reconciliation use A4 Landscape.

Templates display bilingual Account/Party identity where available and format JOD as exactly three decimals.

Unknown Voucher or reconciliation classifications fail closed instead of being silently mapped to a plausible document type.

## Authorization and contract evidence

API integration tests verify that:

- a Receipt-create-only user cannot call the Receipt print-model endpoint;
- that user also cannot call Payment or Journal print-model endpoints;
- OpenAPI publishes the three official document print-model GET routes.

The existing report print-model endpoints continue to use the independent `Reports.Print` permission.

## Rendering composition

The templates produce `PrintLayoutDocument` and therefore inherit the already-validated FixedDocument behavior: A4 geometry, 12 mm margins, repeating headers/footers, page numbering, multi-page table handling and non-trimming bilingual text.

## Non-claims

This evidence does not claim:

- physical printer success/failure behavior;
- PDF generation;
- persistent print/reprint audit;
- PDF/A or PDF/UA conformance;
- human visual acceptance of every supported printer driver.

Those remain later output work.
