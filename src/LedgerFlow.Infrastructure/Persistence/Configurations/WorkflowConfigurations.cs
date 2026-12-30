using LedgerFlow.Domain.Entities;
using LedgerFlow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace LedgerFlow.Infrastructure.Persistence.Configurations;

public sealed class WorkflowPolicyConfiguration : IEntityTypeConfiguration<WorkflowPolicy>
{
    public void Configure(EntityTypeBuilder<WorkflowPolicy> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.ToTable("Policy", "wf", table =>
        {
            table.HasCheckConstraint("CK_WorkflowPolicy_EffectiveDates", "[EffectiveToUtc] IS NULL OR [EffectiveToUtc] > [EffectiveFromUtc]");
            table.HasTrigger("TR_WorkflowPolicy_ImmutableDeactivated");
        });
        builder.HasKey(x => x.Id);
        builder.HasAlternateKey(x => new { x.CompanyId, x.Id });
        builder.HasIndex(x => new { x.CompanyId, x.PolicyKey, x.EffectiveFromUtc }).IsUnique();
        builder.HasIndex(x => new { x.CompanyId, x.SubjectType, x.IsActive });
        builder.Property(x => x.PolicyKey).HasMaxLength(100).UseCollation(DatabaseTextSemantics.BusinessCodeCollation);
        builder.Property(x => x.SubjectType).HasMaxLength(100).UseCollation(DatabaseTextSemantics.BusinessCodeCollation);
        builder.Property(x => x.EffectiveFromUtc).HasColumnType("datetime2(7)");
        builder.Property(x => x.EffectiveToUtc).HasColumnType("datetime2(7)");
        builder.Property(x => x.IsActive).HasDefaultValue(true);
        builder.Property(x => x.CreatedAtUtc).HasColumnType("datetime2(7)").HasDefaultValueSql("SYSUTCDATETIME()");
        builder.Property(x => x.UpdatedAtUtc).HasColumnType("datetime2(7)");
        builder.Property(x => x.RowVersion).IsRowVersion();
        builder.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<ApplicationUser>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.CreatedByUserId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id }).OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<ApplicationUser>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.UpdatedByUserId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id }).OnDelete(DeleteBehavior.NoAction);
    }
}

public sealed class WorkflowApprovalRouteConfiguration : IEntityTypeConfiguration<WorkflowApprovalRoute>
{
    public void Configure(EntityTypeBuilder<WorkflowApprovalRoute> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.ToTable("ApprovalRoute", "wf", table =>
        {
            table.HasCheckConstraint("CK_WorkflowApprovalRoute_Minimum", "[MinimumAmountInclusive] >= 0");
            table.HasCheckConstraint("CK_WorkflowApprovalRoute_Range", "[MaximumAmountExclusive] IS NULL OR [MaximumAmountExclusive] > [MinimumAmountInclusive]");
            table.HasTrigger("TR_WorkflowApprovalRoute_AppendOnly");
        });
        builder.HasKey(x => x.Id);
        builder.HasAlternateKey(x => new { x.CompanyId, x.Id });
        builder.HasIndex(x => new { x.CompanyId, x.WorkflowPolicyId, x.MinimumAmountInclusive }).IsUnique();
        builder.Property(x => x.MinimumAmountInclusive).HasPrecision(19, 3);
        builder.Property(x => x.MaximumAmountExclusive).HasPrecision(19, 3);
        builder.HasOne<WorkflowPolicy>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.WorkflowPolicyId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id }).OnDelete(DeleteBehavior.Cascade);
    }
}

public sealed class WorkflowApprovalRouteStepConfiguration : IEntityTypeConfiguration<WorkflowApprovalRouteStep>
{
    public void Configure(EntityTypeBuilder<WorkflowApprovalRouteStep> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.ToTable("ApprovalRouteStep", "wf", table =>
        {
            table.HasCheckConstraint("CK_WorkflowApprovalRouteStep_Sequence", "[Sequence] > 0");
            table.HasTrigger("TR_WorkflowApprovalRouteStep_AppendOnly");
        });
        builder.HasKey(x => x.Id);
        builder.HasAlternateKey(x => new { x.CompanyId, x.Id });
        builder.HasIndex(x => new { x.CompanyId, x.WorkflowApprovalRouteId, x.Sequence }).IsUnique();
        builder.Property(x => x.RequiredPermission).HasMaxLength(150).UseCollation(DatabaseTextSemantics.BusinessCodeCollation);
        builder.HasOne<WorkflowApprovalRoute>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.WorkflowApprovalRouteId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id }).OnDelete(DeleteBehavior.Cascade);
    }
}

