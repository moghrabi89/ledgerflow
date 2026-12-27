# Fixed Assets Management API

## Purpose

The Fixed Assets Management surface exposes fixed asset category master administration with mandatory 6-account GL bindings, fixed asset capitalization with multi-currency FX conversion and optional parent-child componentization, period depreciation runs supporting `StraightLine` and `DecliningBalance` methods with mid-period pro-rata and salvage-floor capping, custody/location/dimension asset transfers, asset disposals (`Sale`, `Scrapping`, `Retirement`) with automated 4-leg derecognition and gain/loss recognition, Cost-Model impairment write-downs with recoverable headroom enforcement, atomic LIFO lifecycle event reversals, and Fixed Asset Register reporting with exact Asset-to-GL reconciliation proofs.

All double-entry capitalization, depreciation, disposal, impairment, and reversal journal postings, currency conversions, pro-rata calculations, salvage-floor caps, LIFO ordering guards, and Asset-to-GL reconciliation checks execute exclusively on the server through governed Financial Commands.

## Authorization

Dedicated `FixedAssets.*` permissions govern every route. Every route requires an authenticated user scoped to a company; an unauthenticated request returns `401` and a missing permission returns `403`.

| Permission | Routes |
| --- | --- |
| `FixedAssets.View` | `GET /categories`, `GET /categories/{id}`, `GET /assets`, `GET /assets/{id}`, `GET /assets/{id}/transfers`, `GET /depreciation-runs`, `GET /depreciation-runs/{id}`, `GET /disposals`, `GET /disposals/{id}`, `GET /impairments`, `GET /impairments/{id}`, `GET /register-report` |
| `FixedAssets.Categories.Manage` | `POST /categories` |
| `FixedAssets.Assets.Manage` | `POST /assets` |
| `FixedAssets.Depreciation.Run` | `POST /depreciation-runs` |
| `FixedAssets.Transfers.Manage` | `POST /assets/{id}/transfers` |
| `FixedAssets.Disposals.Post` | `POST /assets/{id}/dispose` |
| `FixedAssets.Impairments.Post` | `POST /assets/{id}/impair` |
| `FixedAssets.Reverse` | `POST /assets/{id}/reverse`, `POST /depreciation-runs/{id}/reverse`, `POST /disposals/{id}/reverse`, `POST /impairments/{id}/reverse` |

## Routes

```text
GET    /api/v1/fixed-assets/categories
GET    /api/v1/fixed-assets/categories/{id}
POST   /api/v1/fixed-assets/categories

GET    /api/v1/fixed-assets/assets[?categoryId=N][&status=...]
GET    /api/v1/fixed-assets/assets/{id}
POST   /api/v1/fixed-assets/assets
POST   /api/v1/fixed-assets/assets/{id}/reverse

GET    /api/v1/fixed-assets/assets/{id}/transfers
POST   /api/v1/fixed-assets/assets/{id}/transfers

GET    /api/v1/fixed-assets/depreciation-runs[?accountingPeriodId=N]
GET    /api/v1/fixed-assets/depreciation-runs/{id}
POST   /api/v1/fixed-assets/depreciation-runs
POST   /api/v1/fixed-assets/depreciation-runs/{id}/reverse

GET    /api/v1/fixed-assets/disposals[?fixedAssetId=N]
GET    /api/v1/fixed-assets/disposals/{id}
POST   /api/v1/fixed-assets/assets/{id}/dispose
POST   /api/v1/fixed-assets/disposals/{id}/reverse

GET    /api/v1/fixed-assets/impairments[?fixedAssetId=N]
GET    /api/v1/fixed-assets/impairments/{id}
POST   /api/v1/fixed-assets/assets/{id}/impair
POST   /api/v1/fixed-assets/impairments/{id}/reverse

GET    /api/v1/fixed-assets/register-report[?asOfDate=YYYY-MM-DD]
```

## Maintenance Mode Metadata

Every mutating Fixed Assets endpoint (`POST`) attaches `FinancialWriteMetadata.Instance` in ASP.NET Core endpoint metadata. While `Operations:MaintenanceMode` is enabled, `MaintenanceModeMiddleware` refuses all mutating Fixed Assets routes fail-closed with HTTP `503 Service Unavailable` and RFC 9457 error code `MAINTENANCE_MODE_ACTIVE`. Read-only `GET` queries (categories, assets, transfers, depreciation runs, disposals, impairments, and register reconciliation reports) remain available.

## Conventions

