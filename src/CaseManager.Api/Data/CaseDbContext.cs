using CaseManager.Api.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace CaseManager.Api.Data;

public class CaseDbContext(DbContextOptions<CaseDbContext> options) : DbContext(options)
{
    public DbSet<ServiceCase> Cases => Set<ServiceCase>();
    public DbSet<CaseEvent> CaseEvents => Set<CaseEvent>();

    protected override void ConfigureConventions(ModelConfigurationBuilder builder)
    {
        // Timestamps are stored as UTC; restore the kind on read so JSON carries the "Z".
        builder.Properties<DateTime>().HaveConversion<UtcConverter>();
        builder.Properties<DateTime?>().HaveConversion<NullableUtcConverter>();
    }

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<ServiceCase>(e =>
        {
            e.ToTable("Cases");
            e.Property(x => x.Title).HasMaxLength(120);
            e.Property(x => x.Description).HasMaxLength(2000);
            e.Property(x => x.Category).HasMaxLength(60);
            e.Property(x => x.Department).HasMaxLength(60);
            e.Property(x => x.Location).HasMaxLength(200);
            e.Property(x => x.CreatedBy).HasMaxLength(60);
            e.Property(x => x.AssignedTo).HasMaxLength(60);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Priority).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Version).IsConcurrencyToken();
            e.Ignore(x => x.Reference);
            e.Ignore(x => x.IsOpen);
            e.HasIndex(x => new { x.Department, x.Status });
            e.HasIndex(x => x.CreatedBy);
            e.HasIndex(x => x.AssignedTo);
            // The audit history must outlive any accidental delete attempt.
            e.HasMany(x => x.Events).WithOne().HasForeignKey(x => x.CaseId).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<CaseEvent>(e =>
        {
            e.ToTable("CaseEvents");
            e.Property(x => x.Type).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.FromStatus).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.ToStatus).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Actor).HasMaxLength(60);
            e.Property(x => x.Note).HasMaxLength(2000);
        });
    }

    private sealed class UtcConverter() : ValueConverter<DateTime, DateTime>(
        v => v.ToUniversalTime(), v => DateTime.SpecifyKind(v, DateTimeKind.Utc));

    private sealed class NullableUtcConverter() : ValueConverter<DateTime?, DateTime?>(
        v => v.HasValue ? v.Value.ToUniversalTime() : v,
        v => v.HasValue ? DateTime.SpecifyKind(v.Value, DateTimeKind.Utc) : v);
}

/// <summary>Lets <c>dotnet ef migrations</c> build the SQL Server model without a database.</summary>
public class DesignTimeFactory : IDesignTimeDbContextFactory<CaseDbContext>
{
    public CaseDbContext CreateDbContext(string[] args) => new(
        new DbContextOptionsBuilder<CaseDbContext>()
            .UseSqlServer("Server=localhost;Database=CaseManager;Integrated Security=true;TrustServerCertificate=true")
            .Options);
}
