# Controlled document evidence separates binary storage from financial persistence

- **ID:** ADR-023
- **Status:** Accepted

## Context

ERP transactions may require PDF, image or document evidence. Mixing binary content into financial rows would couple evidence storage to accounting persistence and make integrity, retention, access control and future storage evolution harder to govern.

Attachments can contain sensitive personal or financial data and may be subject to retention or legal-hold constraints.

## Decision

Document evidence uses two controlled layers:

1. metadata, linkage, classification, integrity hash and lifecycle/audit state in governed persistence;
2. binary content behind a document/binary-store abstraction, separate from financial rows.

Controlled document versions use SHA-256 content integrity evidence and immutable version lineage where the linked record requires controlled evidence.

The document contract supports:

- document type and metadata;
- source transaction/business-record linkage;
- access-control policy;
- malware-scanning hook;
- preview/download controls;
- legal-hold and retention metadata;
- attributable audit events for upload, replacement/versioning, restricted view/download and deletion where deletion is permitted;
- orphan prevention.

Attachments inherit the applicable classification and retention constraints of their linked business record. A deletion request cannot silently destroy evidence subject to accounting/tax/legal retention or legal hold; conflicts are routed through the governed privacy/compliance decision path.

## Invariants

- ADR-014 posted accounting history retention remains in force.
- Binary document storage does not become a second financial record system.
- Financial rows do not embed attachment binaries.
- Hash/version evidence is preserved for controlled records.
- Access to restricted evidence is server-authorized and auditable.

## Consequences

- Binary-store technology can change behind the abstraction without redefining accounting entities.
- Evidence integrity can be independently verified.
- Privacy/retention controls can act on metadata and policy without silently deleting protected financial history.
- Storage failures are handled explicitly and cannot mutate posted accounting truth.

## Related requirements

`ERP-014`, `ERP-018`, `ERP-017`, plus transaction modules that require supporting evidence such as `ERP-001`, `ERP-009` and `ERP-016`.

## Verification

Tests cover content-hash integrity, unauthorized access, orphan prevention, immutable version lineage for controlled records, size/corruption handling, retention/legal-hold blocks, classification inheritance and attributable evidence-access events.
