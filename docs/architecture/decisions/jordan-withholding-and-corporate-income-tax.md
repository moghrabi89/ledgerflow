# Jordan ISTD supplier withholding tax (WHT) and corporate income tax (CIT) engine and governance

- **ID:** ADR-048
- **Status:** Accepted

## Context

LedgerFlow's shared tax engine (`ADR-026`) governs sales/value-added tax codes, effective-dated rate versions, tax periods, subledger reconciliation, and the fail-closed `PR-TAX` activation gate. Beyond indirect sales tax, Jordan entities regulated by the Income and Sales Tax Department (`JO-ISTD-TAX-LAWS`) must also administer two direct-tax workflows:

1. **Supplier Withholding Tax (WHT):** Withholding a governed percentage from eligible supplier payments, settling the net payable amount to the supplier, recognizing the withheld balance as a statutory tax liability, and tracking remittance to the tax authority.
2. **Corporate Income Tax (CIT) & National Contribution:** Computing annual taxable income from accounting profit before tax plus non-deductible expenses less tax-exempt income and eligible prior-year loss carryforwards, calculating corporate income tax and national contribution separately at governed sector rates, and netting advance tax payments and withholding tax credits to determine net tax payable or refundable.

In strict accordance with `ADR-021`, **zero** withholding tax rates, corporate income tax sector rates, national contribution percentages, or loss-carryforward limits may be hard-coded in domain logic, application services, or UI. Every statutory rate and parameter is governed effective-dated configuration attributed to an authoritative source reference and subject to the fail-closed `PR-TAX` professional review boundary prior to production activation.

## Decision

Jordan ISTD Supplier Withholding Tax (WHT) and Corporate Income Tax (CIT) are implemented as a pure, deterministic domain engine (`LedgerFlow.Domain.Taxes.WithholdingAndCorporateTaxEngine`) integrated with LedgerFlow's existing central financial posting boundary (`ADR-020`), `PR-TAX` activation gate (`ADR-026`), and additive persistence discipline (`ADR-032`).

### 1. Effective-Dated Zero-Hardcoded-Rate Rule Governance (`ADR-021`)

1. **Withholding Tax Rules (`WithholdingTaxRuleInput`):**
   - Each rule declares a canonical `Code`, bilingual names (`NameEn`, `NameAr`), `RatePercent` strictly in `(0, 100]`, inclusive `EffectiveFrom` date, optional inclusive `EffectiveTo` (`EffectiveTo >= EffectiveFrom` when specified), and a mandatory `AuthorityReference`.
   - No default or hard-coded withholding percentages exist in code.
2. **Corporate Income Tax Rules (`CorporateTaxRuleInput`):**
   - Each sector rule declares a canonical `Code`, `SectorName`, `TaxRatePercent` in `[0, 100]`, `NationalContributionRatePercent` in `[0, 100]`, `LossCarryforwardLimitYears >= 0`, inclusive `EffectiveFrom`, optional inclusive `EffectiveTo` (`EffectiveTo >= EffectiveFrom` when specified), and a mandatory `AuthorityReference`.
   - No default or hard-coded corporate tax or national contribution percentages exist in code.
3. **Historical reproducibility:**
   - Posted withholding transactions and corporate tax provisions snapshot the exact rule parameters and authority references applied so subsequent statutory rate updates never alter posted history (`ADR-007`, `ADR-021`).

### 2. Deterministic WHT & CIT Calculation Contracts

All monetary calculations use `decimal` arithmetic and the shared monetary rounding convention (`CurrencyRules.RoundMonetary` with `MidpointRounding.ToEven`, `ADR-011`, `ADR-025`) at the governed currency scale (`decimal(19,3)` for base JOD):

