# API

The API is the authoritative application boundary between WPF and accounting data. The baseline requires versioned routes, authenticated-by-default protected endpoints, server-side authorization, RFC 9457-compatible problem details, correlation identifiers and native ASP.NET Core OpenAPI generation.

Implemented contracts:

- [Company and accounting settings](company-settings.md)
- [Chart of Accounts](accounts.md)
- [Parties](parties.md)
- [Fiscal years and accounting periods](fiscal-periods.md)
- [Financial reports](reports.md)
