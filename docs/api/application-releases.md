# Application Release Evidence

## Purpose

LedgerFlow records a successful deployed application identity in the existing `core.ApplicationRelease` table only after database readiness and schema compatibility pass. The record is deployment evidence; it does not replace artifact verification, backup verification, migration diagnostics, accounting smoke tests or target-machine checks.

## API

### `GET /api/v1/system/releases/latest`

Returns the latest recorded application release for the authenticated company.

Authentication is required. Company scope is injected from the authenticated identity; callers cannot select another company.

### `POST /api/v1/system/releases`

Records controlled release evidence for the authenticated company.

Required authorization: `Settings.Manage`.

Request fields:

- `ApplicationVersion`: must equal the running server application version.
- `ApiVersion`: must equal the running API version.
- `SchemaVersion`: must equal the ready database schema version.
- `GitCommitSha`: exact 40-character hexadecimal Git commit identity.
- `ArtifactSha256`: exact 64-character hexadecimal SHA-256 artifact digest.
- `OperatorNotes`: optional deployment note, maximum 300 characters.

The API refuses recording when database readiness/schema compatibility is not satisfied.

## Idempotency

For the same company, application version, API version, schema version, Git commit and artifact SHA-256, a retry returns the existing release record instead of inserting a duplicate or a second audit event.

## Persistence and audit

A new release record and its `APPLICATION_RELEASE_RECORDED` audit event are committed under one serializable database transaction. The existing schema is reused. Structured provenance in `Notes` contains format version, API version, Git commit SHA and optional operator note.

No migration is required.

## Evidence boundary

Recording an `ApplicationRelease` row proves that LedgerFlow accepted and persisted the supplied controlled identity against a ready compatible database. It does not prove that the supplied artifact digest was calculated from the target machine's deployed files. Artifact hash generation/comparison and machine-specific deployment checks remain separate deployment evidence.
