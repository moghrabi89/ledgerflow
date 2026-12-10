# Bilingual UX Foundation Validation

## Purpose

This validation record defines the first controlled implementation boundary for the shared Arabic/English Desktop localization platform. It extends the resource seed already established by the global frontend-quality gate without creating a second localization mechanism.

## Implemented boundary

- one shared localization service owns the supported UI cultures `en-US` and `ar-JO`;
- the default culture is configuration-driven and defaults to `en-US`;
- runtime culture changes replace the application resource dictionary instead of rebuilding views;
- the shell binds its layout direction to the active culture so Arabic is right-to-left and English is left-to-right;
- shell language controls are themselves resource-based;
- unsupported cultures fail closed instead of silently falling back;
- the frontend-quality validator checks culture/catalog parity, resource completeness, runtime-switch wiring, direction binding and executable localization tests;
- canonical API, persistence and financial values are unchanged.

## Automated evidence

The executable test surface covers:

- canonicalization of supported culture names;
- English left-to-right resource selection;
- Arabic right-to-left resource selection;
- unsupported-culture rejection;
- idempotent same-culture selection;
- shell ViewModel direction updates after runtime switching.

The repository frontend-quality gate additionally validates both catalogs and the application wiring.

## Deferred boundaries

The following remain intentionally outside this foundation increment and must be completed before bilingual UX closure:

- migration of all current feature views and ViewModels away from hard-coded user-visible strings;
- localized validation summaries;
- locale-aware date and number parse/format round trips;
- governed three-decimal JOD presentation across the Desktop;
- Arabic search normalization and search-behavior tests;
- keyboard-first navigation, accountant shortcuts and accessible focus-order review;
- role-specific home-page behavior;
- bilingual financial/report print and export samples;
- configurable company presentation header, logo and tax identifiers;
- interactive Windows visual review of representative RTL critical views.

## Change boundary

This increment adds no database schema, migration, NuGet dependency, package lock change, accounting rule, API contract or authorization relaxation. Existing ADR-015 comparison semantics, ADR-024 localization invariants, financial source-of-truth rules, privacy controls and document-evidence controls remain authoritative.
