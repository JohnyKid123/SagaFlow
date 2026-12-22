using Microsoft.EntityFrameworkCore;
using SagaFlow.Domain.Entities;

namespace SagaFlow.Infrastructure.Persistence;

public sealed class SagaFlowDbContext : DbContext
{
    public SagaFlowDbContext(DbContextOptions<SagaFlowDbContext> options)
        : base(options)
    {
    }

    public DbSet<SagaInstance> Sagas => Set<SagaInstance>();

    public DbSet<StepExecutionRecord> StepExecutions => Set<StepExecutionRecord>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<SagaInstance>(entity =>
        {
            entity.ToTable("sagas");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Id).ValueGeneratedNever();
            entity.Property(x => x.DefinitionName).HasMaxLength(200).IsRequired();
            entity.Property(x => x.InputJson).IsRequired();
            entity.Property(x => x.IdempotencyKey).HasMaxLength(200);
            entity.Property(x => x.LeaseOwner).HasMaxLength(200);
            entity.Property(x => x.Status).HasConversion<string>().HasMaxLength(32);
            entity.Property(x => x.Version).IsConcurrencyToken();
            entity.HasIndex(x => x.IdempotencyKey).IsUnique();
            entity.HasIndex(x => x.Status);
            entity.HasIndex(x => x.UpdatedAt);
            entity.HasMany(x => x.Steps)
                .WithOne()
                .HasForeignKey(x => x.SagaInstanceId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<StepExecutionRecord>(entity =>
        {
            entity.ToTable("step_executions");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Id).ValueGeneratedNever();
            entity.Property(x => x.StepName).HasMaxLength(200).IsRequired();
            entity.Property(x => x.IdempotencyKey).HasMaxLength(300).IsRequired();
            entity.Property(x => x.Status).HasConversion<string>().HasMaxLength(32);
            entity.Property(x => x.Direction).HasConversion<string>().HasMaxLength(32);
            entity.HasIndex(x => x.IdempotencyKey).IsUnique();
            entity.HasIndex(x => new { x.SagaInstanceId, x.StepIndex, x.Direction }).IsUnique();
        });
    }
}