1. **Supplier Withholding Tax (`CalculateWithholding`):**
   - Validates `grossAmount > 0`, `ratePercent` in `(0, 100]`, and supported `currencyScale`.
   - Computes:
     - `WithheldAmount = RoundMonetary(grossAmount * ratePercent / 100m, currencyScale)`
     - `NetPayableAmount = grossAmount - WithheldAmount`
   - Enforces the exact conservation invariant `WithheldAmount + NetPayableAmount == GrossAmount` with zero rounding residual.
   - Lifecycle states (`WithholdingTaxTransactionStatus`): `Posted (1)`, `Reversed (2)`, `Remitted (3)`.
2. **Corporate Income Tax & National Contribution (`CalculateCorporateTax`):**
   - Validates non-negative `NonDeductibleExpenses`, `TaxExemptIncome`, `PriorLossCarryforwardApplied`, `AdvanceTaxPayments`, and `WithholdingTaxCredits`, rates in `[0, 100]`, and supported `CurrencyScale`. Negative `AccountingProfitBeforeTax` is permitted to represent loss years.
   - Computes:
     - `TaxableIncome = max(0, AccountingProfitBeforeTax + NonDeductibleExpenses - TaxExemptIncome - PriorLossCarryforwardApplied)`
     - `CorporateTaxAmount = RoundMonetary(TaxableIncome * TaxRatePercent / 100m, CurrencyScale)`
     - `NationalContributionAmount = RoundMonetary(TaxableIncome * NationalContributionRatePercent / 100m, CurrencyScale)`
     - `TotalTaxProvision = CorporateTaxAmount + NationalContributionAmount`
     - `NetTaxPayable = TotalTaxProvision - AdvanceTaxPayments - WithholdingTaxCredits`
   - In a loss year (`TaxableIncome == 0`), `CorporateTaxAmount`, `NationalContributionAmount`, and `TotalTaxProvision` are exactly `0`, while advance payments and withholding credits produce a negative `NetTaxPayable` representing refundable/creditable overpayment.
   - Lifecycle states (`CorporateTaxProvisionStatus`): `Draft (1)`, `Posted (2)`, `Reversed (3)`, `Filed (4)`.

### 3. Fail-Closed `PR-TAX` Activation Boundary

- Posting withholding tax transactions, remitting withheld tax, and posting or filing corporate tax provisions are gated by the existing fail-closed tax activation control (`TaxActivationRules`, `ADR-026`).
- Production activation requires current official `JO-ISTD-TAX-LAWS` authority verification and external `PR-TAX` professional review sign-off within the valid verification window. Missing, inactive, not-yet-verified, or expired activation blocks posting fail-closed.
- Software implementation does not constitute legal or statutory tax compliance; rates, sector classifications, deductibility rules, and loss-carryforward eligibility must be verified at `PR-TAX`.

### 4. Governed GL Posting, Reversal & Additive Persistence

- All financial effects reach the general ledger exclusively through the central posting pipeline (`ADR-005`, `ADR-020`) with `CommandExecution` idempotency (`ADR-013`), serializable transaction isolation, fiscal-period lock enforcement, and append-only audit logging (`ADR-012`).
- Posted WHT transactions and CIT provisions are immutable (`ADR-007`). Corrections occur only via governed reversal journals linked to the original transaction/provision; a reversed or remitted WHT transaction and a reversed or filed CIT provision cannot be reversed again.
- Persistence follows the additive schema discipline (`ADR-032`), introducing dedicated additive tables without altering pre-existing ledger tables (`acct.JournalEntry`, `acct.JournalEntryLine`, `acct.Account`, `acct.FiscalYear`) or weakening SQL Server storage-engine immutability triggers.

## Invariants

- **Zero hard-coded tax rates (`ADR-021`):** Neither WHT rates nor CIT / national contribution percentages are hard-coded in domain, application, or UI code.
- **Exact WHT conservation:** `WithheldAmount + NetPayableAmount == GrossAmount` holds exactly at the governed currency scale (`MidpointRounding.ToEven`).
- **Non-negative taxable income floor:** `TaxableIncome >= 0` always; loss years yield zero `CorporateTaxAmount`, zero `NationalContributionAmount`, and zero `TotalTaxProvision`.
- **No floating-point arithmetic:** `float` and `double` are prohibited in WHT and CIT calculations.
- **Posted immutability & reversal-only correction:** Posted WHT transactions and CIT provisions are never mutated; reversals link explicitly to the original record (`ADR-007`, `ADR-032`).
- **Fail-closed `PR-TAX` gate:** No production tax posting proceeds without active, unexpired authority and `PR-TAX` review evidence (`ADR-026`).

