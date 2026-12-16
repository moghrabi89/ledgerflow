# Posted financial records are immutable; corrections use reversal.

- **ID:** ADR-007
- **Status:** Accepted

## Context

Posted financial records are accounting evidence. Editing or deleting their financial payload would destroy the historical state that was actually committed, while merely changing an original record to a new status would also violate the P06 requirement that the original remain unchanged.

## Decision

A committed Posted Journal is immutable. Corrections create a separate Posted Journal of type `Reversal`.

The reversal:

- keeps the original Journal row and lines unchanged;
- references the original through `ReversalOfJournalEntryId`;
- contains the same line identities for Account, Party, line number and descriptive references, with Debit and Credit exactly swapped;
- requires a non-empty reason and persists it in both the reversal Journal and the audit event;
- posts only into an eligible fiscal period; a locked period is rejected;
- receives a server-allocated `RX-YYYY-NNNNNN` number from a dedicated document sequence;
- is limited to one committed reversal per original Journal in V1 by both transactional validation and a filtered unique database index;
- cannot itself be selected as a reversal source in V1;
- records a successful `CommandExecution` outcome in the same transaction for idempotent recovery.

Historical Account or Party deactivation does not prevent a reversal from reproducing the exact opposite of an already-committed financial effect. The reversal does not create a second source-document ownership link.

## Consequences

The original Posted Journal remains the immutable historical fact. The correcting effect is separately attributable, queryable and auditable. A caller can safely retry the same reversal command after an ambiguous response; reuse of its CommandId with different posting date or reason is rejected.

## Verification

Application, API, WPF ViewModel and SQL Server integration tests verify required reason, eligible-period enforcement, exact opposite lines, original rowversion immutability, one reversal per original, `RX-*` allocation, audit attribution, CommandExecution recovery and rejection of different command material. Voucher-linked reversal is shared by Receipt and Payment while requiring the matching source Journal type and type-specific command identity.
