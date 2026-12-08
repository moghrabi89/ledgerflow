# ERP API & Integration Contracts

## Purpose

This blueprint governs API and external-integration evolution for the ERP expansion. The ASP.NET Core API remains the authoritative application boundary; the WPF client never connects directly to SQL Server.

## API evolution rules

- additive contract evolution is preferred;
- breaking changes require versioning, ADR and compatibility plan;
- public contracts do not expose persistence entities;
- protected endpoints are authenticated by default;
- write authorization is enforced server-side;
- financial writes use idempotent command semantics;
- expected API errors remain RFC 9457-compatible Problem Details;
- OpenAPI generation/validation remains CI-blocking;
- clients fail safely when server/schema compatibility is unsafe.

## Module contract pattern

Each ERP capability defines responsibility-based:

- request/response contracts;
- command/query application boundary;
- permission/policy mapping;
- concurrency token behavior;
- validation/problem codes;
- audit expectations;
- financial command identity where applicable;
- source/external/accounting state fields where applicable;
- pagination/filtering conventions;
- OpenAPI compatibility evidence.

## Financial command contract

A financial API operation cannot directly express “write GL rows.” It calls the governed posting boundary. Retryable writes retain `CommandId + versioned canonical RequestHash + durable outcome` semantics, with mismatch rejection and outcome recovery.

Each new financial command defines its material identity before automatic retry is allowed.

## External integration contract

External systems are adapters behind explicit contracts. Where risk requires, the integration layer provides:

- canonical external reference IDs;
- contract/version metadata;
- per-environment endpoint configuration;
- credential-provider abstraction;
- correlation IDs;
- durable inbox/outbox state;
- duplicate detection/idempotency;
- bounded retry/backoff;
- poison/dead-letter state;
- integration audit trail;
- import mapping/provenance.

Remote success is not equivalent to local accounting completion. JoFotara, bank/import and future connectors must persist and reconcile local/external state so transport loss cannot create duplicate or missing financial effect.

## Security and secrets

Secrets never appear in source, logs, exported diagnostics or ordinary business fields. Integrations use secret-provider abstractions and least privilege. Input validation, rate limiting where applicable, secret redaction and server-side authorization remain mandatory.

## Import contracts

Excel/CSV and other imports are staged through mapping/validation before mutation. Imports preserve source provenance and stable identity, reject malformed/ambiguous material, deduplicate controlled objects and expose partial/failure state rather than silently accepting rows.

## Localization and canonical values

API/storage contracts use canonical values. Arabic/English localization is a presentation/platform concern except where bilingual business text is itself data. Locale-specific formatting cannot change stored monetary/date/accounting meaning.

## Compatibility classifications

- **API-A Additive:** backward-compatible field/endpoint addition.
- **API-B Versioned:** coexistence via explicit contract version.
- **API-C Breaking:** requires ADR, client compatibility plan and controlled cutover.

Unsafe client/server combinations must fail closed through compatibility checks rather than proceed with ambiguous behavior.

## Contract tests

Applicable stages add tests for authorization, RFC 9457 errors, concurrency, idempotency, timeout/lost response, duplicate replay, malformed input, contract/version handling, OpenAPI diff/validation, secret redaction and external/local-state reconciliation.

## Traceability

Every ERP API/integration contract links the owning `ERP-xxx` requirement to ADR/design, implementation, migration if any, tests, CI and release/professional evidence where applicable.
