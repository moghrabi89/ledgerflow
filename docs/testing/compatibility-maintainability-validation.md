# Compatibility and Maintainability Validation

This checkpoint records the P13 compatibility and maintainability hardening evidence for LedgerFlow.

## Controlled compatibility source

The controlled Google Drive baseline defines V1 as:

- Windows-specific WPF Desktop;
- Windows 11 x64 workstation baseline;
- .NET 11 / C# 15;
- ASP.NET Core 11 API hosted as a Windows Service;
- SQL Server 2025 Express;
- Desktop -> HTTPS API -> SQL Server topology;
- client/server/schema compatibility checked at startup.

The controlled sources do not designate a supported Windows Server release. LedgerFlow therefore does not claim Windows Server support in this checkpoint.

## Compatibility gap resolved

The system-version response already carried `MinimumDesktopVersion`, but the Desktop compatibility evaluator previously checked API major/schema/maintenance state without enforcing that minimum.

That allowed an older Desktop to be classified as compatible even when the server required a newer client.

The compatibility policy now verifies:

1. product identity is LedgerFlow;
2. API version is valid and expected major matches;
3. server/application version evidence is a valid numeric version;
4. current Desktop assembly version is valid;
5. server minimum Desktop version is valid;
6. current Desktop version is not below the server minimum;
7. expected/applied schema evidence exists;
8. schema is compatible;
9. maintenance mode is not active;
10. readiness is successful before the probe is accepted.

The Desktop client supplies its own assembly version to this evaluation; it does not trust a configured local version string.

## Supported V1 matrix

| Surface | Controlled baseline | Automated evidence | Deployment evidence still required |
|---|---|---|---|
| Desktop | Windows 11 x64, WPF, .NET 11 | `net11.0-windows` Release build and Windows-hosted tests | target workstation install/startup, office-LAN/TLS/printer behavior |
| API | ASP.NET Core 11, designated Windows office host, Windows Service | `net11.0` Release build, runtime API/OpenAPI probe, WindowsServices package/runtime composition | real Windows Service installation/lifecycle and service account |
| Database | SQL Server 2025 Express x64, CU11 / 17.0.5065.9 controlled baseline | real SQL Server 2025 Express integration gate verifies expected build | target SQL service installation/configuration and storage permissions |
| Build SDK | .NET SDK 11.0.100 | `global.json` + governance/CI exact-version gate | local workstation installation |
| API contract | /api/v1 + native OpenAPI 3.2 | runtime OpenAPI validation | coordinated deployment if a breaking API version is introduced |
| Schema | EF migration history + readiness probe | clean/upgrade/model-drift/migration-script/restore checks | production migration under controlled maintenance |

A Windows Server release is intentionally absent from this table until the controlled baseline names one and target-host evidence exists.

## Maintainability hardening

Architecture tests now enforce the exact production project-reference graph:

- Domain -> no production project;
- Contracts -> no production project;
- Application -> Domain + Contracts;
- Infrastructure -> Domain + Application + Contracts;
- Reporting -> Domain + Application + Contracts;
- API -> Application + Contracts + Infrastructure + Reporting;
- Desktop -> Application + Contracts.

This closes gaps that were not fully covered by the earlier one-direction-at-a-time assertions.

Runtime-matrix architecture tests also enforce:

- Desktop target `net11.0-windows`;
- all other production projects target `net11.0`;
- Desktop remains WPF;
- API retains Windows Service hosting integration;
- repository SDK remains 11.0.100 with roll-forward disabled and prerelease disabled.

## Existing maintainability gates retained

No new duplicate mechanism replaces existing controls. The checkpoint continues to rely on:

- warnings as errors;
- latest-recommended analyzers;
- formatting verification;
- central package-version management;
- transitive pinning;
- one committed lock file per project;
- NuGet Audit with high/critical advisories treated as errors through the repository warning policy;
- architecture tests;
- governance/source-manifest/naming/secret checks;
- EF model-drift detection;
- idempotent migration-script generation and destructive-operation scan;
- backup/restore and migration-rehearsal evidence;
- CodeQL analysis.

## Documentation freshness

The repository README and environment-validation record were stale: they still described LedgerFlow as a walking skeleton or treated already-implemented posting/recovery/printing surfaces as future work.

They are refreshed to describe the current accounting-core implementation and to preserve explicit non-claims for physical deployment validation.

## OpenAPI review

This compatibility patch changes no HTTP route, request DTO or response DTO. `SystemVersionResponse` already contained the minimum Desktop field; the change is in Desktop/Application compatibility enforcement.

The native OpenAPI runtime probe therefore remains the contract authority. Any OpenAPI diff observed by CI outside this expected no-shape-change state is treated as a regression to investigate rather than accepted implicitly.

## Database / dependency impact

- no EF model change;
- no migration;
- no schema change;
- no package reference change;
- no lock-file change;
- no CI/YAML change.

## Physical/deployment limitations

The automated environment cannot truthfully prove:

- installation/lifecycle of LedgerFlow.Api as a real Windows Service on the target office host;
- Windows 11 office-PC service-account behavior;
- real LAN DNS/firewall/TLS certificate trust;
- production SQL Server service/storage configuration;
- Windows Task Scheduler/secondary backup infrastructure;
- physical printer compatibility;
- unlisted Windows Server editions.

These remain target-deployment validation, not silently inferred compatibility.

## Non-regression

The change does not weaken accounting rules, authorization, analyzers, dependency audit, migration discipline, tests or governance. Unsafe client/server version mismatch becomes more restrictive, not less.
