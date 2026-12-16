# Bilingual Financial Output and Company Presentation Validation

## Purpose

This evidence covers the Arabic/English financial-output presentation boundary for LedgerFlow. The implementation localizes presentation only; canonical accounting identity, stored financial values, posting rules, report totals and audit semantics remain server-authoritative and unchanged.

## Output model boundary

Official Receipt, Payment and Journal output continues to consume the immutable server print models. Financial reports continue to consume the canonical report print models. The bilingual layer does not recalculate debit, credit, balances, voucher amounts or report totals.

The output culture is limited to `en-US` and `ar-JO`. Arabic output uses RTL document flow, localized headings and labels, locale-aware dates, and three-decimal JOD presentation. English output retains the existing deterministic three-decimal JOD convention.

## Company presentation

Company identity remains authoritative in `core.Company`:

- English and Arabic company names;
- Tax Registration No.;
- National / Company No.;
- JOD currency identity and scale.

Presentation-only settings are stored in `core.CompanySettings`:

- optional English report header;
- optional Arabic report header;
- optional report logo asset name.

The presentation layer therefore does not create a second tax or company identity source.

Logo configuration accepts only a PNG/JPG/JPEG file name. Paths, URLs and traversal tokens are rejected. Rendering resolves the asset only under the trusted application `branding` directory and fails closed when a configured asset is missing or unsafe.

## Preview and delivery

Ctrl+P in Journal, Receipt and Payment now resolves to the official server print-model route for a non-Draft document and opens the existing FixedDocument preview using the active UI culture.

The WPF DocumentViewer direct Print command is explicitly disabled in the preview host so a user cannot bypass LedgerFlow's audited output workflow through the viewer toolbar.

Printer and PDF delivery continue to consume that exact FixedDocument. The PDF exporter therefore inherits the same bilingual text, RTL flow, company presentation and financial values without a separate financial-rendering path.

## Automated evidence

`BilingualFinancialOutputTests` verifies:

- Arabic Trial Balance labels and RTL flow;
- authoritative tax/company identifiers in the header;
- configurable English/Arabic report header selection;
- exact three-decimal JOD meaning in English and Arabic output;
- English and Arabic PDF samples rendered from the exact FixedDocument;
- safe logo rendering and traversal rejection.

Frontend policy additionally guards the localization catalog parity, preview wiring, company-presentation settings surface and bilingual financial-output components.

## Environment-bound evidence

Interactive physical-printer inspection, Windows driver-specific behavior, screen-reader review and final human visual acceptance remain workstation-bound UAT evidence. They must not be represented as executed by connector-only validation.

## Non-regression

This batch does not change Journal/Voucher posting, financial numbering, reversal semantics, report arithmetic, authorization policy, output-audit identity, JOD scale, or canonical stored values.
