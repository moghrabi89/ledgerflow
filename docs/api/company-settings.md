# Company and Accounting Settings API

The company boundary exposes the authenticated user's company profile and the accounting settings that are safe to manage as ordinary master data.

## Endpoints

```http
GET /api/v1/company
GET /api/v1/company/settings
PUT /api/v1/company/settings
GET /api/v1/system/version
```

All company endpoints are authenticated. Updating settings additionally requires the `Settings.Manage` permission. The same permission is checked at both the API authorization boundary and the application use case.

## Frozen monetary policy

LedgerFlow V1 uses:

```text
Base currency: JOD
Business precision: 3 decimal places
```

The settings update contract does not expose `BaseCurrencyCode` or `CurrencyScale`. An ordinary settings update therefore cannot reinterpret historical monetary values.

## Mutable settings

The update contract supports:

- default fiscal start month/day;
- retention-years configuration;
- legal-hold flag;
- soft-close flag;
- reversal-reason requirement;
- company time-zone identifier.

The retention period is an operational configuration value. It does not cause automatic deletion of posted accounting history.

## Concurrency

`CompanySettings` uses SQL Server `rowversion`. The API represents it as opaque Base64.

A caller must send the current `rowVersion` on `PUT /api/v1/company/settings`. A stale token returns:

```text
409 CONCURRENCY_CONFLICT
```

The client must reload the current settings before retrying.

## Audit integrity

A successful settings update writes `COMPANY_SETTINGS_CHANGED` to the append-only audit trail in the same EF Core `SaveChanges` transaction as the settings update. The audit event records the company, authenticated user, correlation identifier, timestamp, and before/after settings state.

A concurrency failure does not leave a successful settings audit event behind.

## Validation

Expected validation failures use RFC 9457-compatible Problem Details with:

```text
400 VALIDATION_FAILED
```

Validation includes fiscal start month/day, non-negative retention years, time-zone presence/length, and the required 8-byte rowversion token.


## Desktop administration workspace

The WPF Company Settings workspace reads the authenticated company profile and editable settings through the API boundary. It does not connect to SQL Server directly and it does not expose BaseCurrencyCode or CurrencyScale as editable values.

Saving retains the server-issued opaque rowVersion. Concurrency conflicts, authorization failures, and validation failures remain server-authoritative and are surfaced to the operator without silently overwriting newer state.