- All request and response contracts are immutable sealed records defined in `LedgerFlow.Contracts` (`FixedAssetsContracts.cs`) and published via OpenAPI 3.2.
- `RowVersion` is a Base64-encoded 8-byte SQL Server concurrency token returned on categories, fixed assets, depreciation runs, disposals, and impairments, and required on concurrency-sensitive mutations (`TransferFixedAssetRequest`, `DisposeFixedAssetRequest`, `ImpairFixedAssetRequest`, `ReverseFixedAssetEventRequest`).
- Financial posting and reversal commands (`CapitalizeFixedAssetRequest`, `RunPeriodDepreciationRequest`, `DisposeFixedAssetRequest`, `ImpairFixedAssetRequest`, `ReverseFixedAssetEventRequest`) accept a client-supplied `Guid CommandId` for idempotent Financial Command execution (ADR-013).
- Monetary amounts follow currency-specific decimal precision (`JOD` = 3 decimal places, `MidpointRounding.ToEven`). Foreign-currency capitalizations convert `AcquisitionCostTransaction` to `AcquisitionCostBase` at the validated acquisition exchange rate.
- Supported depreciation methods are `StraightLine` and `DecliningBalance`. `DecliningBalanceRatePercent` is required in `(0, 100]` for `DecliningBalance` and prohibited for `StraightLine`.
- Fixed asset lifecycle statuses are `Draft`, `Active`, `FullyDepreciated`, `Disposed`, and `Reversed`.
- Supported disposal kinds are `Sale`, `Scrapping`, and `Retirement`.

## Strict Cost-Model Baseline

1. **Historical Cost Carrying Basis:** Fixed assets are measured strictly under the IAS 16 Cost Model: historical acquisition cost in base currency less accumulated depreciation and accumulated impairment losses (`NetBookValueBase = AcquisitionCostBase - AccumulatedDepreciationBase`). Upward revaluation and revaluation reserves are explicitly out of scope and disallowed.
2. **Salvage Value Floor:** Neither periodic depreciation nor impairment may reduce an asset's `NetBookValueBase` below `SalvageValueBase`.
   - When an asset's in-service date falls after the start of an accounting period (`InServiceDate > PeriodStartDate`), depreciation is pro-rated by active calendar days in the period (`activeDays / totalPeriodDays`).
   - When the rounded periodic depreciation exceeds remaining depreciable headroom (`NetBookValue - SalvageValue`), or the period reaches or passes the end of useful life, depreciation absorbs the exact remaining headroom so the asset lands cleanly on `SalvageValueBase` with zero residual fils and transitions to `FullyDepreciated`.
3. **Impairment Recoverable Headroom:** An impairment write-down (`POST /api/v1/fixed-assets/assets/{id}/impair`) debits the category's `ImpairmentLossAccountId` and credits `AccumulatedDepreciationAccountId`. The impairment amount must be strictly positive and must not exceed `NetBookValueBase - SalvageValueBase`; exceeding recoverable headroom fails closed with `409 FA_IMPAIRMENT_EXCEEDS_RECOVERABLE_HEADROOM`.
4. **Componentization:** Assets may reference an existing active `ParentAssetId` within the same company to track separately depreciable components; self-referencing is rejected.

## LIFO Reversal Rules

1. **Strict LIFO Event Ordering:** Financial events on a fixed asset (capitalization, period depreciation runs, impairments, and disposals) must be reversed strictly in Last-In, First-Out (LIFO) chronological order:
   - A capitalization cannot be reversed while any non-reversed depreciation run line, impairment, or disposal exists for the asset.
   - A depreciation run or impairment cannot be reversed if a subsequent non-reversed depreciation run, impairment, or disposal exists for any affected asset.
   - Reversing a disposal restores the asset's pre-disposal carrying values and status (`Active` or `FullyDepreciated`); reversing an impairment or depreciation run restores prior accumulated depreciation, impairment totals, NBV, and status atomically.
   - Attempting an out-of-order reversal fails closed with `409 FA_LIFO_REVERSAL_REQUIRED`.
2. **Idempotent Single-Reversal Guard:** Attempting to reverse an already-reversed capitalization, depreciation run, impairment, or disposal fails closed with `409 FA_EVENT_ALREADY_REVERSED`.
3. **Dual Reversal Protection:** Direct generic journal reversal of any fixed-assets-owned journal is blocked fail-closed (`409 FA_DIRECT_JOURNAL_REVERSAL_BLOCKED`). All reversals must execute through the dedicated Fixed Assets reversal endpoints so subledger state and GL journals reverse atomically.

## Asset-to-GL Reconciliation Invariants

