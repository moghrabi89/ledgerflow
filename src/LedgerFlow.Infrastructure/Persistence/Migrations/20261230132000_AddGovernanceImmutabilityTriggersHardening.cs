using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LedgerFlow.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class AddGovernanceImmutabilityTriggersHardening : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);

        // Tighten 51057: acct.PeriodCloseRun
        migrationBuilder.Sql(
            """
            CREATE OR ALTER TRIGGER [acct].[TR_PeriodCloseRun_ImmutableFinalized]
            ON [acct].[PeriodCloseRun]
            AFTER UPDATE, DELETE
            AS
            BEGIN
                SET NOCOUNT ON;
                IF NOT EXISTS (SELECT 1 FROM deleted)
                    RETURN;

                IF NOT EXISTS (SELECT 1 FROM inserted)
                BEGIN
                    THROW 51057, 'acct.PeriodCloseRun records cannot be deleted.', 1;
                END;

                IF EXISTS (
                    SELECT 1
                    FROM deleted AS d
                    INNER JOIN inserted AS i ON i.[Id] = d.[Id]
                    WHERE NOT (
                        (
                            d.[Status] = 1
                            AND i.[Status] IN (1, 2)
                            AND d.[Mode] = i.[Mode]
                            AND d.[CompanyId] = i.[CompanyId]
                            AND d.[FiscalYearId] = i.[FiscalYearId]
                            AND d.[AccountingPeriodId] = i.[AccountingPeriodId]
                            AND d.[CommandId] = i.[CommandId]
                            AND d.[InitiatedByUserId] = i.[InitiatedByUserId]
                            AND d.[InitiatedAtUtc] = i.[InitiatedAtUtc]
                        )
                        OR (
                            d.[Status] = 2
                            AND i.[Status] = 3
                            AND i.[ReopenedByUserId] IS NOT NULL
                            AND i.[ReopenedAtUtc] IS NOT NULL
                            AND d.[CompanyId] = i.[CompanyId]
                            AND d.[FiscalYearId] = i.[FiscalYearId]
                            AND d.[AccountingPeriodId] = i.[AccountingPeriodId]
                            AND d.[Mode] = i.[Mode]
                            AND d.[CommandId] = i.[CommandId]
                            AND d.[BlockingCount] = i.[BlockingCount]
                            AND d.[WarningCount] = i.[WarningCount]
                            AND d.[InitiatedByUserId] = i.[InitiatedByUserId]
                            AND d.[InitiatedAtUtc] = i.[InitiatedAtUtc]
                            AND ISNULL(d.[CompletedByUserId], -1) = ISNULL(i.[CompletedByUserId], -1)
                            AND ((d.[CompletedAtUtc] IS NULL AND i.[CompletedAtUtc] IS NULL) OR d.[CompletedAtUtc] = i.[CompletedAtUtc])
                        )
                    )
                )
                BEGIN
                    THROW 51057, 'acct.PeriodCloseRun finalized records are immutable except for governed InProgress -> Completed or Completed -> Reopened transitions.', 1;
                END;
            END;
            """);

        // Tighten 51061: acct.BankStatementLine
        migrationBuilder.Sql(
            """
            CREATE OR ALTER TRIGGER [acct].[TR_BankStatementLine_ImmutableMatched]
            ON [acct].[BankStatementLine]
            AFTER UPDATE, DELETE
            AS
            BEGIN
                SET NOCOUNT ON;
                IF NOT EXISTS (SELECT 1 FROM deleted)
                    RETURN;

                IF NOT EXISTS (SELECT 1 FROM inserted)
                BEGIN
                    THROW 51061, 'acct.BankStatementLine records cannot be deleted.', 1;
                END;

                IF EXISTS (
                    SELECT 1
                    FROM deleted AS d
                    INNER JOIN inserted AS i ON i.[Id] = d.[Id]
                    WHERE d.[Status] NOT IN (1, 2)
                       OR i.[Status] NOT IN (1, 2)
                       OR d.[CompanyId] <> i.[CompanyId]
                       OR d.[BankStatementImportId] <> i.[BankStatementImportId]
                       OR d.[LineNumber] <> i.[LineNumber]
                       OR d.[BookingDate] <> i.[BookingDate]
                       OR d.[ValueDate] <> i.[ValueDate]
                       OR d.[Description] <> i.[Description]
                       OR ISNULL(d.[Reference], N'') <> ISNULL(i.[Reference], N'')
                       OR d.[DebitAmount] <> i.[DebitAmount]
                       OR d.[CreditAmount] <> i.[CreditAmount]
                       OR d.[SignedAmount] <> i.[SignedAmount]
                       OR (d.[RunningBalance] IS NULL AND i.[RunningBalance] IS NOT NULL)
                       OR (d.[RunningBalance] IS NOT NULL AND i.[RunningBalance] IS NULL)
                       OR (d.[RunningBalance] IS NOT NULL AND i.[RunningBalance] IS NOT NULL AND d.[RunningBalance] <> i.[RunningBalance])
                )
                BEGIN
                    THROW 51061, 'acct.BankStatementLine imported statement fields are immutable and Status must remain within governed Unmatched/Matched states (1, 2).', 1;
                END;
            END;
            """);

        // Tighten 51063: acct.TaxRegimeActivation
        migrationBuilder.Sql(
            """
            CREATE OR ALTER TRIGGER [acct].[TR_TaxRegimeActivation_ImmutableRevoked]
            ON [acct].[TaxRegimeActivation]
            AFTER UPDATE, DELETE
            AS
            BEGIN
                SET NOCOUNT ON;
                IF NOT EXISTS (SELECT 1 FROM deleted)
                    RETURN;

                IF NOT EXISTS (SELECT 1 FROM inserted)
                BEGIN
                    THROW 51063, 'acct.TaxRegimeActivation records cannot be deleted.', 1;
                END;

                IF EXISTS (
                    SELECT 1
                    FROM deleted AS d
                    INNER JOIN inserted AS i ON i.[Id] = d.[Id]
                    WHERE d.[CompanyId] <> i.[CompanyId]
                       OR i.[UpdatedByUserId] <= 0
                       OR i.[UpdatedAtUtc] < d.[UpdatedAtUtc]
                )
                BEGIN
                    THROW 51063, 'acct.TaxRegimeActivation company ownership cannot be reassigned and updates must carry a valid actor and non-regressing timestamp.', 1;
                END;
            END;
            """);

        // 51066: wf.Policy
        migrationBuilder.Sql(
            """
            CREATE OR ALTER TRIGGER [wf].[TR_WorkflowPolicy_ImmutableDeactivated]
            ON [wf].[Policy]
            AFTER UPDATE, DELETE
            AS
            BEGIN
                SET NOCOUNT ON;
                IF NOT EXISTS (SELECT 1 FROM deleted)
                    RETURN;

                IF NOT EXISTS (SELECT 1 FROM inserted)
                BEGIN
                    THROW 51066, 'wf.Policy records cannot be deleted.', 1;
                END;

                IF EXISTS (
                    SELECT 1
                    FROM deleted AS d
                    INNER JOIN inserted AS i ON i.[Id] = d.[Id]
                    WHERE NOT (
                        d.[IsActive] = 1
                        AND i.[IsActive] = 0
                        AND i.[UpdatedByUserId] IS NOT NULL
                        AND i.[UpdatedAtUtc] IS NOT NULL
                        AND d.[CompanyId] = i.[CompanyId]
                        AND d.[PolicyKey] = i.[PolicyKey]
                        AND d.[SubjectType] = i.[SubjectType]
                        AND d.[RequireMakerCheckerSeparation] = i.[RequireMakerCheckerSeparation]
                        AND d.[EffectiveFromUtc] = i.[EffectiveFromUtc]
                        AND ((d.[EffectiveToUtc] IS NULL AND i.[EffectiveToUtc] IS NULL) OR d.[EffectiveToUtc] = i.[EffectiveToUtc])
                        AND d.[CreatedByUserId] = i.[CreatedByUserId]
                        AND d.[CreatedAtUtc] = i.[CreatedAtUtc]
                    )
                )
                BEGIN
                    THROW 51066, 'wf.Policy records are immutable except for governed Active -> Inactive deactivation.', 1;
                END;
            END;
            """);

        // 51067: wf.ApprovalRoute
        migrationBuilder.Sql(
            """
            CREATE OR ALTER TRIGGER [wf].[TR_WorkflowApprovalRoute_AppendOnly]
            ON [wf].[ApprovalRoute]
            AFTER UPDATE, DELETE
            AS
            BEGIN
                SET NOCOUNT ON;
                IF NOT EXISTS (SELECT 1 FROM deleted)
                    RETURN;

                THROW 51067, 'wf.ApprovalRoute is append-only and cannot be modified or deleted.', 1;
            END;
            """);

        // 51068: wf.ApprovalRouteStep
        migrationBuilder.Sql(
            """
            CREATE OR ALTER TRIGGER [wf].[TR_WorkflowApprovalRouteStep_AppendOnly]
            ON [wf].[ApprovalRouteStep]
            AFTER UPDATE, DELETE
            AS
            BEGIN
                SET NOCOUNT ON;
                IF NOT EXISTS (SELECT 1 FROM deleted)
                    RETURN;

                THROW 51068, 'wf.ApprovalRouteStep is append-only and cannot be modified or deleted.', 1;
            END;
            """);

        // 51069: wf.Workflow
        migrationBuilder.Sql(
            """
            CREATE OR ALTER TRIGGER [wf].[TR_Workflow_ImmutableFinalized]
            ON [wf].[Workflow]
            AFTER UPDATE, DELETE
            AS
            BEGIN
                SET NOCOUNT ON;
                IF NOT EXISTS (SELECT 1 FROM deleted)
                    RETURN;

                IF NOT EXISTS (SELECT 1 FROM inserted)
                BEGIN
                    THROW 51069, 'wf.Workflow records cannot be deleted.', 1;
                END;

                IF EXISTS (
                    SELECT 1
                    FROM deleted AS d
                    INNER JOIN inserted AS i ON i.[Id] = d.[Id]
                    WHERE NOT (
                        d.[CompanyId] = i.[CompanyId]
                        AND d.[WorkflowPolicyId] = i.[WorkflowPolicyId]
                        AND d.[PolicyKey] = i.[PolicyKey]
                        AND d.[SubjectType] = i.[SubjectType]
                        AND d.[SubjectId] = i.[SubjectId]
                        AND d.[Amount] = i.[Amount]
                        AND d.[MakerUserId] = i.[MakerUserId]
                        AND d.[PayloadVersion] = i.[PayloadVersion]
                        AND d.[PayloadHash] = i.[PayloadHash]
                        AND d.[RequireMakerCheckerSeparation] = i.[RequireMakerCheckerSeparation]
                        AND d.[SubmittedAtUtc] = i.[SubmittedAtUtc]
                        AND (
                            (d.[State] = 0 AND i.[State] IN (0, 1, 6))
                            OR (d.[State] = 1 AND i.[State] IN (1, 2, 3, 4, 6) AND i.[CurrentStepSequence] >= d.[CurrentStepSequence])
                            OR (d.[State] = 4 AND i.[State] IN (1, 2, 3, 4, 6))
                            OR (d.[State] = 2 AND i.[State] = 5)
                        )
                    )
                )
                BEGIN
                    THROW 51069, 'wf.Workflow identity is immutable and finalized states cannot be modified.', 1;
                END;
            END;
            """);

        // 51070: wf.WorkflowStep
        migrationBuilder.Sql(
            """
            CREATE OR ALTER TRIGGER [wf].[TR_WorkflowStep_ImmutableDecided]
            ON [wf].[WorkflowStep]
            AFTER UPDATE, DELETE
            AS
            BEGIN
                SET NOCOUNT ON;
                IF NOT EXISTS (SELECT 1 FROM deleted)
                    RETURN;

                IF NOT EXISTS (SELECT 1 FROM inserted)
                BEGIN
                    THROW 51070, 'wf.WorkflowStep records cannot be deleted.', 1;
                END;

                IF EXISTS (
                    SELECT 1
                    FROM deleted AS d
                    INNER JOIN inserted AS i ON i.[Id] = d.[Id]
                    WHERE NOT (
                        d.[Decision] IS NULL
                        AND i.[Decision] IS NOT NULL
                        AND i.[DecidedByUserId] IS NOT NULL
                        AND i.[DecidedAtUtc] IS NOT NULL
                        AND d.[CompanyId] = i.[CompanyId]
                        AND d.[WorkflowInstanceId] = i.[WorkflowInstanceId]
                        AND d.[Sequence] = i.[Sequence]
                        AND d.[RequiredPermission] = i.[RequiredPermission]
                    )
                )
                BEGIN
                    THROW 51070, 'wf.WorkflowStep decided records are immutable and step definitions cannot be altered.', 1;
                END;
            END;
            """);

        // 51071: wf.Delegation
        migrationBuilder.Sql(
            """
            CREATE OR ALTER TRIGGER [wf].[TR_WorkflowDelegation_ImmutableDeactivated]
            ON [wf].[Delegation]
            AFTER UPDATE, DELETE
            AS
            BEGIN
                SET NOCOUNT ON;
                IF NOT EXISTS (SELECT 1 FROM deleted)
                    RETURN;

                IF NOT EXISTS (SELECT 1 FROM inserted)
                BEGIN
                    THROW 51071, 'wf.Delegation records cannot be deleted.', 1;
                END;

                IF EXISTS (
                    SELECT 1
                    FROM deleted AS d
                    INNER JOIN inserted AS i ON i.[Id] = d.[Id]
                    WHERE NOT (
                        d.[IsActive] = 1
                        AND i.[IsActive] = 0
                        AND i.[DeactivatedByUserId] IS NOT NULL
                        AND i.[DeactivatedAtUtc] IS NOT NULL
                        AND d.[CompanyId] = i.[CompanyId]
                        AND d.[DelegatorUserId] = i.[DelegatorUserId]
                        AND d.[DelegateUserId] = i.[DelegateUserId]
                        AND d.[RequiredPermission] = i.[RequiredPermission]
                        AND d.[ValidFromUtc] = i.[ValidFromUtc]
                        AND d.[ValidToUtc] = i.[ValidToUtc]
                        AND ISNULL(d.[Reason], N'') = ISNULL(i.[Reason], N'')
                        AND d.[CreatedByUserId] = i.[CreatedByUserId]
                        AND d.[CreatedAtUtc] = i.[CreatedAtUtc]
                    )
                )
                BEGIN
                    THROW 51071, 'wf.Delegation records are immutable except for governed Active -> Inactive deactivation.', 1;
                END;
            END;
            """);

        // 51072: privacy.RetentionPolicy
        migrationBuilder.Sql(
            """
            CREATE OR ALTER TRIGGER [privacy].[TR_PrivacyRetentionPolicy_ImmutableDeactivated]
            ON [privacy].[RetentionPolicy]
            AFTER UPDATE, DELETE
            AS
            BEGIN
                SET NOCOUNT ON;
                IF NOT EXISTS (SELECT 1 FROM deleted)
                    RETURN;

                IF NOT EXISTS (SELECT 1 FROM inserted)
                BEGIN
                    THROW 51072, 'privacy.RetentionPolicy records cannot be deleted.', 1;
                END;

                IF EXISTS (
                    SELECT 1
                    FROM deleted AS d
                    INNER JOIN inserted AS i ON i.[Id] = d.[Id]
                    WHERE NOT (
                        d.[IsActive] = 1
                        AND i.[IsActive] = 0
                        AND i.[UpdatedByUserId] IS NOT NULL
                        AND i.[UpdatedAtUtc] IS NOT NULL
                        AND d.[CompanyId] = i.[CompanyId]
                        AND d.[PolicyKey] = i.[PolicyKey]
                        AND d.[MinimumClassification] = i.[MinimumClassification]
                        AND d.[EffectiveFrom] = i.[EffectiveFrom]
                        AND ((d.[EffectiveTo] IS NULL AND i.[EffectiveTo] IS NULL) OR d.[EffectiveTo] = i.[EffectiveTo])
                        AND d.[RetentionDays] = i.[RetentionDays]
                        AND d.[CreatedByUserId] = i.[CreatedByUserId]
                        AND d.[CreatedAtUtc] = i.[CreatedAtUtc]
                    )
                )
                BEGIN
                    THROW 51072, 'privacy.RetentionPolicy records are immutable except for governed Active -> Inactive deactivation.', 1;
                END;
            END;
            """);

        // 51073: privacy.GovernedRecord
        migrationBuilder.Sql(
            """
            CREATE OR ALTER TRIGGER [privacy].[TR_PrivacyGovernedRecord_ImmutableIdentity]
            ON [privacy].[GovernedRecord]
            AFTER UPDATE, DELETE
            AS
            BEGIN
                SET NOCOUNT ON;
                IF NOT EXISTS (SELECT 1 FROM deleted)
                    RETURN;

                IF NOT EXISTS (SELECT 1 FROM inserted)
                BEGIN
                    THROW 51073, 'privacy.GovernedRecord records cannot be deleted.', 1;
                END;

                IF EXISTS (
                    SELECT 1
                    FROM deleted AS d
                    INNER JOIN inserted AS i ON i.[Id] = d.[Id]
                    WHERE NOT (
                        d.[CompanyId] = i.[CompanyId]
                        AND d.[RecordType] = i.[RecordType]
                        AND d.[RecordId] = i.[RecordId]
                        AND d.[RetentionPolicyId] = i.[RetentionPolicyId]
                        AND d.[RecordDate] = i.[RecordDate]
                        AND d.[CreatedByUserId] = i.[CreatedByUserId]
                        AND d.[CreatedAtUtc] = i.[CreatedAtUtc]
                        AND i.[Classification] >= d.[Classification]
                        AND i.[RetentionUntil] >= d.[RetentionUntil]
                    )
                )
                BEGIN
                    THROW 51073, 'privacy.GovernedRecord identity is immutable and classification or retention cannot be weakened.', 1;
                END;
            END;
            """);

        // 51074: privacy.LegalHold
        migrationBuilder.Sql(
            """
            CREATE OR ALTER TRIGGER [privacy].[TR_PrivacyLegalHold_ImmutableReleased]
            ON [privacy].[LegalHold]
            AFTER UPDATE, DELETE
            AS
            BEGIN
                SET NOCOUNT ON;
                IF NOT EXISTS (SELECT 1 FROM deleted)
                    RETURN;

                IF NOT EXISTS (SELECT 1 FROM inserted)
                BEGIN
                    THROW 51074, 'privacy.LegalHold records cannot be deleted.', 1;
                END;

                IF EXISTS (
                    SELECT 1
                    FROM deleted AS d
                    INNER JOIN inserted AS i ON i.[Id] = d.[Id]
                    WHERE NOT (
                        d.[ReleasedAtUtc] IS NULL
                        AND i.[ReleasedAtUtc] IS NOT NULL
                        AND i.[ReleasedByUserId] IS NOT NULL
                        AND i.[ReleaseReason] IS NOT NULL
                        AND d.[CompanyId] = i.[CompanyId]
                        AND d.[PrivacyGovernedRecordId] = i.[PrivacyGovernedRecordId]
                        AND d.[HoldKey] = i.[HoldKey]
                        AND d.[Reason] = i.[Reason]
                        AND d.[PlacedAtUtc] = i.[PlacedAtUtc]
                        AND d.[PlacedByUserId] = i.[PlacedByUserId]
                    )
                )
                BEGIN
                    THROW 51074, 'privacy.LegalHold records are immutable except for governed Active -> Released transitions.', 1;
                END;
            END;
            """);

        // 51075: privacy.SubjectRequest
        migrationBuilder.Sql(
            """
            CREATE OR ALTER TRIGGER [privacy].[TR_PrivacySubjectRequest_ImmutableFinalized]
            ON [privacy].[SubjectRequest]
            AFTER UPDATE, DELETE
            AS
            BEGIN
                SET NOCOUNT ON;
                IF NOT EXISTS (SELECT 1 FROM deleted)
                    RETURN;

                IF NOT EXISTS (SELECT 1 FROM inserted)
                BEGIN
                    THROW 51075, 'privacy.SubjectRequest records cannot be deleted.', 1;
                END;

                IF EXISTS (
                    SELECT 1
                    FROM deleted AS d
                    INNER JOIN inserted AS i ON i.[Id] = d.[Id]
                    WHERE NOT (
                        d.[CompanyId] = i.[CompanyId]
                        AND d.[RequestKey] = i.[RequestKey]
                        AND d.[RequestKind] = i.[RequestKind]
                        AND d.[SubjectType] = i.[SubjectType]
                        AND d.[SubjectId] = i.[SubjectId]
                        AND d.[RequestScope] = i.[RequestScope]
                        AND d.[ReceivedAtUtc] = i.[ReceivedAtUtc]
                        AND d.[DueAtUtc] = i.[DueAtUtc]
                        AND d.[CreatedByUserId] = i.[CreatedByUserId]
                        AND d.[CreatedAtUtc] = i.[CreatedAtUtc]
                        AND (
                            (d.[Status] = 1 AND i.[Status] IN (2, 3))
                            OR (d.[Status] = 2 AND i.[Status] IN (3, 4, 5))
                            OR (d.[Status] = 3 AND i.[Status] IN (2, 3))
                            OR (d.[Status] = 4 AND i.[Status] IN (3, 6))
                        )
                    )
                )
                BEGIN
                    THROW 51075, 'privacy.SubjectRequest identity is immutable and finalized requests cannot be modified.', 1;
                END;
            END;
            """);

        // 51076: privacy.SubjectRequestTarget
        migrationBuilder.Sql(
            """
            CREATE OR ALTER TRIGGER [privacy].[TR_PrivacySubjectRequestTarget_AppendOnly]
            ON [privacy].[SubjectRequestTarget]
            AFTER UPDATE, DELETE
            AS
            BEGIN
                SET NOCOUNT ON;
                IF NOT EXISTS (SELECT 1 FROM deleted)
                    RETURN;

                THROW 51076, 'privacy.SubjectRequestTarget is append-only and cannot be modified or deleted.', 1;
            END;
            """);

        // 51077: privacy.NoticeVersion
        migrationBuilder.Sql(
            """
            CREATE OR ALTER TRIGGER [privacy].[TR_PrivacyNoticeVersion_AppendOnly]
            ON [privacy].[NoticeVersion]
            AFTER UPDATE, DELETE
            AS
            BEGIN
                SET NOCOUNT ON;
                IF NOT EXISTS (SELECT 1 FROM deleted)
                    RETURN;

                THROW 51077, 'privacy.NoticeVersion is append-only and cannot be modified or deleted.', 1;
            END;
            """);

        // 51078: privacy.ProcessingActivity
        migrationBuilder.Sql(
            """
            CREATE OR ALTER TRIGGER [privacy].[TR_PrivacyProcessingActivity_AppendOnly]
            ON [privacy].[ProcessingActivity]
            AFTER UPDATE, DELETE
            AS
            BEGIN
                SET NOCOUNT ON;
                IF NOT EXISTS (SELECT 1 FROM deleted)
                    RETURN;

                THROW 51078, 'privacy.ProcessingActivity is append-only and cannot be modified or deleted.', 1;
            END;
            """);

        // 51079: privacy.ConsentRecord
        migrationBuilder.Sql(
            """
            CREATE OR ALTER TRIGGER [privacy].[TR_PrivacyConsentRecord_ImmutableWithdrawn]
            ON [privacy].[ConsentRecord]
            AFTER UPDATE, DELETE
            AS
            BEGIN
                SET NOCOUNT ON;
                IF NOT EXISTS (SELECT 1 FROM deleted)
                    RETURN;

                IF NOT EXISTS (SELECT 1 FROM inserted)
                BEGIN
                    THROW 51079, 'privacy.ConsentRecord records cannot be deleted.', 1;
                END;

                IF EXISTS (
                    SELECT 1
                    FROM deleted AS d
                    INNER JOIN inserted AS i ON i.[Id] = d.[Id]
                    WHERE NOT (
                        d.[WithdrawnAtUtc] IS NULL
                        AND i.[WithdrawnAtUtc] IS NOT NULL
                        AND i.[WithdrawnByUserId] IS NOT NULL
                        AND i.[WithdrawalReason] IS NOT NULL
                        AND d.[CompanyId] = i.[CompanyId]
                        AND d.[ProcessingActivityId] = i.[ProcessingActivityId]
                        AND d.[PrivacyNoticeVersionId] = i.[PrivacyNoticeVersionId]
                        AND d.[SubjectType] = i.[SubjectType]
                        AND d.[SubjectId] = i.[SubjectId]
                        AND d.[EvidenceReference] = i.[EvidenceReference]
                        AND d.[GrantedAtUtc] = i.[GrantedAtUtc]
                        AND d.[CreatedByUserId] = i.[CreatedByUserId]
                    )
                )
                BEGIN
                    THROW 51079, 'privacy.ConsentRecord records are immutable except for governed Active -> Withdrawn transitions.', 1;
                END;
            END;
            """);

        // 51080: privacy.Incident
        migrationBuilder.Sql(
            """
            CREATE OR ALTER TRIGGER [privacy].[TR_PrivacyIncident_ImmutableClosed]
            ON [privacy].[Incident]
            AFTER UPDATE, DELETE
            AS
            BEGIN
                SET NOCOUNT ON;
                IF NOT EXISTS (SELECT 1 FROM deleted)
                    RETURN;

                IF NOT EXISTS (SELECT 1 FROM inserted)
                BEGIN
                    THROW 51080, 'privacy.Incident records cannot be deleted.', 1;
                END;

                IF EXISTS (
                    SELECT 1
                    FROM deleted AS d
                    INNER JOIN inserted AS i ON i.[Id] = d.[Id]
                    WHERE NOT (
                        d.[CompanyId] = i.[CompanyId]
                        AND d.[IncidentKey] = i.[IncidentKey]
                        AND d.[Summary] = i.[Summary]
                        AND d.[DiscoveredAtUtc] = i.[DiscoveredAtUtc]
                        AND d.[CreatedByUserId] = i.[CreatedByUserId]
                        AND d.[CreatedAtUtc] = i.[CreatedAtUtc]
                        AND (
                            (d.[Status] IN (1, 2) AND i.[Status] = 2)
                            OR (d.[Status] IN (2, 3) AND i.[Status] = 3)
                            OR (d.[Status] IN (2, 3) AND i.[Status] = 4)
                        )
                    )
                )
                BEGIN
                    THROW 51080, 'privacy.Incident identity is immutable and closed incidents cannot be modified.', 1;
                END;
            END;
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);

        migrationBuilder.Sql("DROP TRIGGER IF EXISTS [privacy].[TR_PrivacyIncident_ImmutableClosed];");
        migrationBuilder.Sql("DROP TRIGGER IF EXISTS [privacy].[TR_PrivacyConsentRecord_ImmutableWithdrawn];");
        migrationBuilder.Sql("DROP TRIGGER IF EXISTS [privacy].[TR_PrivacyProcessingActivity_AppendOnly];");
        migrationBuilder.Sql("DROP TRIGGER IF EXISTS [privacy].[TR_PrivacyNoticeVersion_AppendOnly];");
        migrationBuilder.Sql("DROP TRIGGER IF EXISTS [privacy].[TR_PrivacySubjectRequestTarget_AppendOnly];");
        migrationBuilder.Sql("DROP TRIGGER IF EXISTS [privacy].[TR_PrivacySubjectRequest_ImmutableFinalized];");
        migrationBuilder.Sql("DROP TRIGGER IF EXISTS [privacy].[TR_PrivacyLegalHold_ImmutableReleased];");
        migrationBuilder.Sql("DROP TRIGGER IF EXISTS [privacy].[TR_PrivacyGovernedRecord_ImmutableIdentity];");
        migrationBuilder.Sql("DROP TRIGGER IF EXISTS [privacy].[TR_PrivacyRetentionPolicy_ImmutableDeactivated];");
        migrationBuilder.Sql("DROP TRIGGER IF EXISTS [wf].[TR_WorkflowDelegation_ImmutableDeactivated];");
        migrationBuilder.Sql("DROP TRIGGER IF EXISTS [wf].[TR_WorkflowStep_ImmutableDecided];");
        migrationBuilder.Sql("DROP TRIGGER IF EXISTS [wf].[TR_Workflow_ImmutableFinalized];");
        migrationBuilder.Sql("DROP TRIGGER IF EXISTS [wf].[TR_WorkflowApprovalRouteStep_AppendOnly];");
        migrationBuilder.Sql("DROP TRIGGER IF EXISTS [wf].[TR_WorkflowApprovalRoute_AppendOnly];");
        migrationBuilder.Sql("DROP TRIGGER IF EXISTS [wf].[TR_WorkflowPolicy_ImmutableDeactivated];");

        // Restore 51057 to Migration #35 body
        migrationBuilder.Sql(
            """
            CREATE OR ALTER TRIGGER [acct].[TR_PeriodCloseRun_ImmutableFinalized]
            ON [acct].[PeriodCloseRun]
            AFTER UPDATE, DELETE
            AS
            BEGIN
                SET NOCOUNT ON;
                IF NOT EXISTS (SELECT 1 FROM deleted)
                    RETURN;

                IF NOT EXISTS (SELECT 1 FROM inserted)
                BEGIN
                    THROW 51057, 'acct.PeriodCloseRun records cannot be deleted.', 1;
                END;

                IF EXISTS (
                    SELECT 1
                    FROM deleted AS d
                    INNER JOIN inserted AS i ON i.[Id] = d.[Id]
                    WHERE NOT (
                        (
                            d.[Status] = 1
                            AND d.[CompanyId] = i.[CompanyId]
                            AND d.[FiscalYearId] = i.[FiscalYearId]
                            AND d.[AccountingPeriodId] = i.[AccountingPeriodId]
                            AND d.[CommandId] = i.[CommandId]
                            AND d.[InitiatedByUserId] = i.[InitiatedByUserId]
                            AND d.[InitiatedAtUtc] = i.[InitiatedAtUtc]
                        )
                        OR (
                            d.[Status] = 2
                            AND i.[Status] = 3
                            AND i.[ReopenedByUserId] IS NOT NULL
                            AND i.[ReopenedAtUtc] IS NOT NULL
                            AND d.[CompanyId] = i.[CompanyId]
                            AND d.[FiscalYearId] = i.[FiscalYearId]
                            AND d.[AccountingPeriodId] = i.[AccountingPeriodId]
                            AND d.[Mode] = i.[Mode]
                            AND d.[CommandId] = i.[CommandId]
                            AND d.[BlockingCount] = i.[BlockingCount]
                            AND d.[WarningCount] = i.[WarningCount]
                            AND d.[InitiatedByUserId] = i.[InitiatedByUserId]
                            AND d.[InitiatedAtUtc] = i.[InitiatedAtUtc]
                            AND ISNULL(d.[CompletedByUserId], -1) = ISNULL(i.[CompletedByUserId], -1)
                            AND ((d.[CompletedAtUtc] IS NULL AND i.[CompletedAtUtc] IS NULL) OR d.[CompletedAtUtc] = i.[CompletedAtUtc])
                        )
                    )
                )
                BEGIN
                    THROW 51057, 'acct.PeriodCloseRun finalized records are immutable except for governed Completed -> Reopened transitions.', 1;
                END;
            END;
            """);

        // Restore 51061 to Migration #35 body
        migrationBuilder.Sql(
            """
            CREATE OR ALTER TRIGGER [acct].[TR_BankStatementLine_ImmutableMatched]
            ON [acct].[BankStatementLine]
            AFTER UPDATE, DELETE
            AS
            BEGIN
                SET NOCOUNT ON;
                IF NOT EXISTS (SELECT 1 FROM deleted)
                    RETURN;

                IF NOT EXISTS (SELECT 1 FROM inserted)
                BEGIN
                    THROW 51061, 'acct.BankStatementLine records cannot be deleted.', 1;
                END;

                IF EXISTS (
                    SELECT 1
                    FROM deleted AS d
                    INNER JOIN inserted AS i ON i.[Id] = d.[Id]
                    WHERE d.[CompanyId] <> i.[CompanyId]
                       OR d.[BankStatementImportId] <> i.[BankStatementImportId]
                       OR d.[LineNumber] <> i.[LineNumber]
                       OR d.[BookingDate] <> i.[BookingDate]
                       OR d.[ValueDate] <> i.[ValueDate]
                       OR d.[Description] <> i.[Description]
                       OR ISNULL(d.[Reference], N'') <> ISNULL(i.[Reference], N'')
                       OR d.[DebitAmount] <> i.[DebitAmount]
                       OR d.[CreditAmount] <> i.[CreditAmount]
                       OR d.[SignedAmount] <> i.[SignedAmount]
                       OR (d.[RunningBalance] IS NULL AND i.[RunningBalance] IS NOT NULL)
                       OR (d.[RunningBalance] IS NOT NULL AND i.[RunningBalance] IS NULL)
                       OR (d.[RunningBalance] IS NOT NULL AND i.[RunningBalance] IS NOT NULL AND d.[RunningBalance] <> i.[RunningBalance])
                )
                BEGIN
                    THROW 51061, 'acct.BankStatementLine imported statement fields are immutable; only governed Status updates are allowed.', 1;
                END;
            END;
            """);

        // Restore 51063 to Migration #35 body
        migrationBuilder.Sql(
            """
            CREATE OR ALTER TRIGGER [acct].[TR_TaxRegimeActivation_ImmutableRevoked]
            ON [acct].[TaxRegimeActivation]
            AFTER UPDATE, DELETE
            AS
            BEGIN
                SET NOCOUNT ON;
                IF NOT EXISTS (SELECT 1 FROM deleted)
                    RETURN;

                IF NOT EXISTS (SELECT 1 FROM inserted)
                BEGIN
                    THROW 51063, 'acct.TaxRegimeActivation records cannot be deleted.', 1;
                END;

                IF EXISTS (
                    SELECT 1
                    FROM deleted AS d
                    INNER JOIN inserted AS i ON i.[Id] = d.[Id]
                    WHERE d.[CompanyId] <> i.[CompanyId]
                )
                BEGIN
                    THROW 51063, 'acct.TaxRegimeActivation company ownership cannot be reassigned.', 1;
                END;
            END;
            """);
    }
}
