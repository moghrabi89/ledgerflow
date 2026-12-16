# Security

LedgerFlow security is server-authoritative and fail-closed. Baseline controls include least privilege, no desktop database credentials, HTTPS, local password hashing through the supported ASP.NET Core abstraction, opaque short-lived sessions, protected-by-default API authorization, controlled package sources, secret exclusion, protected accounting history, auditable privileged/security actions and confidential backup handling.

Controlled implementation notes:

- [Authentication and authorization baseline](authentication-authorization-baseline.md)
- [OWASP ASVS applicability](asvs-applicability.md)
- [HTTPS deployment path](../operations/https-deployment.md)