1. **Mandatory 6-Account Category GL Bindings:** Every asset category must bind to six active, posting GL accounts: Asset Cost (`AssetCostAccountId`), Accumulated Depreciation (`AccumulatedDepreciationAccountId`), Depreciation Expense (`DepreciationExpenseAccountId`), Disposal Gain (`DisposalGainAccountId`), Disposal Loss (`DisposalLossAccountId`), and Impairment Loss (`ImpairmentLossAccountId`).
2. **Atomic Subledger and GL Posting:** Capitalization, period depreciation runs, impairments, disposals, and reversals post their subledger records and balanced double-entry GL journals atomically within the same database transaction.
3. **4-Leg Disposal Balance Invariant:** Disposing an asset derecognizes gross `AcquisitionCostBase` (Credit) and `AccumulatedDepreciationBase` (Debit), debits `ProceedsAccountId` when `ProceedsBase > 0`, and recognizes `GainOrLossBase = ProceedsBase - NetBookValueBase` as either a Credit to `DisposalGainAccountId` (`GainOrLossBase > 0`) or a Debit to `DisposalLossAccountId` (`GainOrLossBase < 0`), guaranteeing `TotalDebitBase == TotalCreditBase`.
4. **One Active Depreciation Run per Period:** Posting a duplicate non-reversed depreciation run for the same accounting period fails closed with `409 FA_DUPLICATE_PERIOD_DEPRECIATION`.
5. **Exact Subledger-to-GL Reconciliation Proof:** `GET /api/v1/fixed-assets/register-report` reconciles subledger totals across all non-disposed, non-reversed assets against the posted GL control account balances:
   $$\text{CostDifferenceBase} = \text{SubledgerTotalCostBase} - \text{GlAssetCostBalanceBase} = 0$$
   $$\text{AccumulatedDepreciationDifferenceBase} = \text{SubledgerTotalAccumulatedDepreciationBase} - \text{GlAccumulatedDepreciationBalanceBase} = 0$$
   $$\text{NetBookValueDifferenceBase} = \text{SubledgerTotalNetBookValueBase} - (\text{GlAssetCostBalanceBase} - \text{GlAccumulatedDepreciationBalanceBase}) = 0$$
   `IsReconciled` is `true` if and only if all three differences equal `0m`.

## Fail-Closed Results (RFC 9457)

Error responses follow RFC 9457 Problem Details with `code`, `traceId`, `correlationId`, and `errors` where applicable.

| Condition | Status | `code` |
| --- | --- | --- |
| Validation failure or malformed request payload | 400 | `VALIDATION_FAILED` |
| Invalid category setup, useful life, declining balance rate, or inactive/non-posting GL account binding | 400 | `FA_INVALID_CATEGORY_SETUP` |
| Invalid asset acquisition dates, cost, salvage value, useful life, component parent, or dimensions | 400 | `FA_INVALID_ASSET_ACQUISITION` |
| Invalid FX conversion or exchange rate on foreign-currency asset capitalization | 400 | `FA_INVALID_CURRENCY_CONVERSION` |
| Invalid transfer status, date prior to in-service date, or no-op transfer with no dimension/location/custodian change | 400 | `FA_INVALID_ASSET_TRANSFER` |
| Invalid depreciation calculation input, period date range, or unsupported method | 400 | `FA_INVALID_DEPRECIATION_INPUT` |
| Invalid disposal status, date prior to in-service date, negative proceeds, or missing proceeds account | 400 | `FA_INVALID_DISPOSAL_INPUT` |
| Invalid impairment status or non-positive impairment amount | 400 | `FA_INVALID_IMPAIRMENT_INPUT` |
| Invalid reconciliation input or currency scale | 400 | `FA_INVALID_RECONCILIATION_INPUT` |
| Category, fixed asset, depreciation run, disposal, or impairment not found | 404 | `RESOURCE_NOT_FOUND` |
| Impairment amount exceeds recoverable headroom above salvage value (`NetBookValue - SalvageValue`) | 409 | `FA_IMPAIRMENT_EXCEEDS_RECOVERABLE_HEADROOM` |
| Non-reversed depreciation run already exists for the target accounting period | 409 | `FA_DUPLICATE_PERIOD_DEPRECIATION` |
| Reversal attempted out of strict LIFO chronological order | 409 | `FA_LIFO_REVERSAL_REQUIRED` |
| Reversal attempted on an already-reversed capitalization, depreciation run, disposal, or impairment | 409 | `FA_EVENT_ALREADY_REVERSED` |
| Direct generic journal reversal attempted on a fixed-assets-owned journal | 409 | `FA_DIRECT_JOURNAL_REVERSAL_BLOCKED` |
| Stale `RowVersion` concurrency token | 409 | `CONCURRENCY_CONFLICT` |
| Mutating request received while Maintenance Mode is active | 503 | `MAINTENANCE_MODE_ACTIVE` |
