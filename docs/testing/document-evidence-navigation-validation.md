# Document Evidence Navigation Validation

## Purpose

This evidence note validates the Desktop transaction-to-supporting-evidence boundary for LedgerFlow Document Management.

The acceptance target remains: an auditor can navigate from a controlled transaction to supporting evidence with verifiable integrity.

## Canonical transaction linkage

The current Desktop workspaces bind document evidence to stable persisted business identities:

- Manual Journal: `JournalEntry` + Journal id.
- Receipt: `Voucher` + Voucher id.
- Payment: `Voucher` + Voucher id.

`acct.SourceDocumentReference` remains external-reference metadata and is not repurposed as binary attachment persistence.

## Fail-closed governance provisioning

Before attachment is enabled, the client reads `/api/v1/documents/policy`.

For `JournalEntry` and `Voucher`, the server verifies the canonical source record and provisions its P21 `privacy.GovernedRecord` only when all of the following are true:

- the source is Posted or Reversed rather than discardable Draft state;
- exactly one configured active P21 evidence-retention policy applies to the source date;
- classification can be derived without weakening the configured baseline, party-linked classification or P21 policy minimum.

Missing, inactive, overlapping or inapplicable policy state fails closed. The client does not synthesize retention duration or legal basis. Existing governed records can only be strengthened, never downgraded or shortened.

Upload requests continue to carry only the weakest valid requested values; effective classification and retention remain server/P21 controlled.

## Integrity path

For an evidence version:

1. the user selects the transaction;
2. the panel reads exact record-linked evidence metadata;
3. the user selects an immutable version;
4. content is downloaded through the authorized API;
5. the Desktop recomputes SHA-256 over the received bytes;
6. bytes are accepted for preview/save only when the computed hash matches persisted evidence metadata.

A mismatch fails closed and is not written to the requested destination.

## Preview and local copies

Verified images and text-compatible evidence can be previewed in memory.

The Desktop does not create an unmanaged temporary file to preview sensitive evidence. PDF and other unsupported preview types require an explicit verified-copy save selected by the operator.

## Accounting isolation

Evidence refresh/preview/download is auxiliary to the accounting command boundary.

A Journal/Voucher save, post or reversal result is not changed after the financial operation succeeds merely because evidence refresh is unavailable. The Evidence panel owns its own status and error state.

## Automated evidence

Automated coverage includes:

- exact business-record identity binding;
- stale-context clearing;
- governance-missing fail-closed behavior;
- exact upload record identity and caller SHA-256;
- corrupted-download rejection before disk write;
- verified-download write;
- policy discovery API behavior;
- Desktop HTTP upload path including minimal requested policy strengthening;
- Release/WPF compilation and frontend-quality policy validation;
- SQL-backed Journal/Voucher governed-record provisioning with Draft rejection;
- conservative classification strengthening and retention preservation;
- binary recovery audit for clean, orphan, temporary and corrupt storage states.

The final exact-SHA CI record is stored in the P20 execution ledger after this batch passes all required gates.

## Recovery and closure boundary

Document evidence now includes a non-mutating recovery audit that reconciles active SQL evidence metadata against the binary storage root, re-verifies SHA-256/length and detects missing, corrupt, unreadable, orphan, deletion-pending residual and crash-temporary binaries.

The P21 retention policy itself remains deployment-configurable. Repository code supplies the controlled provisioning mechanism and fail-closed policy-key contract; it does not invent a jurisdiction-specific retention duration.

The frozen V1 release manifest remains historical provenance and is intentionally not rewritten to claim that its original V1 candidate contained P20 binary attachments.
