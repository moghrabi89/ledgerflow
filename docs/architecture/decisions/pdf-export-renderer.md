# PDF Export Renderer Decision

- **ID:** ADR-028
- **Status:** Accepted

## Acceptance note

Accepted for the accounting output implementation on 2026-12-07.

## Context

LedgerFlow requires PDF export from the same server-approved immutable output snapshot used for preview/printing. The renderer must not introduce a second accounting calculation path, and Arabic output must follow the already-validated WPF rendering path.

The project plan permits QuestPDF or another renderer only after license review remains acceptable.

## License review

QuestPDF licensing was reviewed against the vendor's current 2026 license material:

- Community License v3.0, effective 2026-07-06;
- free use is eligibility-based, including individuals and qualifying businesses below the stated USD 1,000,000 annual gross-revenue threshold;
- the Community License is source-available commercial licensing and is not an OSI-approved MIT-style license;
- entities that stop qualifying must transition to a paid license or stop using the library within the specified transition period.

Official references:

- https://www.questpdf.com/license/community.html
- https://www.questpdf.com/license/guide.html
- https://www.questpdf.com/pricing.html

LedgerFlow does not have a stable requirement that the future owning/operating entity will always satisfy the Community eligibility conditions. Adding that runtime dependency would therefore make deployment eligibility depend on changing organization facts.

## Decision

Do not add QuestPDF or another third-party PDF package for the V1 output pipeline.

Use the already-approved WPF FixedDocument as the single presentation source and export each rendered page into a PDF image XObject using a small project-owned writer:

```text
server-approved immutable model
→ template adapter
→ PrintLayoutDocument
→ FixedDocumentRenderer
→ exact FixedPage visuals
→ deterministic raster PDF writer
```

The writer:

- uses only platform/.NET libraries already available to the WPF application;
- renders pages through WPF before PDF encoding, preserving the same Arabic/mixed-text visual path as preview;
- embeds each page as DeviceRGB Flate-compressed raster content;
- preserves A4 Portrait/Landscape physical page dimensions;
- writes document title/company/trace identity metadata;
- writes to a temporary file and atomically replaces the requested destination only after successful completion;
- does not recalculate balances, totals or accounting state.

## Consequences

Benefits:

- no new package, lockfile, license-selection or activation dependency;
- same visual source as preview and printer workflow;
- deterministic and offline;
- Arabic shaping remains WPF's responsibility rather than a second renderer's;
- partial PDF failure does not destroy an existing destination file.

Tradeoffs:

- PDF pages are rasterized, so text is not selectable/searchable;
- file size can be larger than a vector/text PDF;
- PDF/A and PDF/UA conformance are not claimed;
- accessibility/tagged-PDF requirements would require a future reviewed renderer or a richer writer.

This tradeoff is accepted for LedgerFlow V1 because the V1 output baseline requires reliable accounting output, not archival/accessibility conformance.
