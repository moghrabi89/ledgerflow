# Tax calculation and rate resolution are centralized, effective-dated and reproducible

- **ID:** ADR-026
- **Status:** Accepted

## Context

ADR-021 requires tax and other regulated parameters to be versioned, effective-dated and source-attributed. LedgerFlow now introduces the shared tax rules engine that later Purchasing, Sales, JoFotara, Treasury, Payroll and Close modules will consume. If each module calculated tax independently, inclusive/exclusive extraction, rounding, recoverability and credit-note behavior could diverge, and tax subledger totals would not reconcile reliably to the GL tax-control accounts.

No Jordan tax rate, treatment mapping or legal rounding rule is asserted by this decision. Rates and treatments are configuration data that must be loaded from current authority and professionally reviewed (PR-TAX) before production activation.

## Decision

Tax determination and calculation is one shared domain capability in `LedgerFlow.Domain.Taxes`.

### Tax code

A tax code has a canonical identity (1–20 uppercase ASCII letters, digits, hyphens or underscores) and three explicit classifications:

- flow direction: `Output` (supplies) or `Input` (purchases);
- treatment: `Standard`, `ZeroRated`, `Exempt`, `OutOfScope` or `Special`;
- supply location: `Domestic`, `Import` or `Export`.

`Standard` requires a rate greater than zero. `ZeroRated`, `Exempt` and `OutOfScope` require a zero rate. `Special` accepts any governed rate. Only `Standard` and `Special` bear tax. `OutOfScope` lines are calculated but are not reportable; every other treatment is reportable.

### Rate versions

A tax rate version records the owning tax code, a positive version number, an inclusive effective-from date, an optional inclusive effective-to date, a rate percentage, a recoverable percentage, a lifecycle status (`Draft`, `Active`, `Withdrawn`) and mandatory source/provenance with an optional source reference.

- Percentages are `decimal`, between 0 and 100, governed to four decimal places.
- Output tax cannot carry a recoverable percentage.
- Only `Active` versions are resolvable. `Draft` and `Withdrawn` versions are never applied.
- Active versions of one tax code must not overlap, including on a single shared boundary day, and must be numbered in effective-date order.
- Resolution fails closed when no active version is effective on the requested date, including before the first version and inside a gap.
- Superseded versions remain `Active` for their historical interval so prior calculations stay reproducible.

### Calculation

Calculation is per line and uses the currency business scale and the shared monetary rounding of ADR-025 (`MidpointRounding.ToEven`):

```text
Exclusive: net = amount;   tax = round(net × rate / 100);          gross = net + tax
Inclusive: gross = amount; tax = round(gross × rate / (100 + rate)); net = gross - tax
Input recoverable tax     = round(tax × recoverable% / 100)
Input non-recoverable tax = tax - recoverable tax
```

The derived component is always the difference of the two governed amounts, so `net + tax = gross` and `recoverable + non-recoverable = tax` hold exactly with no rounding residual. Document and report totals are the sum of line-rounded amounts.

The taxable amount is always positive and within currency precision. An adjustment declares its kind:

- `Original` uses the rate version effective on its own tax point and must not reference an earlier tax point;
- `Credit` and `Debit` must reference the original tax point, which may not follow the adjustment date, and reuse the rate version effective on that original date;
- `Credit` carries a negative signed effect; `Original` and `Debit` carry a positive signed effect.

A full credit of an original line therefore produces exactly zero net, tax, recoverable and non-recoverable totals for that code and version.

## Posting

Tax documents post through the shared financial posting primitives (CommandExecution idempotency, serializable transaction, governed document numbering with the `TX` prefix, period lock, audit) as JournalType and FinancialDocumentType `TaxDocument` (7):

- every tax-bearing source line posts its base amount to its own plain posting account and carries one `JournalLineTaxFact` with the exact rate version applied;
- output tax posts to the tax code's configured tax account; input tax posts only its recoverable part to that account, and non-recoverable input tax is capitalized into the base line;
- one counterparty line carries the gross document total, with Party validation for receivable/payable control accounts;
- a credit adjustment reverses every posting side; zero-rated and exempt lines carry tax evidence without a tax posting line;
- a tax-bearing line whose tax code has no configured tax account fails closed, and so does a document that a required dimension policy applies to, because tax documents do not yet carry dimension assignments;
- a tax document Journal cannot be reversed through the generic Journal reversal path.

## Compliance controls and reversal

Tax posting is gated by two fail-closed controls evaluated inside the posting transaction, after the accounting period check:

- **Activation gate.** A company posts tax only while it holds an active tax regime activation that records the tax authority reference and the PR-TAX professional review reference. The operation date (not the posting date) must lie inside the verified window `AuthorityVerifiedOn … ReviewValidUntil`, and that window may not exceed 366 days, so authority freshness must be renewed at least yearly. No activation, an inactive activation, a not-yet-effective or an expired verification all block posting.
- **Tax period.** The posting date must resolve to exactly one tax period, and that period must be `Open`. Tax periods do not overlap and are at most 366 days long. Their lifecycle is `Open → Closed → Open` (reopen for correction) and `Closed → Filed`; `Filed` is terminal. Every change is rowversion-checked and audited.

A posted tax document is reversed only through the governed tax-document reversal: it uses the shared reversal primitive with the `RX` prefix, posts into an open accounting period and an open tax period of the reversal date, copies every tax fact onto the mirrored reversal line with `ReversalOfTaxFactId` pointing to the original fact, and is idempotent per CommandId. A tax fact can be reversed at most once, and a reversal Journal cannot itself be reversed.

## Tax subledger

The tax subledger is reproduced from posted tax facts by Journal posting date, which is the basis it shares with the general ledger. Amounts are stored unsigned, so each fact's effect sign is `-1` for a credit adjustment and is inverted for a reversal. The subledger reports signed line effects, totals per tax code, output tax, recoverable input tax, non-recoverable input tax and the net tax payable (output tax minus recoverable input tax). It is reported in one currency and fails closed on a mixed-currency or out-of-range input.

## Ledger reconciliation and filing gate

The tax subledger is reconciled to the general ledger for every tax-control account configured on a tax code. Expected ledger activity follows from the posting side:

- an output tax fact moves its account by `−signed tax amount` net debit;
- an input tax fact moves its account by `+signed recoverable tax amount` net debit. Non-recoverable input tax is capitalized into the base line and never reaches the tax account.

Actual activity is the net debit of every posted Journal line on those accounts in the same posting-date range, from any source. A manual journal on a tax-control account therefore shows as a difference. Balance is exact: no tolerance.

A tax period can move to `Filed` only when the reconciliation over its date range is balanced. Otherwise the transition fails with `TAX_RECONCILIATION_UNBALANCED` and the period stays `Closed`. The check runs inside the serializable status-change transaction.

A generated property test composes random output and input documents of every adjustment kind and pricing basis, with and without reversal, and proves that they always reconcile. It also proves that a single 0.001 manual posting breaks the balance. Targeted mutants protect the output-side sign and the exact-balance rule.

## Invariants

- No tax percentage is hard-coded into UI or business logic; production rates are governed configuration.
- `float` and `double` are prohibited in tax arithmetic.
- A later rate version never changes the result of an earlier tax point or of an adjustment that references it.
- Tax effects reach the ledger only through the central financial posting boundary (ADR-020); this engine does not post.
- Production activation requires refreshed official authority and the PR-TAX professional checkpoint; the legal rounding convention is confirmed at that checkpoint.

## Consequences

- Purchasing, Sales, Payroll and Close inherit one calculation contract and one rounding behavior.
- Tax subledger totals can be reproduced exactly from line results and reconciled to GL tax-control accounts.
- A change in legally required rounding or treatment semantics is a governed change to this decision, its tests and its mutation gates.

## Related requirements

`ERP-003`, `ERP-004`, `ERP-016` and `ERP-005`.

## Verification

Domain tests cover canonical codes, percentage bounds and scale, treatment/rate consistency, output non-recoverability, inclusive effective boundaries, gaps, draft/withdrawn exclusion, overlap and ordering rejection, inclusive/exclusive results, midpoint rounding, recoverable splits, adjustment date rules and original-rate reuse. Generated property tests prove `net + tax = gross`, exact recoverable splits, bounded rounding drift and exact credit opposition. Targeted mutants protect the inclusive divisor, the effective-to boundary, the adjustment rate date, input recoverability direction and the overlap boundary.

Tax compliance controls are covered by domain tests for tax period bounds, overlap, transitions and posting resolution, activation validity and gate evaluation, and subledger signs, totals and fail-closed inputs; a generated property test proves that reversals always neutralize their original effect. Targeted mutants protect the reversal sign, the net-payable definition, the open-period requirement, the closed-before-filed transition and the expiry boundary. SQL Server tests prove the activation gate, the period lifecycle with audit, governed reversal with tax-evidence linkage and the subledger net effect end to end.
