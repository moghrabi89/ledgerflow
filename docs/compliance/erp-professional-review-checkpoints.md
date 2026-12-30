# ERP Professional Review Checkpoints

## Boundary

The existing owner-attested external professional review covers the closed V1 accounting-core release scope. It does **not** automatically authorize future ERP tax, invoicing, payroll, privacy or IFRS claims.

P16 establishes the checkpoints; later owning stages must satisfy the applicable checkpoint before production activation or a market-facing claim.

## Checkpoints

| Checkpoint | Trigger | Required professional scope | Gate state at P16 |
|---|---|---|---|
| PR-TAX | Jordan tax-rule configuration activated | qualified Jordan tax/accounting professional; legal counsel where interpretation exceeds tax/accounting competence | REQUIRED BEFORE PRODUCTION ACTIVATION — technical implementation complete; production activation/claim remains gated on signed professional review |
| PR-EINV | JoFotara production adapter activated or e-invoicing compliance claimed | qualified Jordan tax/e-invoicing reviewer; technical contract evidence | REQUIRED BEFORE PRODUCTION ACTIVATION — technical implementation complete; production activation/claim remains gated on signed professional review |
| PR-IFRS | IFRS-sensitive statement/policy mapping used for production claim | qualified accounting/audit professional appropriate to target entity/regulator | REQUIRED BEFORE PRODUCTION ACTIVATION — technical implementation complete; production activation/claim remains gated on signed professional review |
| PR-PAYROLL | payroll statutory/social-security/withholding configuration activated | qualified payroll/tax/social-security professional; privacy/legal review for personal-data handling | REQUIRED BEFORE PRODUCTION ACTIVATION — ERP-016 technical implementation complete; statutory production activation remains fail-closed pending signed PR-PAYROLL & PR-PRIVACY professional review |
| PR-PRIVACY | production processing of expanded personal/sensitive data or PDPL compliance claim | qualified Jordan privacy/legal reviewer; DPO/DPIA review where applicable | REQUIRED BEFORE PRODUCTION ACTIVATION — technical implementation complete; production activation/claim remains gated on signed professional review |
| PR-MARKET | final Jordan market-ready release claim | integrated accounting/tax/legal/privacy review appropriate to exact product claims and target deployment profiles | REQUIRED AT MARKET-READY RELEASE |

## Required evidence record

Each completed checkpoint records:

- reviewer professional capacity and evidence reference;
- target entity/legal form/sector or explicit product-profile scope;
- authority sources and verification dates;
- reviewed configuration/contract/policy version;
- Accepted / Accepted with conditions / Change required / Not applicable;
- required changes and residual risks;
- authorized claim scope;
- review date and expiry/re-review trigger.

Reviewer identity can be retained outside the public repository when confidentiality requires, but the evidence class and decision must be durable and auditable.

## Claim control

A completed technical implementation without its applicable checkpoint may be described only in technical terms. It must not be marketed as legally/tax/statutorily compliant or IFRS-certified.

A prior review cannot be reused after a material authority/configuration/contract change without explicit confirmation that the changed scope remains covered.
