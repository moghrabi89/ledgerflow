# Security Hardening Verification

This document records the repository-level security hardening controls that are continuously verifiable for the current LedgerFlow V1 LAN architecture. It complements the threat model and ASVS applicability matrix; it is not a penetration-test or compliance-certification claim.

## Authentication abuse controls

LedgerFlow applies two independent controls to login abuse:

1. a per-client fixed-window limiter on `POST /api/v1/auth/login`, before credential processing;
2. the existing per-account failed-attempt lockout after identity resolution.

The network limiter intentionally keys from the directly observed remote IP address. V1 does not trust `X-Forwarded-For`. Introducing a reverse proxy, load balancer, public Internet exposure or distributed API instances reopens this control design.

Default repository configuration:

- 30 login requests per directly observed client per 60-second window;
- zero request queue;
- generic RFC 9457-compatible 429 response;
- `Retry-After` when the limiter supplies retry metadata;
- no submitted username, password or bearer credential in the throttling response.

The limits are bounded configuration values, not secrets.

## Authorization surface

The API remains protected by a fallback authenticated-user policy. Automated integration evidence additionally verifies:

- the only anonymous route families are liveness, readiness, login and the controlled OpenAPI document;
- state-changing `/api/v1` business/admin routes cannot rely on fallback authentication alone and must declare a named authorization policy;
- login and logout are the intentional mutation exceptions because login is anonymous and logout requires only the authenticated session;
- feature-level application services continue to provide defense-in-depth authorization where the feature contract requires it.

Authentication alone is not treated as authorization for financial or administrative mutation.

## Sensitive-data and error review

Repository-verifiable controls include:

- authentication technical logs receive only generic outcomes or internal user identifiers;
- entered passwords and opaque bearer credentials are not logger parameters;
- password hashes are excluded from public contracts and generated OpenAPI;
- invalid bearer challenges return generic Problem Details without echoing the credential;
- anonymous readiness stays minimal and does not disclose connection strings, SQL identifiers or database diagnostics;
- account enumeration remains mitigated with dummy password verification and generic unknown/ambiguous credential failure.

The API's Problem Details customization exposes trace identity and stable error code only. Unhandled internal exception detail is not intentionally copied into the public response contract.

## Secrets and dependency supply chain

Repository policy currently enforces:

- one controlled NuGet source: `nuget.org`;
- committed package lock files for every project;
- locked restore in CI;
- NuGet Audit enabled for all dependencies at low severity and above;
- Moderate/High/Critical NuGet advisories (`NU1902`-`NU1904`) are build errors; low advisories remain visible and require review;
- GitHub workflow token permissions are `contents: read`;
- application database credentials are external configuration rather than repository configuration;
- no bearer signing secret exists because V1 uses random opaque server sessions.

No new package is introduced by this hardening work; ASP.NET Core's platform rate-limiting primitives are used.

## SQL and backup protection boundary

The application architecture requires a least-privilege runtime database identity and separates migration/administrative privilege from normal runtime access. The SQL integration lane uses a privileged ephemeral test identity to provision and destroy isolated databases; that CI provisioning identity is not evidence of the final deployed runtime principal.

Backup policy requires:

- protected storage outside source directories;
- restricted filesystem access;
- a controlled secondary copy;
- no backup bytes in Git, Desktop or API surfaces;
- Windows-integrated authentication where possible;
- no SQL password in task arguments, filenames or repository files.

Deployment-specific SQL principal grants, Windows service identities, filesystem ACLs, certificate trust and secondary-copy infrastructure remain target-environment verification. They must not be represented as executed by repository CI.

## Reopen conditions

Re-run the security review when any of these change materially:

- authentication/session architecture;
- anonymous endpoint surface;
- permission model;
- reverse-proxy/client-IP trust;
- database principal model;
- public Internet exposure;
- package sources or dependency policy;
- backup destination/security model;
- error/logging middleware;
- upload/import surface.

## Non-regression expectation

Security tests are additive. No accounting, authorization, analyzer, vulnerability or architecture gate may be weakened to make hardening checks pass.
