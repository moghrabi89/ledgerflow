# LedgerFlow

LedgerFlow is a Windows-first accounting system for a local office LAN, built around a strict double-entry accounting kernel and an API-mediated architecture.

## Baseline

- .NET 11 / C# 15
- WPF desktop client
- ASP.NET Core Web API
- SQL Server 2025 Express
- EF Core 11
- Modular Monolith with Clean Architecture principles and CQRS-lite
- JOD base currency with three-decimal business presentation
- Posted journal lines as the financial source of truth

## Repository state

The repository is being initialized from the controlled LedgerFlow engineering baseline maintained in Google Drive. Governance, architecture decisions, requirements traceability and GitHub CI controls are established before application source code is introduced.

## Source authority

The controlled project documentation is maintained in the Google Drive folder:

https://drive.google.com/drive/folders/13PRRPT1XRSK3j2XgG7D_N3yi8Q_ZBoyl

A repository manifest links the controlled source documents and records their role.

## Security

Never commit production credentials, real customer/supplier financial data, database backups, private keys, tokens, confidential documents, or organization-specific source records.

See `SECURITY.md` and the repository governance documentation before contributing.
