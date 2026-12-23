using LedgerFlow.Domain.Entities;
using LedgerFlow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace LedgerFlow.Infrastructure.Persistence.Configurations;

public sealed class CompanyConfiguration : IEntityTypeConfiguration<Company>
{
    public void Configure(EntityTypeBuilder<Company> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("Company", "core", table =>
            table.HasCheckConstraint("CK_Company_CurrencyScale", "[CurrencyScale] BETWEEN 0 AND 6"));
        builder.HasKey(x => x.Id);
        builder.HasIndex(x => x.Code).IsUnique();

        builder.Property(x => x.Code).HasMaxLength(20).UseCollation(DatabaseTextSemantics.BusinessCodeCollation);
        builder.Property(x => x.NameEn).HasMaxLength(200);
        builder.Property(x => x.NameAr).HasMaxLength(200);
        builder.Property(x => x.TaxRegistrationNo).HasMaxLength(50);
        builder.Property(x => x.NationalOrCompanyNo).HasMaxLength(50);
        builder.Property(x => x.BaseCurrencyCode).HasColumnType("char(3)").HasDefaultValue("JOD");
        builder.Property(x => x.CurrencyScale).HasDefaultValue((byte)3);
        builder.Property(x => x.IsActive).HasDefaultValue(true);
        builder.Property(x => x.CreatedAtUtc).HasColumnType("datetime2(7)").HasDefaultValueSql("SYSUTCDATETIME()");
        builder.Property(x => x.ActivityNumber).HasMaxLength(64);
        builder.Property(x => x.SellerCity).HasMaxLength(128);
        builder.Property(x => x.SellerPostalCode).HasMaxLength(32);
        builder.Property(x => x.SellerGovernorate).HasMaxLength(128);
        builder.Property(x => x.SellerCountryCode).HasMaxLength(2);
        builder.Property(x => x.RowVersion).IsRowVersion();
    }
}

public sealed class CompanySettingsConfiguration : IEntityTypeConfiguration<CompanySettings>
{
    public void Configure(EntityTypeBuilder<CompanySettings> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("CompanySettings", "core");
        builder.HasKey(x => x.CompanyId);
        builder.Property(x => x.RetentionYears).HasDefaultValue((short)5);
        builder.Property(x => x.TimeZoneId).HasMaxLength(100);
        builder.Property(x => x.ReportHeaderEn).HasMaxLength(200);
        builder.Property(x => x.ReportHeaderAr).HasMaxLength(200);
        builder.Property(x => x.ReportLogoAssetName).HasMaxLength(128);
        builder.Property(x => x.CreatedAtUtc).HasColumnType("datetime2(7)").HasDefaultValueSql("SYSUTCDATETIME()");
        builder.Property(x => x.UpdatedAtUtc).HasColumnType("datetime2(7)").HasDefaultValueSql("SYSUTCDATETIME()");
        builder.Property(x => x.RowVersion).IsRowVersion();

        builder.HasOne<Company>()
            .WithOne()
            .HasForeignKey<CompanySettings>(x => x.CompanyId)
            .OnDelete(DeleteBehavior.NoAction);
    }
}

public sealed class ApplicationReleaseConfiguration : IEntityTypeConfiguration<ApplicationRelease>
{
    public void Configure(EntityTypeBuilder<ApplicationRelease> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("ApplicationRelease", "core");
        builder.HasKey(x => x.Id);
        builder.HasAlternateKey(x => new { x.CompanyId, x.Id });
        builder.Property(x => x.ApplicationVersion).HasMaxLength(40);
        builder.Property(x => x.SchemaVersion).HasMaxLength(80);
        builder.Property(x => x.BuildSha256).HasColumnType("varbinary(32)").HasMaxLength(32);
        builder.Property(x => x.InstalledAtUtc).HasColumnType("datetime2(7)");
        builder.Property(x => x.Notes).HasMaxLength(1000);

        builder.HasOne<Company>()
            .WithMany()
            .HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.NoAction);
    }
}

public sealed class CommandExecutionConfiguration : IEntityTypeConfiguration<CommandExecution>
{
    public void Configure(EntityTypeBuilder<CommandExecution> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("CommandExecution", "core", table =>
        {
            table.HasCheckConstraint("CK_CommandExecution_Status", "[Status] IN (0,1)");
            table.HasCheckConstraint(
                "CK_CommandExecution_Completion",
                "([Status] = 0 AND [CompletedAtUtc] IS NULL) OR ([Status] = 1 AND [CompletedAtUtc] IS NOT NULL)");
        });
        builder.HasKey(x => x.Id);
        builder.HasAlternateKey(x => new { x.CompanyId, x.Id });
        builder.HasIndex(x => new { x.CompanyId, x.CommandId }).IsUnique();
        builder.HasIndex(x => new { x.CompanyId, x.CreatedAtUtc });

        builder.Property(x => x.CommandType).HasMaxLength(80);
        builder.Property(x => x.TargetEntityType).HasMaxLength(50);
        builder.Property(x => x.RequestHash).HasColumnType("binary(32)").HasMaxLength(32);
        builder.Property(x => x.ResultPayloadJson).HasMaxLength(2000);
        builder.Property(x => x.CreatedAtUtc).HasColumnType("datetime2(7)").HasDefaultValueSql("SYSUTCDATETIME()");
        builder.Property(x => x.CompletedAtUtc).HasColumnType("datetime2(7)");

        builder.HasOne<Company>()
            .WithMany()
            .HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.NoAction);
    }
}
