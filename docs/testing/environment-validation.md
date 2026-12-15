# Environment Validation

## Executable in repository automation

GitHub-hosted validation executes:

- governance/source-manifest/naming/secret checks;
- exact .NET SDK 11.0.100 resolution with roll-forward disabled;
- locked NuGet restore/audit and one committed package lock file per project;
- Release build with warnings-as-errors and analyzers;
- architecture dependency/module-boundary tests;
- approved target-framework/runtime-matrix tests;
- environment-independent domain/application/API/accounting/architecture tests;
- API readiness and native OpenAPI 3.2 contract probes;
- protected-by-default authentication and explicit endpoint authorization tests;
- local identity login/current-user/logout/revocation, lockout and abuse-rate-limit tests;
- SQL-backed user/role/permission resolution and security-audit tests;
- SQL Server 2025 Express persistence integration tests;
- financial posting, reversal, idempotency, concurrency and fault-injection tests;
- ambiguous network/HTTP-timeout command-outcome recovery tests;
- official reporting/reconciliation and representative capacity measurements;
- WPF ViewModel/API-client and FixedDocument/PDF delivery tests on the Windows build runner;
- backup-plan validation, full-backup isolated restore and migration-rehearsal tests;
- EF migration clean-create, previous-to-current upgrade, rollback/re-apply and model-drift checks;
- bilingual collation/search/round-trip tests and JOD precision;
- append-only audit enforcement, database-role metadata and integrity diagnostics;
- idempotent forward migration SQL generation and destructive-operation review;
- Desktop/API/schema compatibility policy tests, including minimum supported Desktop version.

## Test isolation from the developer environment

The environment-independent suites must give the same result on a hosted runner and on a developer workstation, whatever the execution order:

- the shared WPF test application is started once by an assembly-level fixture before any test runs, so desktop view models that load pack-URI resource dictionaries never depend on another test having started WPF first;
- a test that asserts behaviour without a configured database clears `ConnectionStrings:LedgerFlow` on its own host and asserts the effective value is empty, so a workstation `ConnectionStrings__LedgerFlow` variable cannot leak into it;
- a test that asserts absolute state of an in-memory test store (write counts, first-print versus reprint) owns its own host instance instead of sharing a class fixture with tests that write to the same store.

## Supported deployment compatibility baseline

The controlled project sources currently document this V1 production compatibility baseline:

- Desktop workstation: Windows 11 x64, supported/current Microsoft servicing state;
- Desktop runtime: .NET 11 / WPF; the repository project target is `net11.0-windows`;
- server host: designated Windows office PC using the same controlled Windows baseline; the API is ASP.NET Core 11 hosted as a Windows Service;
- API/runtime projects: `net11.0`;
- pinned build SDK: .NET SDK `11.0.100`, roll-forward disabled, prerelease disabled;
- database: SQL Server 2025 Express x64, controlled servicing baseline CU11 / `17.0.5065.9`;
- topology: Windows Desktop -> HTTPS API -> SQL Server; Desktop has no direct database dependency.

A specific Windows Server release is not part of the current controlled source baseline and is therefore not claimed as supported by this evidence. Adding Windows Server support requires an explicit compatibility decision and target-host validation.

The framework-dependent Desktop/API deployment requires the corresponding supported .NET 11 runtime unless a future governed release changes the publish model to self-contained.

## Version compatibility enforcement

The protected system-version contract exposes:

- product identity;
- API version;
- server/application version;
- minimum supported Desktop version;
- expected and applied schema versions;
- schema compatibility;
- maintenance state.

The Desktop startup probe rejects:

- a non-LedgerFlow server;
- invalid or incompatible API major versions;
- invalid server/application version evidence;
- invalid Desktop/minimum-Desktop version evidence;
- a Desktop version below the server minimum;
- incomplete or incompatible schema evidence;
- maintenance mode;
- a server that is live but not ready.

This prevents login/startup success from being treated as proof that financial semantics are compatible.

## Requires local/deployment infrastructure

Repository CI does not claim execution of the following physical/deployment checks:

- the owner's Rider/editor workflow;
- installation and lifecycle of the API as an actual Windows Service on the target office PC;
- the target Windows 11 machine's installed SQL Server service and service-account configuration;
- real office-LAN behavior, DNS/hostname reservation and firewall segmentation;
- real TLS certificate issuance, trust and hostname validation on client workstations;
- Windows Task Scheduler permissions and production backup-volume/secondary-copy behavior;
- physical printer/device validation;
- long-duration production soak behavior and machine-specific resource pressure.

These remain explicit deployment evidence. CI cannot truthfully substitute a hosted runner for the real Windows/LAN environment.

## Closure interpretation

A green repository run proves that the approved .NET project/runtime graph compiles and executes in the automated test environments, that the Desktop compatibility policy blocks unsafe version/schema states, and that controlled module/package/migration rules remain enforced.

It does not certify an untested Windows Server release, a physical office LAN, production TLS trust, Windows Service installation, or printer hardware.
