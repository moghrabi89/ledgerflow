# Requirements Registry

| ID | Requirement | Verification expectation | Status |
|---|---|---|---|
| ACC-001 | Posted Journal balances | Unit + SQL integration + acceptance + reconciliation | Persistence diagnostic/constraints ready; posting workflow pending |
| ACC-002 | Posted financial payload immutable | SQL/API mutation rejection | Audit append-only implemented; posted-financial guards pending posting workflow |
| ACC-003 | AR control line requires valid Party | Integration + acceptance | Persistence ownership/diagnostic ready; posting rule pending |
| ACC-004 | AP control line requires valid Party | Integration + acceptance | Persistence ownership/diagnostic ready; posting rule pending |
| ACC-005 | Locked period rejects posting/reversal | Integration + acceptance | Schema/state persisted; workflow enforcement pending |
| ACC-006 | Official business number allocated server-side and unique | Concurrency integration | Filtered uniqueness + sequence persistence implemented; allocator workflow pending |
| ACC-007 | Voucher posts exactly one Journal | SQL integration | One-Journal uniqueness/link foundation implemented; posting workflow pending |
| ACC-008 | Reversal creates exact opposite accounting effect | Acceptance + journal comparison | Persistence linkage implemented; reversal workflow pending |
| ACC-009 | Reports derive from Posted Journal lines | Report integration | Journal source-of-truth persisted; reporting workflow pending |
| ACC-010 | JOD input/display policy is three decimals | Unit + API + DB + print | DB precision/JOD round-trip verified; API/UI/print pending |
| REL-001 | Lost response cannot duplicate financial posting | Fault-injection integration | Durable CommandExecution boundary implemented; end-to-end retry workflow pending |
| REL-002 | Same CommandId with different payload is rejected | API/SQL integration | CommandId uniqueness + RequestHash persistence verified; API mismatch mapping pending |
| REL-003 | Stale RowVersion is rejected | Concurrency integration | SQL/EF rowversion concurrency verified |
| SEC-001 | Protected API authenticated by default | API integration | Implemented and CI-verified with fallback authorization and anonymous rejection |
| SEC-002 | Permissions enforced server-side | API/application tests | Server-side permission requirement implemented and CI-verified; feature endpoints attach controlled permissions as they are introduced |
| AUD-001 | Posting commits attributable audit event | Same-transaction integration | Append-only audit persistence implemented; same-transaction posting audit pending |
| API-001 | Expected API errors use RFC 9457-compatible Problem Details | Contract tests | Implemented / walking skeleton verified |
| API-002 | Native OpenAPI 3.2.0 output passes validation/diff; OAS 3.2.1 is reference | CI contract gate | Implemented / walking skeleton verified |
| DOC-001 | Material behavior/architecture change updates controlled docs/ADR | Review gate | Active |
