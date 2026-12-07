using InventoryMvcApp.Models;
using Microsoft.EntityFrameworkCore;

namespace InventoryMvcApp.Data;

// thiss databaseee starts empty...!
public class ApplicationDbContext : DbContext
{
    public ApplicationDbContext(DbContextOptions<ApplicationDbContext> options) : base(options)
    {
    }

    public DbSet<Category> Categories => Set<Category>();
    public DbSet<Equipment> Equipments => Set<Equipment>();
    public DbSet<Borrower> Borrowers => Set<Borrower>();
    public DbSet<BorrowRecord> BorrowRecords => Set<BorrowRecord>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Category>(category =>
        {
            category.Property(c => c.Name).UseCollation("NOCASE");
            category.HasIndex(c => c.Name).IsUnique();
        });

        modelBuilder.Entity<Borrower>(borrower =>
        {
            borrower.Property(b => b.IdNumber).UseCollation("NOCASE");
            borrower.HasIndex(b => b.IdNumber).IsUnique();
        });

        modelBuilder.Entity<Equipment>(equipment =>
        {
            equipment.HasIndex(e => e.AssetTag).IsUnique();

            // Two requests that read the same stock cannot both write it.
            equipment.Property(e => e.AvailableStock).IsConcurrencyToken();

            equipment.HasOne(e => e.Category)
                .WithMany(c => c.Equipments)
                .HasForeignKey(e => e.CategoryId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<BorrowRecord>(record =>
        {
            // Stops a record from being returned twice by simultaneous requests.
            record.Property(r => r.IsReturned).IsConcurrencyToken();

            // Controllers block deletes while loans are active; returned history is removed with its parent.
            record.HasOne(r => r.Equipment)
                .WithMany(e => e.BorrowRecords)
                .HasForeignKey(r => r.EquipmentId)
                .OnDelete(DeleteBehavior.Cascade);

            record.HasOne(r => r.Borrower)
                .WithMany(b => b.BorrowRecords)
                .HasForeignKey(r => r.BorrowerId)
                .OnDelete(DeleteBehavior.Cascade);
        });
    }
}