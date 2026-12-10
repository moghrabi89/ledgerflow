# Bilingual Feature Localization Validation

## Purpose

This validation record governs migration of the existing LedgerFlow Desktop feature surface onto the shared Arabic/English localization boundary. It extends the runtime foundation rather than creating a feature-specific translation path.

## Implemented boundary

- current feature-view titles, labels, buttons, table headers and accessibility names use shared dynamic resources;
- current ViewModel status and validation summaries use the shared localization service instead of hard-coded user-facing strings;
- server exception details are not surfaced as raw localized UI fallbacks;
- dialog, confirmation and evidence-navigation messages use the shared resource catalog;
- canonical accounting and API values remain unchanged while their selectable display labels are localized;
- resource keys are parity-checked between en-US and ar-JO;
- format placeholders are parity-checked between cultures;
- all DynamicResource references are verified against the governed catalogs;
- a repository gate rejects new hard-coded visible XAML text, localized labels embedded in StringFormat, legacy status backing fields and hard-coded validation issue strings.

## Canonical-value boundary

Localized selection controls expose a separate display label while retaining the canonical value used by APIs and domain rules. Examples include account classes, Party types, organizational-dimension types, Journal type and Payment Method. Switching the UI culture must never change the canonical value submitted to the server.

## Controlled error presentation

Localized status and validation text uses stable resource keys. Raw exception messages are not used as ordinary user-facing fallback text. Correlation identifiers and stable problem codes remain support diagnostics and do not redefine server authority.

## Deferred boundaries

The following remain outside this increment and must not be claimed complete here:

- locale-aware date and number parse/format round trips;
- the governed Desktop-wide JOD presentation helper and its three-decimal round-trip tests;
- Arabic search normalization and search-behavior verification;
- keyboard-first navigation, focus-order and accessibility smoke paths;
- role-specific home-page behavior;
- bilingual financial print/export samples and configurable company presentation identity.

## Change boundary

This increment adds no database schema or migration, no functional product dependency, no accounting calculation path and no API contract relaxation. During exact-SHA CI, the existing transitive Microsoft.Bcl.Cryptography 10.0.15 dependency became blocked by a newly published High-severity NuGet advisory. The existing central transitive pinning policy was therefore used to pin Microsoft.Bcl.Cryptography 10.0.16, and the four affected package lock files were regenerated with the repository-pinned SDK. NuGet audit policy and NU1903-as-error were preserved; no vulnerability suppression or gate weakening was introduced. ADR-015 bilingual comparison semantics, ADR-024 shared localization, accounting invariants, privacy controls and document-evidence controls remain authoritative.
