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

## Fail-closed governance discovery

Before attachment is enabled, the client reads `/api/v1/documents/policy`.

A missing P21 `privacy.GovernedRecord` blocks attachment. The client does not synthesize classification or retention. Upload requests carry only the weakest valid requested values; effective classification and retention are inherited and enforced server-side from P21.

This preserves the P21 authority boundary and makes missing source-record governance visible instead of silently masking it.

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
- Release/WPF compilation and frontend-quality policy validation.

The final exact-SHA CI record is stored in the P20 execution ledger after this batch passes all required gates.

## Deferred release boundary

P21 source-record governed-record provisioning is not yet automatic for every Journal/Voucher production path. This is not hidden by the UI. Final P20 closure must resolve or formally gate that deployment/provisioning boundary before ERP-014 is marked implemented.
