# Company Settings and System Health Validation

This validation checkpoint covers the Company Settings and Health/Version work completed on the P11 validation branch.

## Company settings evidence

- Existing server-authoritative Settings.Manage authorization remains enforced at API and application boundaries.
- Existing SQL rowversion optimistic concurrency remains unchanged.
- Existing COMPANY_SETTINGS_CHANGED append-only audit remains in the same SaveChanges transaction.
- The WPF Company Settings workspace loads the authenticated company profile and mutable settings through the API only.
- Save preserves the opaque rowversion token and does not expose BaseCurrencyCode or CurrencyScale as mutable fields.
- Desktop ViewModel tests cover load, local numeric validation, successful save/rowversion refresh, and rejected server operations.

## Health and compatibility evidence

- /health/live is process-only and returns a minimal anonymous status.
- /health/ready checks database reachability and EF migration compatibility.
- Unconfigured or unavailable persistence returns HTTP 503 NotReady without infrastructure details.
- A migrated SQL Server test database returns Ready with expected and applied schema versions matching.
- /api/v1/system/version is authenticated and exposes expected/applied schema compatibility.
- Desktop compatibility rejects API-major and schema mismatches.
- CI runtime smoke starts on liveness and explicitly verifies that a database-less runtime fails readiness closed.

## Persistence impact

No schema migration is introduced by this batch. The readiness probe reads EF migration metadata only.

## Environment note

The connected execution environment does not provide the project .NET SDK. Executable build, analyzer, Windows/WPF, API and SQL validation is therefore delegated to GitHub Actions. No local dotnet execution is claimed.
