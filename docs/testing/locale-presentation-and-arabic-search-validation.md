# Locale Presentation, JOD and Arabic Search Validation

## Purpose

This P22 Batch 3 record governs locale-aware Arabic/English presentation without changing canonical accounting values or persisted bilingual business text.

## Locale boundary

- WPF Language is inherited from the shared runtime culture so binding-level number and date formatting follows the selected UI culture.
- CurrentCulture, CurrentUICulture and their default-thread counterparts move together when the runtime culture changes.
- Business dates use locale-aware short-date presentation while the API/domain boundary continues to exchange DateOnly/DateTime canonical values.
- Shared formatter/parser methods provide deterministic round-trip behavior for decimal and DateOnly values.
- Arabic-Indic decimal digits are accepted by the shared number parser.

## JOD boundary

- JOD presentation remains exactly three fractional digits.
- Financial bindings continue to use N3 and are guarded against N2 drift.
- Decimal values remain decimal values; localization never changes stored scale, posting rules or accounting equality.

## Arabic search boundary

- User search text is Unicode-normalized, trimmed, stripped of Arabic combining marks and tatweel, and maps common Arabic/Persian letter variants to a stable search form.
- Persisted NameAr/NameEn values are never rewritten by search normalization.
- SQL search uses a governed Arabic accent-insensitive search collation plus query-time Arabic letter normalization for human-name fields.
- Business codes retain their existing code semantics and are not rewritten.
- Account, Party and organizational-dimension persistence tests exercise Arabic variant/diacritic search against SQL Server.

## Explicit deferrals

Keyboard/focus/accessibility behavior, role-specific home pages, bilingual print/export templates and company presentation identity remain outside Batch 3 and belong to later P22 batches.

## Non-regression

No database migration, schema change, accounting calculation change, posting/reversal rule relaxation, privacy/security weakening, analyzer suppression or test-threshold reduction is introduced by this batch.
