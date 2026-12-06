# Requirements Registry

| ID | Requirement | Verification expectation | Status |
|---|---|---|---|
| ACC-001 | Posted Journal balances | Unit + SQL integration + acceptance + reconciliation | Implemented for Manual Journal posting; application/API/SQL tests verify balanced posted effects and Posted-line projection |
| ACC-002 | Posted financial payload immutable | SQL/API mutation rejection | Implemented; posted mutation/discard is rejected and reversal preserves the original Journal payload and rowversion |
| ACC-003 | AR control line requires valid Party | Integration + acceptance | Implemented at application and persistence posting boundaries with same-company active Party-role validation |
| ACC-004 | AP control line requires valid Party | Integration + acceptance | Implemented at application and persistence posting boundaries with same-company active Party-role validation |
| ACC-005 | Locked period rejects posting/reversal | Integration + acceptance | Implemented; posting/reversal use the fiscal eligibility boundary and revalidate inside serializable persistence transactions |
| ACC-006 | Official business number allocated server-side and unique | Concurrency integration | Implemented; Serializable allocation with UPDLOCK/HOLDLOCK, database uniqueness and SQL concurrency stress proves unique contiguous JV numbering |
| ACC-007 | Voucher posts exactly one Journal | SQL integration | One-Journal uniqueness/link foundation implemented; posting workflow pending |
| ACC-008 | Reversal creates exact opposite accounting effect | Acceptance + journal comparison | Implemented; immutable-original reversal swaps debit/credit exactly, enforces one reversal in V1, allocates RX numbers and commits audit + durable command outcome atomically |
| ACC-009 | Reports derive from Posted Journal lines | Report integration | Journal source-of-truth persisted; reporting workflow pending |
| ACC-010 | JOD input/display policy is three decimals | Unit + API + DB + print | DB precision/JOD round-trip verified; API/UI/print pending |
| REL-001 | Lost response cannot duplicate financial posting | Fault-injection integration | Implemented; controlled post-commit response-loss injection recovers the durable original outcome with one command, one audit event and one consumed sequence value |
| REL-002 | Same CommandId with different payload is rejected | API/SQL integration | Implemented with versioned canonical request hashes, durable same-command recovery and stable COMMAND_ID_REUSE_MISMATCH rejection |
| REL-003 | Stale RowVersion is rejected | Concurrency integration | SQL/EF rowversion concurrency verified |
| SEC-001 | Protected API authenticated by default | API integration | Implemented and CI-verified with fallback authorization and anonymous rejection |
| SEC-002 | Permissions enforced server-side | API/application tests | Server-side permission requirement implemented and CI-verified; feature endpoints attach controlled permissions as they are introduced |
| AUD-001 | Posting commits attributable audit event | Same-transaction integration | Implemented; posting/reversal audit events commit in the same transaction as the financial effect and are absent after injected pre-commit rollback |
| API-001 | Expected API errors use RFC 9457-compatible Problem Details | Contract tests | Implemented / walking skeleton verified |
| API-002 | Native OpenAPI 3.2.0 output passes validation/diff; OAS 3.2.1 is reference | CI contract gate | Implemented / walking skeleton verified |
| CFG-001 | Company accounting policy is JOD with three-decimal business precision and is not mutable through ordinary settings updates | API + application tests | Company profile exposes the frozen policy; settings contract excludes monetary-policy mutation |
| CFG-002 | Company settings updates require optimistic concurrency and attributable audit | API + SQL integration | Base64 rowversion contract, stale-update conflict, and same-SaveChanges audit implemented |
| SEC-003 | Company settings mutation requires Settings.Manage at API and application boundaries | API + application tests | Defense-in-depth authorization implemented |
| COA-001 | Account hierarchy is company-scoped, acyclic and forbids posting accounts from owning children | Domain + application + API integration | Hierarchy validation and tree integrity implemented |
| COA-002 | Account control/Party flags remain internally consistent | Domain + application tests | Control accounts require Party tracking; non-control/Party-role consistency enforced |
| COA-003 | Account mutations use optimistic concurrency and attributable audit | API + SQL integration | Rowversion conflicts and account lifecycle audit implemented |
| COA-004 | Historical accounts are deactivated rather than destructively deleted | OpenAPI + SQL integration | No DELETE API; accounting-history FK blocks physical deletion |
| SEC-004 | Account view/create/edit permissions are enforced server-side | API + application tests | Accounts.View/Create/Edit enforced at policy and application boundaries |
| PRT-001 | PartyCode is unique per company and Party identity supports Customer/Supplier/Both | API + SQL integration | Company-scoped unique Party master implemented |
| PRT-002 | Default AR/AP accounts are same-company compatible control accounts | Application + API + SQL integration | Role/control/account-state validation plus composite-FK ownership implemented |
| PRT-003 | Inactive historical Parties remain visible and are not hard deleted | API + WPF + SQL integration | Search includes inactive history; no DELETE API; accounting-history FK blocks physical deletion |
| PRT-004 | Party mutations require rowversion and attributable audit | API + SQL integration | Update/state changes use Base64 rowversion and lifecycle audit events |
| SEC-005 | Party view/create/edit/deactivate permissions are enforced server-side | API + application tests | Parties.View/Create/Edit/Deactivate enforced at policy and application boundaries |
| CFG-003 | Fiscal years are company-scoped, non-overlapping and span twelve consecutive months | Domain + API + SQL integration | Creation validation, serializable overlap check and current-year uniqueness implemented |
| CFG-004 | Accounting periods are generated contiguously and posting dates resolve deterministically | Domain + application + SQL integration | Twelve-period generation and exactly-one eligibility resolver implemented |
| AUD-002 | Period lock/reopen changes are attributable and preserve reason/state evidence | API + SQL integration | PERIOD_LOCKED/PERIOD_REOPENED append-only audit implemented |
| SEC-006 | Fiscal structure, lock and reopen permissions are enforced server-side | API + application tests | Settings.Manage, Periods.Lock and Periods.Reopen boundaries implemented |
| DOC-001 | Material behavior/architecture change updates controlled docs/ADR | Review gate | Active |
