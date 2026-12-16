# Change Control

Authority order when artifacts disagree:

1. non-negotiable accounting invariants and verified regulatory constraints;
2. accepted architecture decisions;
3. controlled project contracts;
4. approved implementation specifications and tests;
5. implementation details and comments.

Changing an accepted architecture decision requires an ADR update, cross-domain impact analysis, migration/rollback consideration where relevant, updated requirements/tests/documentation, and green required CI.

Exceptions are explicit and evidence-backed. No exception may waive double-entry correctness, posted-history integrity, idempotent financial effects, authorization boundaries, or audit attribution.
