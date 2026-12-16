# FixedDocument Rendering Validation

## Purpose

This evidence covers the reusable WPF FixedDocument rendering and preview infrastructure. It deliberately remains separate from financial document/report templates, PDF export and reprint audit.

## Renderer boundary

The desktop renderer consumes presentation text and layout metadata only.

The accounting boundary remains:

```text
Server Query
→ immutable Print DTO
→ template adapter
→ PrintLayoutDocument
→ FixedDocumentRenderer
→ PrintPreviewHost
→ later Printer/PDF target
```

The renderer does not accept monetary `decimal` values, does not query accounting services and does not calculate balances, debit/credit totals or lifecycle state.

## Implemented behavior

- deterministic A4 Portrait and A4 Landscape page profiles;
- 12 mm baseline margins;
- repeated Company/report header;
- generated-at/generated-by/application-version footer;
- page numbering on every rendered page;
- REPRINT footer marker support without changing financial content;
- paragraph pagination without text trimming;
- table pagination with repeated column headers;
- safe wrapping for Arabic, English and mixed text;
- malformed table rows fail closed rather than dropping cells;
- reusable `PrintPreviewHost` backed by WPF `DocumentViewer`;
- shared `PrintStyles.xaml` preview/print resources.

## Automated Windows evidence

The API integration test project already targets `net11.0-windows` and references the Desktop project. Renderer tests execute on an STA thread and verify:

- multi-page FixedDocument creation;
- A4 page geometry;
- page-number footer continuity;
- Arabic and English preservation;
- exact preservation of a supplied `123.456 JOD` display value;
- no TextTrimming on rendered text;
- A4 Landscape rendering;
- preview host receives the exact FixedDocument instance;
- malformed table row shape is rejected.

## Downstream status

Receipt/Payment/Journal/Reversal and report template adapters are implemented downstream of this renderer. Printer submission and PDF export are validated separately in [Printer and PDF Delivery Validation](output-delivery-validation.md).

Persistent reprint audit remains later output work. PDF/A and PDF/UA conformance are not claimed.
