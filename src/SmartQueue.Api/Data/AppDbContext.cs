using Microsoft.EntityFrameworkCore;
using SmartQueue.Api.Domain;

namespace SmartQueue.Api.Data;

public class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    public DbSet<Customer> Customers => Set<Customer>();


    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Customer>(entity =>
        {
            entity.ToTable("Customers");
            entity.HasKey(c => c.Id);
            entity.Property(c => c.Name).HasMaxLength(100).IsRequired();
            entity.Property(c => c.Status).HasConversion<string>().HasMaxLength(20).IsRequired();
            entity.Property(c => c.CreatedAt).IsRequired();

            // Speeds up "first waiting customer" and position lookups.
            entity.HasIndex(c => new { c.Status, c.Id });
        });
    }
}
