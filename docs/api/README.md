# API

The API is the authoritative application boundary between WPF and accounting data. The baseline requires versioned routes, authenticated-by-default protected endpoints, server-side authorization, RFC 9457-compatible problem details, correlation identifiers and native ASP.NET Core OpenAPI generation.

Implemented contracts:

- [Company and accounting settings](company-settings.md)
- [System health and version](system-health.md)
- [Security administration](security-administration.md)
- [Audit viewer](audit-viewer.md)
- [Chart of Accounts](accounts.md)
- [Parties](parties.md)
- [Fiscal years and accounting periods](fiscal-periods.md)
- [Currency and FX administration](currency-fx.md)
- [Tax engine](tax.md)
- [Purchasing and payables](purchasing.md)
- [Financial reports](reports.md)
- [Accounting document output](accounting-output.md)
- [Workflow approvals](workflow-approvals.md)

## Persistent output audit

Official Voucher/Journal delivery confirmation is documented in [Accounting Document Output API](accounting-output.md), including the `/api/v1/output-audit/*` routes, stable DeliveryId idempotency, reprint classification and PDF artifact SHA-256 evidence.

- [Application release evidence](application-releases.md)

ERP contract evolution and external adapter boundaries are governed by [ERP API & Integration Contracts](erp-api-integration-contracts.md).
