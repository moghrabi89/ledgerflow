# Privacy Incident / Breach Workflow

## Lifecycle

`Open -> Assessed -> NotificationsRecorded -> Closed`

A non-serious assessed incident may close without notification records. A serious-harm incident cannot close until both affected-subject and authority notification evidence are recorded.

## Serious-harm deadlines

For a serious-harm assessment, the runtime records:

- affected-subject notification due: discovery + 24 hours;
- authority/unit notification due: discovery + 72 hours.

These timestamps are evidence controls derived from the current Jordan Personal Data Protection Law. The application does not automatically decide whether serious harm is legally likely; that determination is attributable to an authorized privacy-governance operator.

## Privacy minimization

Incident audit events contain only incident key, state, severity, serious-harm flag and notification-presence booleans. Affected-data summaries and notification references remain in the controlled privacy record and are not copied into generic audit JSON.

## Authorization

- `Privacy.Governance.View`: search/read.
- `Privacy.Governance.Manage`: create, assess, record notifications and close.

All mutations use SQL Server rowversion concurrency and company-scoped persistence.
