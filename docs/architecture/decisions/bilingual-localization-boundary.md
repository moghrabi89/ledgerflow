# Arabic and English localization is a shared platform boundary

- **ID:** ADR-024
- **Status:** Accepted

## Context

LedgerFlow is intended for the Jordan market and later ERP screens must not implement Arabic/English behavior independently. Localization must preserve canonical accounting values while supporting real RTL/LTR interaction, Arabic search behavior and bilingual output.

ADR-015 already governs database comparison semantics for Arabic/English human-language text and invariant codes.

## Decision

Arabic/English localization is a shared platform capability inherited by later feature modules.

User-visible product text is resource-based. Feature views/ViewModels do not hard-code user-visible strings except approved technical diagnostics.

The localization boundary provides:

- Arabic and English resources;
- runtime language selection where feasible;
- real RTL/LTR layout behavior;
- Arabic search normalization consistent with governed text semantics;
- keyboard-first accounting navigation and accessible focus order;
- consistent validation summaries;
- locale-aware date/number presentation while storing canonical values;
- JOD three-decimal presentation where JOD is displayed;
- bilingual financial/report print and export output;
- configurable company presentation data without redefining accounting identity.

Storage, APIs and financial calculations continue to use canonical values; locale affects presentation/input parsing under tested rules, not accounting meaning.

## Invariants

- ADR-015 bilingual collation/comparison semantics remain in force.
- Invariant codes retain deterministic canonical comparison rules.
- No locale may change stored monetary meaning, Journal balance or business precision.
- Later modules inherit the shared localization system rather than creating private translation mechanisms.
- Bilingual output must remain traceable to the same underlying financial/report data.

## Consequences

- New modules add resources and layouts to one platform localization contract.
- RTL/LTR and print/export behavior become reusable acceptance concerns.
- Localized parsing/formatting requires round-trip tests to prevent value drift.
- Search behavior must remain consistent with the approved Arabic/English comparison semantics.

## Related requirements

`ERP-023` directly, with inherited UX impact across all user-facing ERP additions and reporting/printing requirements.

## Verification

Tests cover resource completeness, missing-resource detection, Arabic Unicode/search behavior, format/parse round-trips, RTL critical views, keyboard navigation smoke paths and bilingual print/export samples without changing canonical stored values.
