# FX Revaluation Lifecycle

## Purpose

Period-end foreign-currency revaluation preserves the existing Posted/Reversed Journal as financial truth while recording enough source state to prove which open FX facts were revalued, by which rate, and which Journal carried the accounting effect.

## Persistent source model

`acct.FxRevaluationRun` is company-scoped and stores the durable `RunKey`, revaluation/posting date, currency pair, rate and provenance, optional registered-rate link, configured unrealized gain/loss accounts, canonical request hash, lifecycle state and links to the posted FXR Journal and optional RX reversal Journal.

`acct.FxRevaluationLine` links each run to an existing `acct.JournalLineCurrencyFact`. It stores exposure kind, open transaction amount, prior base carrying amount, revalued base amount, signed gain/loss and whether that source effect is currently active.

These tables are source/evidence state. Debit and credit truth remains in `acct.JournalEntry` and `acct.JournalEntryLine`.

## Financial behavior

For a Receivable:
```text
signed unrealized gain/loss = revalued base amount - current base carrying amount
```

For a Payable:
```text
signed unrealized gain/loss = current base carrying amount - revalued base amount
```

Positive means Gain; negative means Loss. Each non-zero exposure produces an AR/AP control-account adjustment with the same Party/dimensions plus an offset to the configured unrealized gain or loss account. The resulting `FXR-*` Journal is balanced and Posted atomically.

A zero-difference run is persisted with `NoEffect` status and no Journal or sequence consumption.

## Idempotency and active-effect boundary

`core.CommandExecution` protects transport retry through CommandId + RequestHash. Revaluation additionally has a unique company-scoped `RunKey` so the same economic run cannot be repeated under another CommandId.

- same RunKey + same canonical material: return the existing committed result;
- same RunKey + changed material: reject;
- one source `JournalLineCurrencyFact` may have at most one active non-zero revaluation effect;
- a later revaluation of that source requires reversal of the prior effect first.

The active-effect rule is enforced both in application validation and through a filtered unique SQL index.

## Reversal

A Posted revaluation cannot be reversed through generic Journal reversal. The FX lifecycle calls the shared governed financial reversal primitive, which creates one exact-opposite `RX-*` Journal, records audit and CommandExecution evidence, marks the FX run Reversed and deactivates its lines in one Serializable transaction.

The original Posted FXR Journal is not edited or deleted.

## Migration and rollback

Migration `20261211210000_AddFxRevaluationLifecycle` is additive. It creates the two FX revaluation tables and expands governed document-type constraints to recognize FX revaluation as type 6. It does not recalculate historical Journal or currency facts.

Schema rollback drops only the FX revaluation lifecycle tables and restores the expanded type constraints. Financial-data rollback is not a mechanism for undoing a Posted revaluation; accounting reversal is the required financial correction path.
