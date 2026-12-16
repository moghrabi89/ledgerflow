# Release

A release candidate or production artifact must be traceable to an exact Git commit with all applicable required CI green. Evidence includes commit SHA, workflow run, test reports, migration/recovery evidence when applicable, artifact hash, owner/reviewer sign-off and accepted residual risk.

Controlled release-candidate metadata:

- [Release notes](release-notes.md)
- [Machine-readable release manifest](release-manifest.json)
- [Machine-readable deployment control](deployment-control.json)
- [Deployment-assurance closure contract](deployment-closure.md)

The manifest is validated in CI against executable application/API/schema metadata. The Release Candidate is frozen; its immutable identity is the Git commit containing the frozen manifest, with the exact SHA recorded in PR/CI and controlled closure evidence.
