# Report Print Model Validation

## Scope

This evidence covers the immutable report-output snapshot foundation.

Implemented surfaces:

- General Journal print model
- General Ledger print model
- Trial Balance print model
- Account Statement print model
- Customer Statement print model
- Supplier Statement print model
- AR reconciliation print model
- AP reconciliation print model

## Integrity rules

- Report financial data is produced by the existing canonical reporting service.
- The output layer wraps that result with Company identity and generation context; it does not recompute accounting lines, balances or totals.
- Output fails closed if the Company profile is missing or the frozen monetary policy is not JOD with three-decimal business precision.
- Arabic and English text remain unchanged in the wrapped report model.
- `Reports.Print` is enforced independently from `Reports.View`.
- `Reports.Export` is registered as a distinct permission for the later export surface.

## Automated evidence

API integration tests verify:

- print-model totals equal the ordinary server report totals for the same filters;
- Arabic Account/Party names survive the output snapshot unchanged;
- Company context exposes JOD and currency scale 3;
- the generating authenticated UserId is captured;
- a principal with only `Reports.Print` can obtain a print model but cannot call the ordinary `Reports.View` endpoint;
- a principal without `Reports.Print` is rejected;
- all eight print-model routes are present in OpenAPI.

## Deliberately outside this evidence

This foundation does not claim execution of:

- WPF `FixedDocument` rendering;
- document/voucher print templates;
- physical-printer success/failure behavior;
- PDF export;
- reprint audit.

Those checks become executable only when their implementation surfaces exist. Physical printer and interactive WPF validation also require a suitable Windows workstation/printer environment and must not be represented as executed by connector-only validation.
