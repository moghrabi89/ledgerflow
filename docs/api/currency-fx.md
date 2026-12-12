# Currency and FX Administration API

## Purpose

The Currency/FX surface exposes the P24 currency master, exchange-rate registry and governed revaluation lifecycle without creating a second ledger or a manual source-selection mechanism.

Posted/Reversed Journal remains the financial source of truth.

## Authorization

Dedicated permissions are used instead of broad `Settings.Manage` or `Journal.Post`:

- `Currencies.View`
- `Currencies.Manage`
- `Fx.Revaluation.View`
- `Fx.Revaluation.Post`
- `Fx.Revaluation.Reverse`

Authorization is enforced at the API policy and application-service boundaries.

## Currency routes

```text
GET  /api/v1/currencies
POST /api/v1/currencies
PUT  /api/v1/currencies/{code}/state
```

Currency codes are canonical three-letter uppercase codes. Precision is governed at creation and is not editable afterward. Currency records are not deleted. State changes require SQL Server rowversion concurrency. The authenticated company's base currency cannot be deactivated.

JOD remains the Jordan baseline at three decimal places.

## Exchange-rate routes

```text
GET  /api/v1/exchange-rates
POST /api/v1/exchange-rates
```

Rates are append-only and retain effective date, source and optional source reference.

The provenance identity is company + transaction currency + base currency + effective date + source + source reference.

- identical identity and identical rate: idempotent replay returns the existing record;
- identical identity with different rate: conflict;
- update/delete routes are intentionally absent.

The base currency must match the company base currency and both currencies must be active.

## Revaluation routes

```text
GET  /api/v1/fx/revaluations
GET  /api/v1/fx/revaluations/{runId}
POST /api/v1/fx/revaluations
POST /api/v1/fx/revaluations/{runId}/reverse
```

The post route delegates to the governed P24 revaluation engine. It preserves CommandId/RequestHash transport idempotency, RunKey economic idempotency, period locking, source-fact validation, one-active-effect protection and canonical FXR Journal posting.

The reversal route delegates to the governed revaluation reversal lifecycle and creates the exact-opposite RX Journal rather than mutating the original.

## Desktop boundary

The WPF administration view provides:

- currency creation and active-state administration;
- exchange-rate recording and history;
- revaluation history;
- reversal of a Posted revaluation.

The Desktop does **not** expose a manual revaluation form asking an accountant for internal `JournalLineCurrencyFactId` values. Open exposure discovery belongs to future AR/AP/Treasury source modules, which will call the same governed POST route with source-owned exposure evidence.

The current Desktop shell's existing authentication/session limitation remains unchanged; this batch does not claim a new sign-in/session implementation.
