# Official business numbers are allocated server-side during posting.

- **ID:** ADR-008
- **Status:** Accepted

## Context

Official financial document numbers are authoritative identifiers. Client-side allocation or unlocked read/increment/write logic can create duplicate or conflicting identifiers when multiple postings race for the same company, fiscal year and document type.

## Decision

Official business numbers are allocated only inside the server-side posting transaction.

Manual Journal numbering uses one `DocumentSequence` row per `(CompanyId, FiscalYearId, DocumentType)`. Posting runs under `Serializable` isolation and reads the sequence with `UPDLOCK, HOLDLOCK` before incrementing it. The database also enforces uniqueness of the sequence key and company-scoped Journal number.

The allocated number, posted Journal state, audit event and successful financial-command outcome commit as one transaction. A transaction that does not commit cannot permanently consume a sequence value.

## Consequences

- clients never reserve or fabricate official Journal numbers;
- concurrent postings for one sequence are serialized at the database boundary;
- different Journals receive different official numbers;
- concurrent retries of one durable financial command converge on one committed financial effect;
- numbering correctness does not depend on application-process-local locks.

## Verification

SQL Server integration stress tests release multiple posting operations concurrently against the same sequence and assert unique contiguous Journal numbers, one successful command and audit effect per posted Journal, balanced aggregate financial effects, and correct final `NextValue`. A separate concurrent same-command test verifies that retries converge on the original outcome while consuming one sequence number and one posting audit event.
