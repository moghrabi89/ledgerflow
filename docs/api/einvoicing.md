# Jordan E-Invoicing (JoFotara) API

## Purpose

The e-invoicing surface exposes Jordan ISTD JoFotara configuration, production activation governance, UBL 2.1 invoice and credit-note submission, readback reconciliation, and safe resubmission over HTTP. All cryptographic payload hashing, credential resolution, outbox dispatch, and ledger/document guards remain on the server; the API never exposes raw credentials and never bypasses posted customer document immutability.

## Authorization

Dedicated `EInvoicing.*` permissions govern every route. Every route requires an authenticated user; an unauthenticated request returns `401` and a missing permission returns `403`.

| Permission | Routes |
| --- | --- |
| `EInvoicing.View` | `GET /config`, `GET /submissions`, `GET /submissions/{id}` |
| `EInvoicing.Configure` | `PUT /config` |
| `EInvoicing.Activate` | `POST /config/activate-production` |
| `EInvoicing.Submit` | `POST /submissions`, `POST /submissions/{id}/reconcile` |
| `EInvoicing.Resubmit` | `POST /submissions/{id}/resubmit` |

## Routes

```text
GET  /api/v1/einvoicing/config
PUT  /api/v1/einvoicing/config
POST /api/v1/einvoicing/config/activate-production

GET  /api/v1/einvoicing/submissions?page=1&pageSize=25[&status=...][&customerDocumentId=N]
GET  /api/v1/einvoicing/submissions/{id}
POST /api/v1/einvoicing/submissions
POST /api/v1/einvoicing/submissions/{id}/reconcile
POST /api/v1/einvoicing/submissions/{id}/resubmit
```

Write routes are refused while the system is in maintenance mode.

## Conventions

- All request and response contracts are immutable records defined in `LedgerFlow.Contracts` and published via OpenAPI 3.2.
- `RowVersion` is a Base64-encoded 8-byte concurrency token returned on configuration and submission responses.
- `EnvironmentKey` identifies the target JoFotara environment (for example `sandbox` or `production`). When omitted on submission, reconciliation, or resubmission requests, the company's active configured environment is used.
- `CredentialKey` is an opaque vault/secret reference key; raw API secrets are never accepted or returned in HTTP payloads.
- `LastSafeMessage` contains sanitized operator-safe diagnostics only; raw upstream tokens, headers, or sensitive XML payloads are never leaked in error responses.

## Submission 5-state machine

Every e-invoice submission moves through a strict 5-state lifecycle:

| State | Meaning | Allowed transitions |
| --- | --- | --- |
| `Pending` | Submission record created and queued (outbox-backed) for transmission to JoFotara. | `Submitted`, `Failed` |
| `Submitted` | Payload transmitted to JoFotara; awaiting verified acceptance or readback reconciliation. | `Accepted`, `Rejected`, `Failed` |
| `Accepted` | Terminal verified success: JoFotara acceptance confirmed with valid QR code / signed XML digest. | None (terminal) |
| `Rejected` | JoFotara returned a deterministic business/schema rejection (e.g., 4xx validation error). | New attempt via `/resubmit` |
| `Failed` | Transport, timeout, or ambiguous upstream failure requiring reconciliation or resubmission. | `Accepted` (via `/reconcile`), or new attempt via `/resubmit` |

## Verified-Success Invariant

A submission may transition to `Accepted` **only** when the server verifies authoritative proof of acceptance from JoFotara (a verified 2xx response containing a valid QR code and signed XML SHA-256 digest, or a matching readback reconciliation against the JoFotara gateway).

- Ambiguous outcomes (timeouts, connection resets, HTTP 5xx, or missing/mismatched readback proofs) never transition a submission to `Accepted`; they remain `Submitted` or move to `Failed` until `/reconcile` confirms the upstream state.
- Once a customer document has an `Accepted` e-invoice submission, direct reversal of that posted customer document is blocked (`409 EINV_ACCEPTED_REVERSAL_BLOCKED`). Corrections must be issued as a governed credit note linked to `OriginalInvoiceUuid` with a non-empty `CreditNoteReason`.

## Fail-closed results

Problem responses follow RFC 9457 with `code`, `traceId`, `correlationId` and, where applicable, `errors`.

| Condition | Status | `code` |
| --- | --- | --- |
| Validation failure or malformed request | 400 | `VALIDATION_FAILED` |
| Configuration or submission not found in the company | 404 | `RESOURCE_NOT_FOUND`, `EINV_CONFIG_NOT_FOUND` |
| Production activation attempted without ISTD guide reference | 409 | `EINV_ACTIVATION_ISTD_GUIDE_REQUIRED` |
| Production activation attempted without valid professional review reference | 409 | `EINV_ACTIVATION_PROFESSIONAL_REVIEW_REQUIRED` |
| Production activation attempted before sandbox verification | 409 | `EINV_SANDBOX_VERIFICATION_REQUIRED` |
| Reversal attempted on a customer document with an `Accepted` e-invoice | 409 | `EINV_ACCEPTED_REVERSAL_BLOCKED` |
| Readback from JoFotara does not match local `InvoiceUuid` / `PayloadSha256Hex` | 409 | `EINV_READBACK_MISMATCH` |
| Resubmit or transition attempted on an already `Accepted` or incompatible submission | 409 | `EINV_SUBMISSION_ALREADY_ACCEPTED`, `EINV_INVALID_STATE_TRANSITION` |
| Stale concurrency token | 409 | `CONCURRENCY_CONFLICT` |

## Desktop shell usage

The LedgerFlow Desktop shell integrates with `/api/v1/einvoicing/*` exclusively through the typed HTTP client and `LedgerFlow.Contracts` DTOs:

- **Configuration & Activation screen**: reads `GET /config`, saves sandbox/production settings via `PUT /config`, and executes the governed production activation checklist via `POST /config/activate-production` (requiring `EInvoicing.Configure` / `EInvoicing.Activate`).
- **Submissions queue & detail drawer**: polls `GET /submissions` and `GET /submissions/{id}` to render the 5-state badge, `InvoiceUuid`, `PayloadSha256Hex`, `QrCode`, `AttemptCount`, and `LastSafeMessage`.
- **Operator actions**: triggers `POST /submissions`, `POST /submissions/{id}/reconcile`, and `POST /submissions/{id}/resubmit` directly against the API; the Desktop shell never holds JoFotara credentials, never signs XML locally, and relies on RFC 9457 `code` values to display actionable guidance.
