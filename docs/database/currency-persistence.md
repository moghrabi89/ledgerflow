# Multi-currency persistence foundation

## Purpose

Foreign-currency evidence is stored without redefining the posted Journal as financial truth. The Jordan baseline remains JOD, while existing `JournalEntryLine.Debit` and `JournalEntryLine.Credit` continue to hold base-currency accounting amounts.

## Persistence model

### `acct.Currency`

Company-scoped currency master data stores the canonical three-letter uppercase code, business precision from zero through six decimal places, active state and rowversion. JOD is constrained to three-decimal precision.

The migration backfills each pre-existing company's configured base currency and scale.

### `acct.ExchangeRate`

The company-scoped rate registry stores transaction currency, base currency, `decimal(28,12)` rate, effective date, source/reference and rowversion.

The governing convention is:

```text
base amount = transaction amount × rate
```

Both currencies must exist for the same company. Equal transaction/base pairs and non-positive rates are rejected.

### `acct.JournalLineCurrencyFact`

A Journal line may have one additive FX evidence record containing original transaction currency and amount, base currency, governing rate, rate date, source/reference and an optional pointer to the registered rate.

This sidecar references the existing Journal line through the company-scoped `(CompanyId, Id)` key. It does not duplicate or replace the Journal debit/credit truth.

## Compatibility and rollback

The migration is additive and does not alter existing Journal tables or financial columns.

Upgrade from the integration-persistence baseline creates the three FX tables, backfills only configured company base currencies and leaves historical Journal rows untouched without fabricated FX facts.

Rollback removes only the three FX tables. Existing Journal data remains intact, and reapplication deterministically recreates the base-currency master rows.

## Deferred accounting effects

Realized gain/loss, partial and multi-payment settlement realization, period-end revaluation and revaluation reversal are intentionally outside this persistence increment. They remain later controlled accounting work and must post through the central financial command boundary.