public sealed class WorkflowInstanceConfiguration : IEntityTypeConfiguration<WorkflowInstance>
{
    public void Configure(EntityTypeBuilder<WorkflowInstance> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.ToTable("Workflow", "wf", table =>
        {
            table.HasCheckConstraint("CK_Workflow_State", "[State] BETWEEN 0 AND 6");
            table.HasCheckConstraint("CK_Workflow_Amount", "[Amount] >= 0");
            table.HasCheckConstraint("CK_Workflow_PayloadVersion", "[PayloadVersion] > 0");
            table.HasCheckConstraint("CK_Workflow_CurrentStep", "[CurrentStepSequence] > 0");
            table.HasTrigger("TR_Workflow_ImmutableFinalized");
        });
        builder.HasKey(x => x.Id);
        builder.HasAlternateKey(x => new { x.CompanyId, x.Id });
        builder.HasIndex(x => new { x.CompanyId, x.SubjectType, x.SubjectId });
        builder.HasIndex(x => new { x.CompanyId, x.State, x.UpdatedAtUtc });
        builder.Property(x => x.PolicyKey).HasMaxLength(100).UseCollation(DatabaseTextSemantics.BusinessCodeCollation);
        builder.Property(x => x.SubjectType).HasMaxLength(100).UseCollation(DatabaseTextSemantics.BusinessCodeCollation);
        builder.Property(x => x.Amount).HasPrecision(19, 3);
        builder.Property(x => x.PayloadHash).HasColumnType("binary(32)").HasMaxLength(32);
        builder.Property(x => x.SubmittedAtUtc).HasColumnType("datetime2(7)");
        builder.Property(x => x.UpdatedAtUtc).HasColumnType("datetime2(7)");
        builder.Property(x => x.RowVersion).IsRowVersion();
        builder.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<WorkflowPolicy>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.WorkflowPolicyId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id }).OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<ApplicationUser>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.MakerUserId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id }).OnDelete(DeleteBehavior.NoAction);
    }
}

public sealed class WorkflowInstanceStepConfiguration : IEntityTypeConfiguration<WorkflowInstanceStep>
{
    public void Configure(EntityTypeBuilder<WorkflowInstanceStep> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.ToTable("WorkflowStep", "wf", table =>
        {
            table.HasCheckConstraint("CK_WorkflowStep_Sequence", "[Sequence] > 0");
            table.HasCheckConstraint("CK_WorkflowStep_Decision", "[Decision] IS NULL OR [Decision] BETWEEN 0 AND 2");
            table.HasTrigger("TR_WorkflowStep_ImmutableDecided");
        });
        builder.HasKey(x => x.Id);
        builder.HasAlternateKey(x => new { x.CompanyId, x.Id });
        builder.HasIndex(x => new { x.CompanyId, x.WorkflowInstanceId, x.Sequence }).IsUnique();
        builder.Property(x => x.RequiredPermission).HasMaxLength(150).UseCollation(DatabaseTextSemantics.BusinessCodeCollation);
        builder.Property(x => x.DecidedAtUtc).HasColumnType("datetime2(7)");
        builder.Property(x => x.Reason).HasMaxLength(1000);
        builder.HasOne<WorkflowInstance>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.WorkflowInstanceId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id }).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<ApplicationUser>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.DecidedByUserId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id }).OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<ApplicationUser>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.DelegatedFromUserId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id }).OnDelete(DeleteBehavior.NoAction);
    }
}

public sealed class WorkflowDelegationConfiguration : IEntityTypeConfiguration<WorkflowDelegation>
{
    public void Configure(EntityTypeBuilder<WorkflowDelegation> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.ToTable("Delegation", "wf", table =>
        {
            table.HasCheckConstraint("CK_WorkflowDelegation_Users", "[DelegatorUserId] <> [DelegateUserId]");
            table.HasCheckConstraint("CK_WorkflowDelegation_Validity", "[ValidToUtc] > [ValidFromUtc]");
            table.HasTrigger("TR_WorkflowDelegation_ImmutableDeactivated");
        });
        builder.HasKey(x => x.Id);
        builder.HasAlternateKey(x => new { x.CompanyId, x.Id });
        builder.HasIndex(x => new { x.CompanyId, x.DelegateUserId, x.RequiredPermission, x.IsActive });
        builder.HasIndex(x => new { x.CompanyId, x.DelegatorUserId, x.ValidFromUtc });
        builder.Property(x => x.RequiredPermission).HasMaxLength(150).UseCollation(DatabaseTextSemantics.BusinessCodeCollation);
        builder.Property(x => x.ValidFromUtc).HasColumnType("datetime2(7)");
        builder.Property(x => x.ValidToUtc).HasColumnType("datetime2(7)");
        builder.Property(x => x.IsActive).HasDefaultValue(true);
        builder.Property(x => x.Reason).HasMaxLength(1000);
        builder.Property(x => x.CreatedAtUtc).HasColumnType("datetime2(7)").HasDefaultValueSql("SYSUTCDATETIME()");
        builder.Property(x => x.DeactivatedAtUtc).HasColumnType("datetime2(7)");
        builder.Property(x => x.RowVersion).IsRowVersion();
        builder.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<ApplicationUser>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.DelegatorUserId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id }).OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<ApplicationUser>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.DelegateUserId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id }).OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<ApplicationUser>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.CreatedByUserId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id }).OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<ApplicationUser>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.DeactivatedByUserId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id }).OnDelete(DeleteBehavior.NoAction);
    }
}
