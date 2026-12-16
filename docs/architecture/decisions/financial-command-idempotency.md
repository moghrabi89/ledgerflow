# Financial commands use CommandId + RequestHash + persisted outcome

- **ID:** ADR-013
- **Status:** Accepted

## Context

A financial write may commit successfully while the HTTP response is lost. Retrying that operation must never create a duplicate financial effect, and reusing a command identifier for different material input must never be treated as a retry.

## Decision

Financial commands use a company-scoped `CommandId`, a versioned canonical SHA-256 `RequestHash`, and a durable successful outcome stored in `core.CommandExecution` inside the same database transaction as the financial effect.

For Manual Journal posting, material request identity includes the command type, target entity type, Journal identifier and the submitted pre-post SQL Server rowversion. Receipt and Payment posting use distinct command types plus Voucher identifier and pre-post rowversion. Receipt and Payment reversal likewise use distinct command types plus Voucher identifier, source rowversion, reversal posting date and normalized reason. A retry with the same `CommandId` and identical material returns the original persisted outcome. The same `CommandId` with different material is rejected with `COMMAND_ID_REUSE_MISMATCH`.

Period-end FX revaluation adds a second, business-level identity because a caller could otherwise repeat the same economic run with a fresh CommandId. A company-scoped `RunKey` identifies the revaluation run, while its canonical request hash captures the date, rate/provenance, gain/loss accounts and sorted exposure material. A new CommandId with the same RunKey and identical material recovers the committed run and Journal without another sequence or financial effect. Reusing the RunKey with changed material fails closed. This supplements, rather than replaces, the CommandId transport-retry contract.

The authenticated command creator can query the durable result through `GET /api/v1/commands/{commandId}`. The desktop client uses this outcome query after an ambiguous transport failure, including a network error or a non-caller HTTP timeout/cancellation, and may safely resubmit only the exact same command identifier and material when no durable outcome exists yet. Explicit caller cancellation is not converted into recovery or retry.

## Consequences

- Financial retry safety does not depend on the current Journal lifecycle after the first successful commit.
- Outcome recovery is user-scoped to avoid exposing another operator's financial command result.
- `CommandExecution` remains part of the financial transaction; a pre-commit rollback cannot leave a successful durable outcome.
- New financial command types must define their own canonical material hash and persisted outcome contract before supporting automatic retry.
- Financial batch operations whose economic identity can be retried under a new transport command must define a separate durable business key or equivalent uniqueness boundary.

## Verification

Application, API and SQL Server integration tests verify canonical hashing, same-command recovery, mismatch rejection, durable outcome lookup and one-command persistence.

Controlled transaction fault injection verifies the complete reliability boundary at five checkpoints: before sequence allocation, after sequence allocation but before the Journal write, after the Journal write but before the audit event, before commit, and after commit before a response can be returned. Every pre-commit fault rolls back the pending command, sequence change, Journal mutation and posting audit. The post-commit fault leaves the successful financial effect and durable command outcome committed; retrying the exact same CommandId/material recovers that original outcome without a second posting or sequence consumption.
