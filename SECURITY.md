# Security Policy

LedgerFlow handles accounting data and must be treated as a high-integrity system.

## Never commit

- production or real customer/supplier financial data;
- SQL Server backups or database files;
- passwords, credential-bearing connection strings, tokens or API keys;
- private keys or signing certificates;
- confidential employer/client documents.

Use synthetic test data only.

## Reporting

Use GitHub private vulnerability reporting / Security Advisory when available. Never place exploit details, credentials or financial data in a public issue.

## Gates

Security and supply-chain checks are mandatory according to repository CI policy. Accounting-integrity controls cannot be waived merely to make a build green.
