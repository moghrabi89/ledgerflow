# Audit Viewer

LedgerFlow exposes the application audit trail through one read-only company-scoped endpoint:

```http
GET /api/v1/audit
```

The endpoint requires the dedicated `Audit.View` permission. Authentication alone is not sufficient.

## Query controls

Supported filters are:

- `beforeId` for stable descending cursor pagination;
- `fromUtc` and `toUtc`;
- `userId`;
- `eventType`;
- `entityType`;
- `entityId`;
- `pageSize`, from 1 through 200.

Results are ordered by descending audit-event identity. The server always injects the authenticated Company scope; no CompanyId query parameter is accepted.

## Read-only boundary

The normal application surface intentionally exposes no POST, PUT, PATCH, or DELETE operation for audit events.

Audit storage remains append-only. The existing database application principal has SELECT and INSERT rights on the audit schema while UPDATE and DELETE are denied on `audit.AuditEvent`.

The viewer never exposes credentials, bearer tokens, or password hashes. Audit payload creation remains the responsibility of the originating transactional/security workflow.

## Desktop workspace

The WPF Audit workspace provides:

- event-type filtering;
- entity-type filtering;
- user filtering;
- cursor-based next-page navigation;
- read-only event grid;
- read-only Before/After JSON inspection.

Authorization remains server authoritative. Hiding or showing the desktop tab is not an authorization boundary.
