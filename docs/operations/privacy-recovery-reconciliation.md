# Privacy Backup / Restore Reconciliation

## Objective

A backup is not privacy-safe merely because SQL Server can restore it. LedgerFlow validates that governed privacy state remains coherent after an actual full backup and isolated restore.

## Exact-state evidence

The recovery-assurance integration test persists and then reconciles:

- Sensitive Personal classification;
- retention-until state;
- active legal hold;
- privacy notice / processing governance;
- active consent evidence;
- completed access request with SHA-256 artifact evidence;
- serious-harm privacy incident state, notification evidence and due timestamps.

The restore target is a separate database. Existing database integrity, accounting reconciliation and command-execution checks continue to run alongside the privacy reconciliation.

## Operational rule

Restore does not reset or silently discard privacy obligations. Legal holds, retention, consent/withdrawal state, subject-request evidence and incident state survive restoration and remain governed.

## Authority boundary

The reconciliation is an engineering control. Production retention, breach notification, deletion/concealment and cross-border processing decisions still require the deployment's current Jordan privacy/legal authority review.
