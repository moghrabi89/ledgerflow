# Walking Skeleton Environment Limitations

## Executable in connected/GitHub-hosted environment

- exact .NET 11 SDK resolution;
- NuGet source/audit policy;
- committed package-lock verification;
- Release solution build;
- xUnit v3 / Microsoft Testing Platform tests;
- architecture dependency tests;
- API integration tests;
- WPF project compilation on Windows runner;
- Desktop API-client integration against the API test host;
- incompatible-server compatibility path;
- runtime Kestrel health/version probe;
- native OpenAPI 3.2 document verification;
- formatting/analyzer gate.

## Not executable here or not applicable yet

- local JetBrains Rider behavior on the owner's workstation;
- developer-machine HTTPS developer-certificate trust;
- actual interactive WPF window behavior on the owner's desktop session;
- Windows Service installation/SCM lifecycle on the target office server;
- office-LAN hostname/certificate/firewall behavior;
- SQL Server 2025 Express integration, migrations and collation tests because persistence is not implemented yet;
- physical-printer validation.

These limitations are documented explicitly and must not be represented as executed tests.
