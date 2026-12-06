using LedgerFlow.Domain.Entities;
using LedgerFlow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace LedgerFlow.Infrastructure.Persistence.Configurations;

public sealed class ApplicationUserConfiguration : IEntityTypeConfiguration<ApplicationUser>
{
    public void Configure(EntityTypeBuilder<ApplicationUser> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("User", "sec");
        builder.HasKey(x => x.Id);
        builder.HasAlternateKey(x => new { x.CompanyId, x.Id });
        builder.HasIndex(x => new { x.CompanyId, x.Username }).IsUnique();

        builder.Property(x => x.Username).HasMaxLength(100).UseCollation(DatabaseTextSemantics.BusinessCodeCollation);
        builder.Property(x => x.DisplayName).HasMaxLength(200);
        builder.Property(x => x.PasswordHash).HasMaxLength(512);
        builder.Property(x => x.IsActive).HasDefaultValue(true);
        builder.Property(x => x.LockoutEndUtc).HasColumnType("datetime2(7)");
        builder.Property(x => x.LastLoginAtUtc).HasColumnType("datetime2(7)");
        builder.Property(x => x.CreatedAtUtc).HasColumnType("datetime2(7)").HasDefaultValueSql("SYSUTCDATETIME()");
        builder.Property(x => x.RowVersion).IsRowVersion();

        builder.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.NoAction);
    }
}

public sealed class SecurityRoleConfiguration : IEntityTypeConfiguration<SecurityRole>
{
    public void Configure(EntityTypeBuilder<SecurityRole> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("Role", "sec");
        builder.HasKey(x => x.Id);
        builder.HasAlternateKey(x => new { x.CompanyId, x.Id });
        builder.HasIndex(x => new { x.CompanyId, x.Name }).IsUnique();

        builder.Property(x => x.Name).HasMaxLength(100);
        builder.Property(x => x.CreatedAtUtc).HasColumnType("datetime2(7)").HasDefaultValueSql("SYSUTCDATETIME()");
        builder.Property(x => x.RowVersion).IsRowVersion();

        builder.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.NoAction);
    }
}

public sealed class PermissionDefinitionConfiguration : IEntityTypeConfiguration<PermissionDefinition>
{
    public void Configure(EntityTypeBuilder<PermissionDefinition> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("Permission", "sec");
        builder.HasKey(x => x.Id);
        builder.HasIndex(x => x.PermissionKey).IsUnique();
        builder.Property(x => x.PermissionKey).HasMaxLength(150).UseCollation(DatabaseTextSemantics.BusinessCodeCollation);
        builder.Property(x => x.Description).HasMaxLength(300);
    }
}

public sealed class UserRoleConfiguration : IEntityTypeConfiguration<UserRole>
{
    public void Configure(EntityTypeBuilder<UserRole> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("UserRole", "sec");
        builder.HasKey(x => new { x.UserId, x.RoleId });

        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<SecurityRole>().WithMany().HasForeignKey(x => x.RoleId).OnDelete(DeleteBehavior.NoAction);
    }
}

public sealed class RolePermissionDefinitionConfiguration : IEntityTypeConfiguration<RolePermissionAssignment>
{
    public void Configure(EntityTypeBuilder<RolePermissionAssignment> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("RolePermission", "sec");
        builder.HasKey(x => new { x.RoleId, x.PermissionId });

        builder.HasOne<SecurityRole>().WithMany().HasForeignKey(x => x.RoleId).OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<PermissionDefinition>().WithMany().HasForeignKey(x => x.PermissionId).OnDelete(DeleteBehavior.NoAction);
    }
}
