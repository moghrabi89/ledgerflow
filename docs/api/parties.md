# Parties API and Desktop Contract

LedgerFlow uses one company-scoped Party master for Customer, Supplier and Both identities. Party is the subledger identity used by later AR/AP posting workflows.

## API surface

```http
GET  /api/v1/parties
POST /api/v1/parties
PUT  /api/v1/parties/{id}
POST /api/v1/parties/{id}/deactivate
POST /api/v1/parties/{id}/reactivate
```

There is deliberately no Party hard-delete endpoint.

Search follows the controlled API contract:

```http
GET /api/v1/parties?type=Customer&search=noor&page=1&pageSize=100
```

Search does not silently remove inactive Parties. Historical identities remain visible.

## Permissions

```text
Parties.View
Parties.Create
Parties.Edit
Parties.Deactivate
```

Endpoint policies and application use cases both enforce the applicable permission. WPF command visibility is not an authorization boundary.

## Party types

```text
Customer
Supplier
Both
```

Customer/Both identities may use an AR default. Supplier/Both identities may use an AP default.

## Default account validation

When supplied, a default AR/AP account must:

- belong to the authenticated company;
- be active;
- be a posting account;
- be a control account;
- use the matching AccountsReceivable or AccountsPayable control type;
- require a Party dimension;
- use a compatible Party-role requirement.

A Customer cannot declare a default payable account. A Supplier cannot declare a default receivable account. Both may declare both defaults.

The database composite foreign keys independently reject cross-company default-account links.

## Concurrency and audit

All Party mutations use the SQL Server `rowversion` token represented to clients as Base64. Update, deactivate and reactivate require the current token.

A stale token returns:

```text
409 CONCURRENCY_CONFLICT
```

Successful mutations produce attributable audit events:

```text
PARTY_CREATED
PARTY_CHANGED
PARTY_DEACTIVATED
PARTY_REACTIVATED
```

## Historical protection

Deactivation is a lifecycle state, not deletion. Inactive Parties remain searchable for historical statement and audit workflows.

No application hard-delete route exists. Database relationships to accounting history use non-cascading foreign keys, so a Party referenced by accounting history cannot be physically removed through ordinary persistence.

## WPF

The Desktop Parties workspace provides:

- Customer/Supplier/Both filtering;
- text search;
- active and inactive historical rows;
- bilingual English/Arabic names;
- create/edit Party dialog;
- AR/AP default-account identifiers;
- deactivate/reactivate commands;
- server-error status handling;
- typed Party API client.

The current Desktop shell still relies on the future session/sign-in workflow to supply the bearer credential to protected typed API clients. Until that workflow is connected, protected calls are rejected by the server and represented as UI status rather than treated as successful work.
