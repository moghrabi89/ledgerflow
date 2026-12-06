# Requirements Registry

| ID | Requirement | Verification expectation | Status |
|---|---|---|---|
| ACC-001 | Posted Journal balances | Unit + SQL integration + acceptance + reconciliation | Planned |
| ACC-002 | Posted financial payload immutable | SQL/API mutation rejection | Planned |
| ACC-003 | AR control line requires valid Party | Integration + acceptance | Planned |
| ACC-004 | AP control line requires valid Party | Integration + acceptance | Planned |
| ACC-005 | Locked period rejects posting/reversal | Integration + acceptance | Planned |
| ACC-006 | Official business number allocated server-side and unique | Concurrency integration | Planned |
| ACC-007 | Voucher posts exactly one Journal | SQL integration | Planned |
| ACC-008 | Reversal creates exact opposite accounting effect | Acceptance + journal comparison | Planned |
| ACC-009 | Reports derive from Posted Journal lines | Report integration | Planned |
| ACC-010 | JOD input/display policy is three decimals | Unit + API + DB + print | Planned |
| REL-001 | Lost response cannot duplicate financial posting | Fault-injection integration | Planned |
| REL-002 | Same CommandId with different payload is rejected | API/SQL integration | Planned |
| REL-003 | Stale RowVersion is rejected | Concurrency integration | Planned |
| SEC-001 | Protected API authenticated by default | API integration | Planned |
| SEC-002 | Permissions enforced server-side | API/application tests | Planned |
| AUD-001 | Posting commits attributable audit event | Same-transaction integration | Planned |
| API-001 | Expected API errors use RFC 9457-compatible Problem Details | Contract tests | Implemented / P01 verified |
| API-002 | Native OpenAPI 3.2.0 output passes validation/diff; OAS 3.2.1 is reference | CI contract gate | Implemented / P01 verified |
| DOC-001 | Material behavior/architecture change updates controlled docs/ADR | Review gate | Active |
