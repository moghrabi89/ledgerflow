# Jordan Professional Review Pack

## Status

**Pending external professional review.** This pack is a release-readiness control, not a legal, tax, audit or statutory-compliance opinion.

LedgerFlow V1 may close engineering work when its technical gates pass, but it must not be marketed or contractually represented as “fully Jordan-compliant” until an appropriately qualified Jordan professional signs a deployment-specific review record.

## V1 scope presented to the reviewer

LedgerFlow V1 implements the accounting core: Manual Journal, Receipt Voucher, Payment Voucher, General Journal, General Ledger, Trial Balance, Party/account statements, AR/AP reconciliation, audit attribution, security controls, backup/restore and reporting/printing.

Sales and Purchase invoicing are **not** implemented in V1. Jordan National E-Invoicing is therefore an external/future integration boundary rather than a runtime-compliance claim.

## Current official-source baseline

The review pack intentionally preserves issues that require professional judgment instead of converting them into engineering assumptions.

1. **Income-tax retention.** The official Income Tax Law material currently published by ISTD includes a four-year books/records retention baseline, subject to the law’s detailed trigger and dispute rules.
2. **General-sales-tax retention.** The official General Sales Tax Law material currently published by ISTD includes a five-year books/records retention baseline. The reviewer must determine which obligations apply to the target entity and whether a longer practical/legal hold is required.
3. **Computerized records.** Official ISTD material permits computerized records subject to conditions around source/supporting documents and integrity of entered data. The reviewer must explicitly assess LedgerFlow’s editable Draft lifecycle versus immutable Posted/Reversed history.
4. **National E-Invoicing.** ISTD publishes a 2026 onboarding/integration guide and an active regulatory/guidance portal. V1 must not imply invoice-system compliance because invoice issuance and runtime integration are outside its scope.
5. **Company form.** CCD requirements vary with legal form. Financial-statement, auditor and filing duties must be evaluated against the exact target entity rather than assumed from a generic Jordan company profile.

The machine-readable source set is maintained in `professional-review-gate.json`.

## Mandatory review questions

### Entity and reporting profile

- What is the exact legal form, sector, tax registration profile and fiscal year of the deploying entity?
- Which accounting/financial-statement framework and audit/certification requirements apply to it?
- Are there sector-specific regulator or licensing rules beyond ISTD and CCD?

### Books, records and retention

- Which retention periods apply to the entity for income tax, general sales tax, companies law, contractual evidence and any dispute/legal hold?
- Is LedgerFlow’s no-automatic-purge approach acceptable as the default V1 control?
- What source/supporting documents must remain original, linked, printable or independently archived?

### Computerized-record integrity

- Does the professional interpretation of the applicable rules require stronger controls over editable Drafts, deleted Drafts, or pre-posting audit history?
- Is the Posted/Reversed immutability model sufficient for the entity’s books/records obligations?
- Is user attribution, timestamping and audit-event coverage sufficient, or is an additional electronic-signature/control requirement needed?

### National E-Invoicing

- Is the target entity required to issue or receive invoices through the National E-Invoicing System for the intended deployment?
- Because V1 does not implement Sales/Purchase invoicing, is the current scope acceptable only as an accounting ledger/subledger system?
- If invoice functionality is later added, what exact API, data, document, retention and security controls must be implemented before claiming compliance?
- Do current purchasing/expense-document rules create any workflow requirement for capturing or validating electronic-invoice references in V1?

### Operational controls

- Is Maker/Checker required for the target organization?
- Are binary attachments or document hashes required, or are external document references sufficient?
- What backup retention, off-site copy, restore frequency and evidentiary controls are required?
- Are there mandatory Arabic-language reports, signatures, approvals or print-layout expectations?

## Reviewer deliverable

The external reviewer should record:

- reviewer name and professional capacity;
- license/membership reference when applicable;
- target entity legal form and sector;
- tax registration profile and reviewed period;
- each mandatory review area as Accepted / Accepted with conditions / Change required / Not applicable;
- required product or operating-procedure changes;
- unresolved legal/tax questions requiring specialist counsel;
- conclusion on the exact compliance claims, if any, that may be made;
- review date and evidence reference.

A tax/accounting reviewer should not be treated as legal counsel for questions outside their competence; use the appropriate professional discipline when the claim requires it.

## Release decision rule

Until the sign-off record is completed:

- `review_status` remains `pending_external_professional_review`;
- `statutory_claim_allowed` remains `false`;
- CI must continue to fail if the review boundary is weakened or required review areas disappear;
- engineering may continue toward a release candidate, but **no statutory-compliance marketing claim is authorized**.
