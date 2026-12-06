# LedgerFlow

LedgerFlow is a Windows-first accounting system for a local office LAN, built around a strict double-entry accounting kernel and an API-mediated architecture.

## Current executable baseline

The repository now contains the solution walking skeleton:

- .NET 11 / C# 15
- WPF desktop shell
- ASP.NET Core 11 API
- Clean Architecture dependency boundaries
- native OpenAPI 3.2 generation
- health/version endpoints
- RFC 9457-compatible problem details infrastructure
- correlation ID plumbing
- xUnit v3 / Microsoft Testing Platform tests
- GitHub Actions build, test, architecture and runtime API verification

No accounting posting or persistence implementation is introduced by the walking skeleton.

## Production projects

LedgerFlow.Domain
LedgerFlow.Application
LedgerFlow.Contracts
LedgerFlow.Infrastructure
LedgerFlow.Reporting
LedgerFlow.Api
LedgerFlow.Desktop

## Source authority

Controlled project contracts remain linked through planning/source-manifest.md to the Google Drive engineering baseline.

## Security

Never commit production credentials, real customer/supplier financial data, database backups, private keys, tokens, confidential documents, or organization-specific source records.
