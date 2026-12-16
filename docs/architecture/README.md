# Architecture

LedgerFlow uses a Modular Monolith with Clean Architecture principles and CQRS-lite. The WPF desktop client communicates with an ASP.NET Core API. Application/domain logic does not depend on WPF or EF implementation details. SQL access is mediated by server-side infrastructure.

Accepted and test-gated decisions are recorded in `decisions/`.


Implemented cross-module architecture:

- [Organizational dimensions](organizational-dimensions.md)
- [Approval workflow engine](approval-workflow-engine.md)
- [Privacy and data governance runtime](privacy-data-governance-runtime.md)
