# OWASP ASVS Applicability — V1 Security Baseline

LedgerFlow uses OWASP ASVS 5.0.0 Level 2 as a verification baseline for applicable controls. This matrix records implementation evidence; it is not a certification claim.

Status vocabulary:

- Verified — executable repository/CI evidence exists for the implemented control.
- Implemented — the control exists in code/configuration/documentation but deployment-environment verification remains external.
- N/A — outside the V1 architecture with an explicit rationale.

| ASVS area | V1 status | LedgerFlow evidence / rationale |
|---|---|---|
| V4 API and Web Service | Verified | Protected-by-default fallback policy, executable anonymous-surface inventory, explicit authorization policies on state-changing business endpoints, bounded auth request fields, security errors and API integration tests. |
| V6 Authentication | Verified | Microsoft PasswordHasher, dummy verification for absent/ambiguous usernames, disabled-account rejection, configurable failed-attempt lockout, per-client login rate limiting and SQL-backed state tests. |
| V7 Session Management | Verified | 256-bit opaque bearer, absolute expiry, server-side lookup, logout revocation, account-state revalidation on every request and revocation tests. |
| V8 Authorization | Verified | Server-side permission requirement/handler, effective permissions loaded from same-company roles, default-deny authentication and authorization-service tests. |
| V9 Self-contained Tokens | N/A | V1 deliberately uses opaque server sessions, not JWT/self-contained tokens. A future self-contained token requires a new architecture/security review. |
| V10 OAuth and OIDC | N/A | OAuth/OIDC are outside the local-LAN V1 identity architecture. |
| V11 Cryptography | Verified for password/session primitives | Supported password hasher, CSPRNG bearer generation and SHA-256 server lookup key. TLS private-key lifecycle remains a deployment concern. |
| V12 Secure Communication | Implemented | HTTPS-only production deployment procedure and certificate-validation policy are documented. Certificate trust/LAN validation requires the deployment environment. |
| V13 Configuration | Implemented | Database credential is external configuration; no bearer/signing secret is committed; bounded security settings are non-secret configuration. Deployment secret-store validation remains external. |
| V14 Data Protection | Implemented | Credentials/hashes/tokens are excluded from public contracts and audit payloads; broader financial/backup protections remain controlled separately. |
| V15 Secure Coding and Architecture | Verified | Layer boundaries remain enforced by architecture tests; analyzers, locked restore, governance and non-regression CI gates remain mandatory. |
| V16 Security Logging and Error Handling | Verified for identity baseline | Accountable security events use AuditEvent; technical logs remain separate; credential/token disclosure tests and generic invalid-credential behavior are automated. |
| V3 Browser Frontend Security | N/A | V1 client is native WPF; no browser frontend/WebView is part of the identity surface. |
| V5 File Handling | N/A for identity baseline | Login/session handling has no upload surface. File/import features require separate threat review when introduced. |
| V17 WebRTC | N/A | WebRTC is not used. |

## Security verification controls

| Control | Status | Automated evidence |
|---|---|---|
| Unknown user does not reveal account existence | Verified | API generic-failure test plus dummy-hash path. |
| Duplicate username across companies is not selected implicitly | Verified | SQL identity-store and API ambiguity tests fail closed. |
| Password hash is never returned | Verified | Auth/OpenAPI disclosure tests. |
| Anonymous /api/v1/system/version access is rejected | Verified | API integration test and runtime CI probe. |
| Valid bearer permits protected endpoint | Verified | Login plus protected system-version test. |
| Logout revokes bearer | Verified | Post-logout current-user rejection test. |
| Disabled account cannot authenticate | Verified | API integration test. |
| Locked account cannot authenticate | Verified | API integration test. |
| Failed attempts create lockout state | Verified | API integration test and SQL-backed identity-store test. |
| Login request bursts are bounded independently of account identity | Verified | Per-client fixed-window limiter plus API 429/non-disclosure test. |
| Anonymous route inventory is fail-closed | Verified | Runtime endpoint metadata test allows only health, login and controlled OpenAPI endpoints. |
| State-changing business endpoints declare explicit permission policies | Verified | Runtime endpoint metadata test rejects mutating API routes that rely only on fallback authentication. |
| Permissions are resolved from same-company roles | Verified | SQL-backed cross-company-role exclusion test. |
| Permission requirement fails without effective permission | Verified | ASP.NET Core authorization-service test. |
| HTTPS certificate trust and real LAN path | Implemented, external verification required | Deployment runbook; repository automation cannot truthfully substitute for the target network. |

## Reopen conditions

Reassess this matrix and the threat model before introducing JWT/self-contained tokens, OAuth/OIDC, multi-company login selection, public Internet exposure, browser/WebView authentication, distributed API instances, binary upload/import, a reverse proxy that changes the trusted client-IP boundary, or a new credential store.
