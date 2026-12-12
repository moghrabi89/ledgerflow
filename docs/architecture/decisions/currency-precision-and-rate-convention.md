# Currency precision and FX rate convention are centralized and provenance-preserving

- **ID:** ADR-025
- **Status:** Accepted

## Context

LedgerFlow is adding foreign-currency transaction support while the Jordan deployment baseline remains JOD. The existing accounting kernel stores and posts base-currency debit/credit amounts and treats Posted/Reversed Journal history as financial truth. Foreign-currency support must therefore preserve original transaction facts without creating a competing ledger or allowing rate/rounding behavior to vary by module.

## Decision

Currency and exchange-rate arithmetic is a shared domain capability inherited by every later ERP module.

Currency codes are canonical three-letter uppercase ASCII identifiers. Each currency carries an explicit business scale from zero through six decimal places. JOD remains fixed at three-decimal business precision for the Jordan baseline.

An exchange-rate quote uses one unambiguous convention:

```text
base-currency amount = transaction-currency amount × quoted rate
```

The quoted rate therefore means **base-currency units per one transaction-currency unit**.

Exchange rates:

- use `decimal` only; `float` and `double` are prohibited for financial arithmetic;
- must be positive;
- are governed to at most twelve decimal places;
- carry an effective date and source/provenance;
- may carry a source reference for evidence traceability;
- preserve the original quote used for an accounting event.

Monetary rounding is centralized on `MidpointRounding.ToEven`. Conversion rounds only at the target currency's governed business scale. Rate inversion is explicit, preserves provenance and is rounded to the governed twelve-decimal rate precision. An inverted rate that would round to zero is rejected.

The current Jordan product baseline continues to post JOD base-currency amounts through the existing central financial posting boundary. Transaction-currency amount and governing rate are additive source facts; they do not replace Journal debit/credit truth.

### Realized settlement arithmetic

Realized FX is evaluated against the carrying amount released by each settlement leg, not by mutating the original posted amount.

For a receivable settlement:

```text
realized gain/loss = settlement base amount - carrying base amount released
```

For a payable settlement:

```text
realized gain/loss = carrying base amount released - settlement base amount
```

A positive signed amount therefore means Gain and a negative signed amount means Loss for both exposure types.

Partial settlements release the proportional original base carrying amount at governed base-currency precision. The final settlement leg releases the exact remaining base carrying amount rather than recomputing a rounded proportion, so cumulative rounding cannot leave an artificial residual. Settlement identities must be unique within an evaluation, cumulative transaction-currency settlements may not exceed the original exposure, settlement legs are chronological, and a settlement may not use a future-dated rate.

## Invariants

- Posted/Reversed Journal history remains the financial source of truth.
- JOD business precision remains three decimals.
- No feature module may define a private rate convention or private monetary rounding rule.
- No foreign-currency operation may use binary floating-point arithmetic for accounting amounts or rates.
- Original transaction currency, amount, rate, rate date and rate provenance must remain attributable to the accounting event once persistence is introduced.
- Reversals and revaluation/realization flows must use governed financial commands and cannot mutate posted history in place.
- Realization arithmetic must reconcile released carrying amount to the original recognized base carrying amount when an exposure is fully settled.
- Receivable and payable realization use opposite signed gain/loss direction for identical settlement economics.
- The final settlement leg must absorb any governed rounding residual in carrying-value allocation.
- Period-end revaluation uses the same governed quote convention against the current open transaction amount and its current base carrying amount.
- A Receivable revaluation gain/loss is revalued base less carrying base; a Payable uses the opposite sign. Positive means Gain, negative means Loss.
- Gross gains and losses remain attributable by exposure; the engine does not silently net away source-level direction.
- A source FX fact may have at most one active revaluation effect. A later revaluation of the same exposure requires reversal of the prior effect first.
- Revaluation uses both CommandId/RequestHash and a company-scoped RunKey. Identical RunKey/material recovers the existing result even under a new CommandId; changed material under the same RunKey is rejected.
- A zero-difference revaluation is persisted as NoEffect without fabricating a zero-value Journal.
- Posted revaluation Journals are reversed only through the FX revaluation lifecycle, producing one exact-opposite RX Journal; direct generic Journal reversal is rejected.

## Consequences

- Persistence must store enough source facts to reproduce the base-currency result without relying on a mutable current-rate table.
- Purchasing, Sales, Treasury, Inventory, Fixed Assets, Payroll and Closing will inherit one rate convention.
- Realized gain/loss arithmetic is a shared domain capability; source modules map its result through the central posting boundary when their settlement modules are introduced.
- Period-end revaluation is a governed source transaction linked to the canonical Journal. Its source run and lines preserve quote provenance, carrying values and source-fact attribution without becoming a competing ledger.
- API and Desktop layers must display/parse currency-specific precision without changing canonical stored values.
- Mutation and property-style tests must protect rate precision and rounding semantics.

## Related requirements

`ERP-010` directly, with downstream dependency impact on `ERP-001`, `ERP-002`, `ERP-007`, `ERP-008`, `ERP-009`, `ERP-017` and close/reporting requirements.

## Verification

Domain tests cover canonical codes, JOD precision, quote validity, source provenance, rate inversion, midpoint rounding, currency-scale boundaries, pair mismatch, generated conversion cases, partial settlement, multi-payment realization, residual carrying-value allocation, duplicate/over-settlement rejection and receivable/payable gain-loss direction. Accounting acceptance tests reconcile released carrying value to settlement base value plus signed realized gain/loss. SQL integration tests additionally prove period-end FXR posting, business RunKey idempotency across distinct CommandIds, locked-period rollback, NoEffect persistence, direct-reversal rejection and exact RX reversal. The targeted mutation gate protects exchange-rate precision, monetary rounding, realization direction, final-leg residual handling and revaluation direction/date boundaries.


## Administrative surface boundary

Currency and FX administration is exposed through dedicated permissions rather than broad settings or journal permissions. Currency precision is immutable after creation; an existing currency is never deleted, only activated or deactivated with rowversion concurrency, and the company base currency cannot be deactivated. Exchange-rate records are append-only: the same company/pair/date/source/reference identity with the same rate is an idempotent replay, while changed rate material under that identity is rejected.

The API exposes the governed period-end revaluation command for owning source modules, plus read/reversal operations. The WPF administration view deliberately does not ask a user for internal JournalLineCurrencyFact identifiers. Until AR/AP/Treasury owns open-exposure discovery, manual internal-ID entry would create an unsafe source-selection surface.
