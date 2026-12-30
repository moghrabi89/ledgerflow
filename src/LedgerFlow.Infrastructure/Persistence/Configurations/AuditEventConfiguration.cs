using LedgerFlow.Domain.Entities;
using LedgerFlow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace LedgerFlow.Infrastructure.Persistence.Configurations;

public sealed class AuditEventConfiguration : IEntityTypeConfiguration<AuditEvent>
{
    public void Configure(EntityTypeBuilder<AuditEvent> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("AuditEvent", "audit", table =>
        {
            table.HasTrigger("TR_AuditEvent_AppendOnly");
        });
        builder.HasKey(x => x.Id);
        builder.HasIndex(x => new { x.CompanyId, x.OccurredAtUtc });
        builder.HasIndex(x => x.CorrelationId);

        builder.Property(x => x.EventType).HasMaxLength(80).UseCollation(DatabaseTextSemantics.BusinessCodeCollation);
        builder.Property(x => x.EntityType).HasMaxLength(80).UseCollation(DatabaseTextSemantics.BusinessCodeCollation);
        builder.Property(x => x.DocumentNo).HasMaxLength(40).UseCollation(DatabaseTextSemantics.BusinessCodeCollation);
        builder.Property(x => x.OccurredAtUtc).HasColumnType("datetime2(7)");
        builder.Property(x => x.ClientMachine).HasMaxLength(128);
        builder.Property(x => x.Reason).HasMaxLength(1000);
        builder.Property(x => x.BeforeJson).HasColumnType("nvarchar(max)");
        builder.Property(x => x.AfterJson).HasColumnType("nvarchar(max)");
        builder.Property(x => x.PayloadHash).HasColumnType("varbinary(32)").HasMaxLength(32);

        builder.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<ApplicationUser>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.UserId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.NoAction);
    }
}
