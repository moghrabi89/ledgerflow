# HTTPS Deployment Path

LedgerFlow production traffic between WPF clients and the ASP.NET Core API must use HTTPS. Plain HTTP is acceptable only for isolated development/CI probes where no production credential or financial data is present.

## Server certificate

Use a certificate whose subject/SAN matches the DNS name used by WPF clients. The certificate must chain to a CA trusted by every client workstation. A private organizational CA is acceptable when trust is deliberately deployed.

Do not disable hostname validation, chain validation or certificate errors in the WPF client. Dangerous certificate-validation bypasses are prohibited.

## Kestrel / Windows Service configuration

A production installation should bind only the HTTPS endpoint. The certificate path/private-key credential are deployment secrets and must be supplied outside source control, for example through the Windows service environment or an approved protected secret mechanism.

Representative configuration keys:

    ASPNETCORE_URLS=https://ledgerflow-server:7443
    ASPNETCORE_Kestrel__Certificates__Default__Path=<protected certificate path>
    ASPNETCORE_Kestrel__Certificates__Default__Password=<deployment secret>
    ConnectionStrings__LedgerFlow=<least-privilege application connection>

The private key must be ACL-restricted to the Windows service identity. The WPF client receives neither the certificate private key nor SQL credentials.

## Network controls

- permit the HTTPS API port only from the intended office LAN/subnets;
- do not expose SQL Server to WPF clients;
- restrict SQL access to the API/service host and authorized administration path;
- keep migration/setup credentials separate from the runtime application identity;
- prefer a stable DNS name over raw IP addresses so certificate hostname validation remains meaningful.

## Verification checklist

Deployment verification must demonstrate, on the real target environment:

1. client resolves the intended server DNS name;
2. TLS handshake succeeds with a trusted chain and matching hostname;
3. expired/untrusted/wrong-host certificates are rejected;
4. no supported production configuration silently falls back to HTTP;
5. WPF sends bearer credentials only over HTTPS;
6. runtime SQL identity maps only to the least-privilege ledgerflow_app role;
7. certificate private key and database credential are absent from repository/logs/client files;
8. LAN/firewall rules block unintended hosts.

These checks require the Windows/LAN/certificate deployment environment and are therefore documented rather than falsely reported as executed by repository automation.
