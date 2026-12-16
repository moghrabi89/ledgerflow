# LedgerFlow

LedgerFlow is a Windows-first accounting system for a local office LAN, built around a strict double-entry accounting kernel and an API-mediated architecture.

## Current executable baseline

The repository currently implements the V1 accounting-core path on .NET 11 / C# 15:

- WPF Desktop / MVVM client;
- ASP.NET Core 11 API with Windows Service hosting support;
- SQL Server 2025 Express / EF Core 11 persistence;
- local authentication, roles and server-side permissions;
- Company settings, Chart of Accounts, Parties and fiscal periods;
- Manual Journal draft/post/reversal;
- Receipt and Payment Voucher draft/post/reversal;
- durable financial CommandId idempotency and ambiguous-response recovery;
- server-side official numbering and rowversion concurrency;
- General Journal, General Ledger, Trial Balance and Party/account statements;
- AR/AP reconciliation;
- deterministic FixedDocument printing, print preview and PDF delivery;
- administration, audit viewer, health/readiness and maintenance mode;
- backup/restore and migration-rehearsal assurance;
- representative performance/capacity evidence;
- native OpenAPI 3.2 generation and RFC 9457-compatible problem details;
- architecture, security, accounting, recovery and governance CI gates.

The authoritative accounting source of truth remains Posted/Reversed Journal history. Desktop clients do not access SQL Server directly.

## Production projects

- LedgerFlow.Domain
- LedgerFlow.Application
- LedgerFlow.Contracts
- LedgerFlow.Infrastructure
- LedgerFlow.Reporting
- LedgerFlow.Api
- LedgerFlow.Desktop

## Supported V1 platform baseline

- Windows 11 x64 Desktop workstations;
- designated Windows office host for the ASP.NET Core 11 Windows Service;
- .NET 11;
- SQL Server 2025 Express x64;
- HTTPS over the office LAN.

A specific Windows Server release is not currently part of the controlled compatibility baseline and must not be represented as supported without an explicit reviewed compatibility change.

## Source authority

Controlled project contracts remain linked through `planning/source-manifest.md` to the Google Drive engineering baseline. The completed initial V1 implementation plan is archived as historical delivery evidence; future feature plans are additive and versioned rather than rewriting the closed delivery record.

## Security

Never commit production credentials, real customer/supplier financial data, database backups, private keys, tokens, confidential documents, or organization-specific source records.

## License

This project is licensed under the [MIT License](LICENSE).

Copyright (c) 2026 Eng. Saeed Almoghrabi / KeeperXTech ([kxbase.com](https://kxbase.com) | support@kxbase.com).