## Consequences

- Jordan entities can configure effective-dated supplier WHT rules and sector-specific CIT + national contribution rules without code edits when legislation changes.
- Supplier payment withholding, statutory remittance tracking, and year-end CIT provisioning reconcile cleanly to GL tax-control accounts through the central posting pipeline.
- **Local Windows 11 x64 LAN deployment constraints:** All WHT and CIT domain calculations, additive SQL Server persistence, central posting adapters, and API/Desktop workflows execute entirely on-premises on Windows 11 x64 LAN hosts with SQL Server 2025 Express (`ADR-004`), with zero cloud dependencies.

## Compliance with platform invariants

- **ADR-005 & ADR-020 (Ledger truth & central posting):** Every financial WHT and CIT posting produces balanced journal lines through the central posting boundary.
- **ADR-007 & ADR-032 (Posted immutability & SQL guards):** Reversals post mirrored entries; posted records and historical ledger lines are never modified.
- **ADR-011 & ADR-025 (JOD precision & rounding):** All monetary amounts round via `CurrencyRules.RoundMonetary` (`MidpointRounding.ToEven`) supporting `decimal(19,3)` base JOD precision.
- **ADR-013 & ADR-014 (Idempotency & retention):** Posting, remittance, and reversal commands enforce idempotency and retain full audit lineage.
- **ADR-017 (Responsibility-based naming):** All types, tables, endpoints, and documents use responsibility-based accounting names without planning identifiers.
- **ADR-021 & ADR-026 (Effective-dated regulated rules & `PR-TAX` gate):** Rates are effective-dated configuration attributed to official authority and gated by `PR-TAX`.
- **ADR-033 (Maintenance Mode):** Mutating WHT and CIT endpoints fail closed with HTTP `503` (`MAINTENANCE_MODE_ACTIVE`) during Maintenance Mode.

## Related requirements

- `ERP-003` (Tax Engine & Compliance), `ERP-005` (Financial Statements), `ERP-008` (Purchasing & Payables), `ERP-016` (Jordan Tax & E-Invoicing Readiness)
- `ADR-004`, `ADR-005`, `ADR-007`, `ADR-011`, `ADR-012`, `ADR-013`, `ADR-014`, `ADR-017`, `ADR-020`, `ADR-021`, `ADR-025`, `ADR-026`, `ADR-032`, `ADR-033`
- Authority reference: `JO-ISTD-TAX-LAWS`
- Professional review checkpoint: `PR-TAX`

## Verification

Automated domain, persistence, and API tests must verify:

1. `WithholdingAndCorporateTaxEngine.ValidateWithholdingRule` enforces non-empty code, bilingual names, authority reference, rate bounds `(0, 100]`, and effective-date ordering.
2. `WithholdingAndCorporateTaxEngine.CalculateWithholding` enforces JOD 3-decimal `MidpointRounding.ToEven` rounding, the exact `WithheldAmount + NetPayableAmount == GrossAmount` invariant, and fail-closed input bounds.
3. `WithholdingAndCorporateTaxEngine.ValidateCorporateTaxRule` enforces non-empty code, sector name, authority reference, `[0, 100]` rate bounds, non-negative loss carryforward limit, and effective-date ordering.
4. `WithholdingAndCorporateTaxEngine.CalculateCorporateTax` verifies positive taxable income with separate corporate tax and national contribution rounding, loss-year zero tax provision, loss carryforward application, advance payment and WHT credit netting (including refundable overpayment), and fail-closed validation of negative adjustments/credits or out-of-range rates.
5. Governance validation (`tools/validate_governance.py`) passes with `ADR-048` registered and accepted, while `PR-TAX` remains fail-closed.
