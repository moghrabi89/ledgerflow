# Chart of Accounts API and Desktop Contract

LedgerFlow manages accounts as a company-scoped hierarchical master. The server remains authoritative for hierarchy validation, permissions, concurrency and audit.

## API surface

```http
GET  /api/v1/accounts
GET  /api/v1/accounts/tree
GET  /api/v1/accounts/{id}
POST /api/v1/accounts
PUT  /api/v1/accounts/{id}
POST /api/v1/accounts/{id}/deactivate
POST /api/v1/accounts/{id}/reactivate
```

There is deliberately no hard-delete endpoint.

## Permissions

```text
Accounts.View
Accounts.Create
Accounts.Edit
```

The API authorization policy and the application use case both enforce the applicable permission.

## Account model

The public contract uses stable string values:

```text
AccountClass:
Asset | Liability | Equity | Revenue | Expense

NormalBalance:
Debit | Credit

PartyRoleRequirement:
None | CustomerOrBoth | SupplierOrBoth | AnyParty

ControlAccountType:
None | AccountsReceivable | AccountsPayable
```

## Hierarchy invariants

- account code is unique within the company;
- parent must belong to the authenticated company;
- a posting account cannot have children;
- an account with children cannot be changed into a posting account;
- an account cannot become its own parent;
- moving an account beneath one of its descendants is rejected;
- tree reads detect a corrupt cycle or unresolved parent rather than silently returning a partial tree.

## Party and control-account flags

A control account must declare a control type and must require a Party dimension. A non-control account cannot retain a control type. Accounts that require a Party must declare a Party-role requirement, while accounts without Party tracking use `None`.

These master-data rules prepare the later posting kernel; they do not themselves post financial entries.

## Concurrency and audit

Mutable account updates use SQL Server `rowversion`, represented to clients as opaque Base64. A stale update returns:

```text
409 CONCURRENCY_CONFLICT
```

Account creation, changes, deactivation and reactivation write attributable audit events:

```text
ACCOUNT_CREATED
ACCOUNT_CHANGED
ACCOUNT_DEACTIVATED
ACCOUNT_REACTIVATED
```

The audit event and the successful account mutation are committed atomically. Account creation uses one explicit database transaction because the generated account identity is needed by its audit event.

## Historical protection

LedgerFlow exposes activation/deactivation instead of destructive deletion. Once an account is referenced by accounting history, database foreign-key ownership prevents physical deletion through normal persistence paths.

## WPF

The Desktop includes a Chart of Accounts workspace with:

- hierarchical tree presentation;
- create/edit account dialog;
- deactivate/reactivate actions;
- bilingual English/Arabic names;
- server-error status handling;
- typed account API client.

The account client accepts an access token through `SetAccessToken`. The current Desktop shell does not yet own a complete sign-in/session workflow; until that future workflow supplies a bearer credential, protected account calls are expected to be rejected by the server and shown as a UI status rather than treated as successful work.
