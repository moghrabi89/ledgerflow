using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LedgerFlow.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class AddWorkflowApprovalFoundation : Migration
{
    private static readonly string[] CompanyIdAndIdColumns = ["CompanyId", "Id"];
    private static readonly string[] PolicyRouteKeyColumns = ["CompanyId", "WorkflowPolicyId", "MinimumAmountInclusive"];
    private static readonly string[] RouteStepKeyColumns = ["CompanyId", "WorkflowApprovalRouteId", "Sequence"];
    private static readonly string[] CompanyIdAndCreatedByUserIdColumns = ["CompanyId", "CreatedByUserId"];
    private static readonly string[] CompanyIdAndDeactivatedByUserIdColumns = ["CompanyId", "DeactivatedByUserId"];
    private static readonly string[] ActiveDelegatePermissionColumns = ["CompanyId", "DelegateUserId", "RequiredPermission", "IsActive"];
    private static readonly string[] DelegatorValidityColumns = ["CompanyId", "DelegatorUserId", "ValidFromUtc"];
    private static readonly string[] PolicyEffectiveKeyColumns = ["CompanyId", "PolicyKey", "EffectiveFromUtc"];
    private static readonly string[] ActiveSubjectPolicyColumns = ["CompanyId", "SubjectType", "IsActive"];
    private static readonly string[] CompanyIdAndUpdatedByUserIdColumns = ["CompanyId", "UpdatedByUserId"];
    private static readonly string[] CompanyIdAndMakerUserIdColumns = ["CompanyId", "MakerUserId"];
    private static readonly string[] WorkflowStateUpdatedColumns = ["CompanyId", "State", "UpdatedAtUtc"];
    private static readonly string[] WorkflowSubjectColumns = ["CompanyId", "SubjectType", "SubjectId"];
    private static readonly string[] CompanyIdAndWorkflowPolicyIdColumns = ["CompanyId", "WorkflowPolicyId"];
    private static readonly string[] CompanyIdAndDecidedByUserIdColumns = ["CompanyId", "DecidedByUserId"];
    private static readonly string[] CompanyIdAndDelegatedFromUserIdColumns = ["CompanyId", "DelegatedFromUserId"];
    private static readonly string[] WorkflowStepKeyColumns = ["CompanyId", "WorkflowInstanceId", "Sequence"];

    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.EnsureSchema(
            name: "wf");

        migrationBuilder.CreateTable(
            name: "Delegation",
            schema: "wf",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                CompanyId = table.Column<long>(type: "bigint", nullable: false),
                DelegatorUserId = table.Column<long>(type: "bigint", nullable: false),
                DelegateUserId = table.Column<long>(type: "bigint", nullable: false),
                RequiredPermission = table.Column<string>(type: "nvarchar(150)", maxLength: 150, nullable: false, collation: "Latin1_General_100_BIN2"),
                ValidFromUtc = table.Column<DateTime>(type: "datetime2(7)", nullable: false),
                ValidToUtc = table.Column<DateTime>(type: "datetime2(7)", nullable: false),
                IsActive = table.Column<bool>(type: "bit", nullable: false, defaultValue: true),
                Reason = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: false),
                CreatedByUserId = table.Column<long>(type: "bigint", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "datetime2(7)", nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                DeactivatedByUserId = table.Column<long>(type: "bigint", nullable: true),
                DeactivatedAtUtc = table.Column<DateTime>(type: "datetime2(7)", nullable: true),
                RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Delegation", x => x.Id);
                table.UniqueConstraint("AK_Delegation_CompanyId_Id", x => new { x.CompanyId, x.Id });
                table.CheckConstraint("CK_WorkflowDelegation_Users", "[DelegatorUserId] <> [DelegateUserId]");
                table.CheckConstraint("CK_WorkflowDelegation_Validity", "[ValidToUtc] > [ValidFromUtc]");
                table.ForeignKey(
                    name: "FK_Delegation_Company_CompanyId",
                    column: x => x.CompanyId,
                    principalSchema: "core",
                    principalTable: "Company",
                    principalColumn: "Id");
                table.ForeignKey(
                    name: "FK_Delegation_User_CompanyId_CreatedByUserId",
                    columns: x => new { x.CompanyId, x.CreatedByUserId },
                    principalSchema: "sec",
                    principalTable: "User",
                    principalColumns: CompanyIdAndIdColumns);
                table.ForeignKey(
                    name: "FK_Delegation_User_CompanyId_DeactivatedByUserId",
                    columns: x => new { x.CompanyId, x.DeactivatedByUserId },
                    principalSchema: "sec",
                    principalTable: "User",
                    principalColumns: CompanyIdAndIdColumns);
                table.ForeignKey(
                    name: "FK_Delegation_User_CompanyId_DelegateUserId",
                    columns: x => new { x.CompanyId, x.DelegateUserId },
                    principalSchema: "sec",
                    principalTable: "User",
                    principalColumns: CompanyIdAndIdColumns);
                table.ForeignKey(
                    name: "FK_Delegation_User_CompanyId_DelegatorUserId",
                    columns: x => new { x.CompanyId, x.DelegatorUserId },
                    principalSchema: "sec",
                    principalTable: "User",
                    principalColumns: CompanyIdAndIdColumns);
            });

        migrationBuilder.CreateTable(
            name: "Policy",
            schema: "wf",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                CompanyId = table.Column<long>(type: "bigint", nullable: false),
                PolicyKey = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false, collation: "Latin1_General_100_BIN2"),
                SubjectType = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false, collation: "Latin1_General_100_BIN2"),
                RequireMakerCheckerSeparation = table.Column<bool>(type: "bit", nullable: false),
                EffectiveFromUtc = table.Column<DateTime>(type: "datetime2(7)", nullable: false),
                EffectiveToUtc = table.Column<DateTime>(type: "datetime2(7)", nullable: true),
                IsActive = table.Column<bool>(type: "bit", nullable: false, defaultValue: true),
                CreatedByUserId = table.Column<long>(type: "bigint", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "datetime2(7)", nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                UpdatedByUserId = table.Column<long>(type: "bigint", nullable: true),
                UpdatedAtUtc = table.Column<DateTime>(type: "datetime2(7)", nullable: true),
                RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Policy", x => x.Id);
                table.UniqueConstraint("AK_Policy_CompanyId_Id", x => new { x.CompanyId, x.Id });
                table.CheckConstraint("CK_WorkflowPolicy_EffectiveDates", "[EffectiveToUtc] IS NULL OR [EffectiveToUtc] > [EffectiveFromUtc]");
                table.ForeignKey(
                    name: "FK_Policy_Company_CompanyId",
                    column: x => x.CompanyId,
                    principalSchema: "core",
                    principalTable: "Company",
                    principalColumn: "Id");
                table.ForeignKey(
                    name: "FK_Policy_User_CompanyId_CreatedByUserId",
                    columns: x => new { x.CompanyId, x.CreatedByUserId },
                    principalSchema: "sec",
                    principalTable: "User",
                    principalColumns: CompanyIdAndIdColumns);
                table.ForeignKey(
                    name: "FK_Policy_User_CompanyId_UpdatedByUserId",
                    columns: x => new { x.CompanyId, x.UpdatedByUserId },
                    principalSchema: "sec",
                    principalTable: "User",
                    principalColumns: CompanyIdAndIdColumns);
            });

        migrationBuilder.CreateTable(
            name: "ApprovalRoute",
            schema: "wf",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                CompanyId = table.Column<long>(type: "bigint", nullable: false),
                WorkflowPolicyId = table.Column<long>(type: "bigint", nullable: false),
                MinimumAmountInclusive = table.Column<decimal>(type: "decimal(19,3)", precision: 19, scale: 3, nullable: false),
                MaximumAmountExclusive = table.Column<decimal>(type: "decimal(19,3)", precision: 19, scale: 3, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ApprovalRoute", x => x.Id);
                table.UniqueConstraint("AK_ApprovalRoute_CompanyId_Id", x => new { x.CompanyId, x.Id });
                table.CheckConstraint("CK_WorkflowApprovalRoute_Minimum", "[MinimumAmountInclusive] >= 0");
                table.CheckConstraint("CK_WorkflowApprovalRoute_Range", "[MaximumAmountExclusive] IS NULL OR [MaximumAmountExclusive] > [MinimumAmountInclusive]");
                table.ForeignKey(
                    name: "FK_ApprovalRoute_Policy_CompanyId_WorkflowPolicyId",
                    columns: x => new { x.CompanyId, x.WorkflowPolicyId },
                    principalSchema: "wf",
                    principalTable: "Policy",
                    principalColumns: CompanyIdAndIdColumns,
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "Workflow",
            schema: "wf",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                CompanyId = table.Column<long>(type: "bigint", nullable: false),
                WorkflowPolicyId = table.Column<long>(type: "bigint", nullable: false),
                PolicyKey = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false, collation: "Latin1_General_100_BIN2"),
                SubjectType = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false, collation: "Latin1_General_100_BIN2"),
                SubjectId = table.Column<long>(type: "bigint", nullable: false),
                State = table.Column<byte>(type: "tinyint", nullable: false),
                Amount = table.Column<decimal>(type: "decimal(19,3)", precision: 19, scale: 3, nullable: false),
                MakerUserId = table.Column<long>(type: "bigint", nullable: false),
                PayloadVersion = table.Column<long>(type: "bigint", nullable: false),
                PayloadHash = table.Column<byte[]>(type: "binary(32)", maxLength: 32, nullable: false),
                CurrentStepSequence = table.Column<int>(type: "int", nullable: false),
                RequireMakerCheckerSeparation = table.Column<bool>(type: "bit", nullable: false),
                SubmittedAtUtc = table.Column<DateTime>(type: "datetime2(7)", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "datetime2(7)", nullable: false),
                RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Workflow", x => x.Id);
                table.UniqueConstraint("AK_Workflow_CompanyId_Id", x => new { x.CompanyId, x.Id });
                table.CheckConstraint("CK_Workflow_Amount", "[Amount] >= 0");
                table.CheckConstraint("CK_Workflow_CurrentStep", "[CurrentStepSequence] > 0");
                table.CheckConstraint("CK_Workflow_PayloadVersion", "[PayloadVersion] > 0");
                table.CheckConstraint("CK_Workflow_State", "[State] BETWEEN 0 AND 6");
                table.ForeignKey(
                    name: "FK_Workflow_Company_CompanyId",
                    column: x => x.CompanyId,
                    principalSchema: "core",
                    principalTable: "Company",
                    principalColumn: "Id");
                table.ForeignKey(
                    name: "FK_Workflow_Policy_CompanyId_WorkflowPolicyId",
                    columns: x => new { x.CompanyId, x.WorkflowPolicyId },
                    principalSchema: "wf",
                    principalTable: "Policy",
                    principalColumns: CompanyIdAndIdColumns);
                table.ForeignKey(
                    name: "FK_Workflow_User_CompanyId_MakerUserId",
                    columns: x => new { x.CompanyId, x.MakerUserId },
                    principalSchema: "sec",
                    principalTable: "User",
                    principalColumns: CompanyIdAndIdColumns);
            });

        migrationBuilder.CreateTable(
            name: "ApprovalRouteStep",
            schema: "wf",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                CompanyId = table.Column<long>(type: "bigint", nullable: false),
                WorkflowApprovalRouteId = table.Column<long>(type: "bigint", nullable: false),
                Sequence = table.Column<int>(type: "int", nullable: false),
                RequiredPermission = table.Column<string>(type: "nvarchar(150)", maxLength: 150, nullable: false, collation: "Latin1_General_100_BIN2")
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ApprovalRouteStep", x => x.Id);
                table.UniqueConstraint("AK_ApprovalRouteStep_CompanyId_Id", x => new { x.CompanyId, x.Id });
                table.CheckConstraint("CK_WorkflowApprovalRouteStep_Sequence", "[Sequence] > 0");
                table.ForeignKey(
                    name: "FK_ApprovalRouteStep_ApprovalRoute_CompanyId_WorkflowApprovalRouteId",
                    columns: x => new { x.CompanyId, x.WorkflowApprovalRouteId },
                    principalSchema: "wf",
                    principalTable: "ApprovalRoute",
                    principalColumns: CompanyIdAndIdColumns,
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "WorkflowStep",
            schema: "wf",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                CompanyId = table.Column<long>(type: "bigint", nullable: false),
                WorkflowInstanceId = table.Column<long>(type: "bigint", nullable: false),
                Sequence = table.Column<int>(type: "int", nullable: false),
                RequiredPermission = table.Column<string>(type: "nvarchar(150)", maxLength: 150, nullable: false, collation: "Latin1_General_100_BIN2"),
                Decision = table.Column<byte>(type: "tinyint", nullable: true),
                DecidedByUserId = table.Column<long>(type: "bigint", nullable: true),
                DelegatedFromUserId = table.Column<long>(type: "bigint", nullable: true),
                DecidedAtUtc = table.Column<DateTime>(type: "datetime2(7)", nullable: true),
                Reason = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_WorkflowStep", x => x.Id);
                table.UniqueConstraint("AK_WorkflowStep_CompanyId_Id", x => new { x.CompanyId, x.Id });
                table.CheckConstraint("CK_WorkflowStep_Decision", "[Decision] IS NULL OR [Decision] BETWEEN 0 AND 2");
                table.CheckConstraint("CK_WorkflowStep_Sequence", "[Sequence] > 0");
                table.ForeignKey(
                    name: "FK_WorkflowStep_User_CompanyId_DecidedByUserId",
                    columns: x => new { x.CompanyId, x.DecidedByUserId },
                    principalSchema: "sec",
                    principalTable: "User",
                    principalColumns: CompanyIdAndIdColumns);
                table.ForeignKey(
                    name: "FK_WorkflowStep_User_CompanyId_DelegatedFromUserId",
                    columns: x => new { x.CompanyId, x.DelegatedFromUserId },
                    principalSchema: "sec",
                    principalTable: "User",
                    principalColumns: CompanyIdAndIdColumns);
                table.ForeignKey(
                    name: "FK_WorkflowStep_Workflow_CompanyId_WorkflowInstanceId",
                    columns: x => new { x.CompanyId, x.WorkflowInstanceId },
                    principalSchema: "wf",
                    principalTable: "Workflow",
                    principalColumns: CompanyIdAndIdColumns,
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "IX_ApprovalRoute_CompanyId_WorkflowPolicyId_MinimumAmountInclusive",
            schema: "wf",
            table: "ApprovalRoute",
            columns: PolicyRouteKeyColumns,
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_ApprovalRouteStep_CompanyId_WorkflowApprovalRouteId_Sequence",
            schema: "wf",
            table: "ApprovalRouteStep",
            columns: RouteStepKeyColumns,
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_Delegation_CompanyId_CreatedByUserId",
            schema: "wf",
            table: "Delegation",
            columns: CompanyIdAndCreatedByUserIdColumns);

        migrationBuilder.CreateIndex(
            name: "IX_Delegation_CompanyId_DeactivatedByUserId",
            schema: "wf",
            table: "Delegation",
            columns: CompanyIdAndDeactivatedByUserIdColumns);

        migrationBuilder.CreateIndex(
            name: "IX_Delegation_CompanyId_DelegateUserId_RequiredPermission_IsActive",
            schema: "wf",
            table: "Delegation",
            columns: ActiveDelegatePermissionColumns);

        migrationBuilder.CreateIndex(
            name: "IX_Delegation_CompanyId_DelegatorUserId_ValidFromUtc",
            schema: "wf",
            table: "Delegation",
            columns: DelegatorValidityColumns);

        migrationBuilder.CreateIndex(
            name: "IX_Policy_CompanyId_CreatedByUserId",
            schema: "wf",
            table: "Policy",
            columns: CompanyIdAndCreatedByUserIdColumns);

        migrationBuilder.CreateIndex(
            name: "IX_Policy_CompanyId_PolicyKey_EffectiveFromUtc",
            schema: "wf",
            table: "Policy",
            columns: PolicyEffectiveKeyColumns,
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_Policy_CompanyId_SubjectType_IsActive",
            schema: "wf",
            table: "Policy",
            columns: ActiveSubjectPolicyColumns);

        migrationBuilder.CreateIndex(
            name: "IX_Policy_CompanyId_UpdatedByUserId",
            schema: "wf",
            table: "Policy",
            columns: CompanyIdAndUpdatedByUserIdColumns);

        migrationBuilder.CreateIndex(
            name: "IX_Workflow_CompanyId_MakerUserId",
            schema: "wf",
            table: "Workflow",
            columns: CompanyIdAndMakerUserIdColumns);

        migrationBuilder.CreateIndex(
            name: "IX_Workflow_CompanyId_State_UpdatedAtUtc",
            schema: "wf",
            table: "Workflow",
            columns: WorkflowStateUpdatedColumns);

        migrationBuilder.CreateIndex(
            name: "IX_Workflow_CompanyId_SubjectType_SubjectId",
            schema: "wf",
            table: "Workflow",
            columns: WorkflowSubjectColumns);

        migrationBuilder.CreateIndex(
            name: "IX_Workflow_CompanyId_WorkflowPolicyId",
            schema: "wf",
            table: "Workflow",
            columns: CompanyIdAndWorkflowPolicyIdColumns);

        migrationBuilder.CreateIndex(
            name: "IX_WorkflowStep_CompanyId_DecidedByUserId",
            schema: "wf",
            table: "WorkflowStep",
            columns: CompanyIdAndDecidedByUserIdColumns);

        migrationBuilder.CreateIndex(
            name: "IX_WorkflowStep_CompanyId_DelegatedFromUserId",
            schema: "wf",
            table: "WorkflowStep",
            columns: CompanyIdAndDelegatedFromUserIdColumns);

        migrationBuilder.CreateIndex(
            name: "IX_WorkflowStep_CompanyId_WorkflowInstanceId_Sequence",
            schema: "wf",
            table: "WorkflowStep",
            columns: WorkflowStepKeyColumns,
            unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "ApprovalRouteStep",
            schema: "wf");

        migrationBuilder.DropTable(
            name: "Delegation",
            schema: "wf");

        migrationBuilder.DropTable(
            name: "WorkflowStep",
            schema: "wf");

        migrationBuilder.DropTable(
            name: "ApprovalRoute",
            schema: "wf");

        migrationBuilder.DropTable(
            name: "Workflow",
            schema: "wf");

        migrationBuilder.DropTable(
            name: "Policy",
            schema: "wf");
    }
}
