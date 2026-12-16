# Integration administration and webhook boundary

LedgerFlow exposes integration operations through the API while preserving the API as the authoritative application boundary. Integration configuration is server-owned. Clients cannot select a different execution environment and cannot submit credentials through the administration or execution contracts.

## Administrative surface

The following routes require the existing `Settings.Manage` permission and are checked again by the application integration-operations service:

- `GET /api/v1/integrations/status/{systemKey}`
- `GET /api/v1/integrations/outbox/{outboxMessageId}`
- `POST /api/v1/integrations/outbox/{outboxMessageId}/execute`

Status responses expose only operationally safe configuration facts. They may indicate that a credential reference exists, but never return the reference value or resolved secret.

Execution always uses the server-selected integration environment. An HTTP caller cannot override Production/Test/Staging/Development routing.

## Server-side configuration

Integration endpoint configuration is environment specific:

```text
Integrations:Environment
Integrations:Endpoints:<SYSTEM_KEY>:<ENVIRONMENT>:BaseUri
Integrations:Endpoints:<SYSTEM_KEY>:<ENVIRONMENT>:CredentialReference
Integrations:Endpoints:<SYSTEM_KEY>:<ENVIRONMENT>:TimeoutSeconds
```

Credential values are external configuration, not repository values:

```text
Integrations:Credentials:<REFERENCE>:SystemKey
Integrations:Credentials:<REFERENCE>:Environment
Integrations:Credentials:<REFERENCE>:Scheme
Integrations:Credentials:<REFERENCE>:Secret
```

A credential reference is bound to exactly one system and one environment. Mismatched reuse fails closed. Resolved credentials are returned as disposable in-memory values and are cleared after use.

## Webhook authentication

The webhook route is:

```text
POST /api/v1/integrations/webhooks/{systemKey}
```

It does not use a LedgerFlow user session. Instead it uses the dedicated `LedgerFlowIntegrationWebhook` ASP.NET Core authentication scheme and a named authorization policy. Therefore the route is not part of the anonymous endpoint surface.

Required signed headers:

- `X-Integration-Event-ID`
- `X-Integration-Contract-Version`
- `X-Integration-Timestamp` as Unix seconds
- `X-Integration-Signature` in `v1=<HMAC-SHA256 hex>` form

The signed byte sequence is:

```text
<timestamp>\n<normalized event id>\n<contract version>\n<raw request body>
```

Webhook configuration binds the system to a company, environment, contract version, credential reference, payload-size limit and allowed timestamp skew. Invalid signatures, stale timestamps, incompatible versions, missing configuration and credential-scope mismatches fail closed.

Authenticated webhook payloads are staged only into the durable integration Inbox. Replays use the canonical event identity and return an idempotent duplicate receipt; they do not create accounting entries or other business mutations.

## Security properties

- HMAC comparison is constant-time.
- HMAC key bytes are zeroed after verification.
- credential references and secrets do not appear in public response contracts.
- request signatures are not echoed in failure responses.
- webhook payload size is bounded before staging.
- webhook requests are rate limited independently from login.
- external event identity is canonicalized before signature verification and Inbox identity construction.
- a successful webhook authentication is not a user identity and cannot authorize ordinary LedgerFlow product endpoints.
- integration execution cannot proceed if the connector or current-environment endpoint is not configured.
- no integration API operation rewrites posted accounting history.
