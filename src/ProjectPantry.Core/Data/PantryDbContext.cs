using Microsoft.EntityFrameworkCore;
using ProjectPantry.Core.Data.Entities;

namespace ProjectPantry.Core.Data;

/// <summary>
/// EF Core context for the local SQLite database. Schema changes go through migrations:
/// edit the entities/configuration here, then run
/// <c>dotnet ef migrations add &lt;Name&gt; --project src/ProjectPantry.Core --output-dir Data/Migrations</c>.
/// Create short-lived instances through <see cref="PantryDbContextFactory"/>.
/// </summary>
public class PantryDbContext(DbContextOptions<PantryDbContext> options) : DbContext(options)
{
    public DbSet<IngredientEntity> Ingredients => Set<IngredientEntity>();

    public DbSet<InventoryItemEntity> InventoryItems => Set<InventoryItemEntity>();

    public DbSet<UserSettingEntity> UserSettings => Set<UserSettingEntity>();

    public DbSet<PurchaseHistoryEntity> PurchaseHistory =>
        Set<PurchaseHistoryEntity>();

    public DbSet<ReceiptImportLedgerEntity> ReceiptImportLedger =>
        Set<ReceiptImportLedgerEntity>();

    public DbSet<IngredientAliasEntity> IngredientAliases =>
        Set<IngredientAliasEntity>();

    public DbSet<CookedMealLedgerEntity> CookedMealLedger =>
        Set<CookedMealLedgerEntity>();
    public DbSet<SavedRecipeEntity> SavedRecipes => Set<SavedRecipeEntity>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<IngredientEntity>(e =>
        {
            e.ToTable("Ingredients");
            e.HasKey(x => x.Id);

            e.Property(x => x.Name)
                .IsRequired()
                .HasMaxLength(100)
                .UseCollation("NOCASE");

            e.HasIndex(x => x.Name)
                .IsUnique();

            e.Property(x => x.Category)
                .HasMaxLength(50);

            e.Property(x => x.DefaultUnit)
                .HasConversion<string>()
                .HasMaxLength(20);

            e.Property(x => x.UpdatedAt)
                .IsConcurrencyToken();
        });

        modelBuilder.Entity<InventoryItemEntity>(e =>
        {
            e.ToTable(
                "Inventory",
                t => t.HasCheckConstraint(
                    "CK_Inventory_Quantity_NonNegative",
                    "\"Quantity\" >= 0"));

            e.HasKey(x => x.Id);

            e.Property(x => x.Unit)
                .HasConversion<string>()
                .HasMaxLength(20);

            e.Property(x => x.StorageLocation)
                .HasConversion<string>()
                .HasMaxLength(20);

            e.Property(x => x.Store)
                .HasMaxLength(100);

            e.Property(x => x.UpdatedAt)
                .IsConcurrencyToken();

            e.HasIndex(x => x.ExpirationDate);

            e.HasOne(x => x.Ingredient)
                .WithMany(i => i.InventoryItems)
                .HasForeignKey(x => x.IngredientId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<UserSettingEntity>(e =>
        {
            e.ToTable("UserSettings");
            e.HasKey(x => x.Key);

            e.Property(x => x.Key)
                .HasMaxLength(100);

            e.Property(x => x.Value)
                .IsRequired();
        });

        modelBuilder.Entity<PurchaseHistoryEntity>(e =>
        {
            e.ToTable("PurchaseHistory", t =>
            {
                t.HasCheckConstraint("CK_PurchaseHistory_Quantity_Positive", "\"Quantity\" IS NULL OR \"Quantity\" > 0");
                t.HasCheckConstraint("CK_PurchaseHistory_Quantity_Unit_Pair", "(\"Quantity\" IS NULL AND \"Unit\" IS NULL) OR (\"Quantity\" IS NOT NULL AND \"Unit\" IS NOT NULL)");
            });
            e.HasKey(x => x.Id);
            e.Property(x => x.ReceiptDescription).IsRequired();
            e.Property(x => x.IngredientName).HasMaxLength(100).UseCollation("NOCASE");
            e.Property(x => x.ClassificationStatus).HasConversion<string>().HasMaxLength(30);
            e.Property(x => x.ProductIdentifier).HasMaxLength(200);
            e.Property(x => x.Unit).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.RetailerName).HasMaxLength(100);
            e.HasIndex(x => new { x.ImportId, x.EntryId }).IsUnique();
            e.HasIndex(x => x.ReceiptId);
            e.HasIndex(x => x.PurchaseDate);
            e.HasIndex(x => x.IngredientId);
            e.HasIndex(x => x.InventoryItemId);
            e.HasIndex(x => new { x.ReceiptId, x.ImportId, x.OcrLineSequenceNumber });
            e.HasOne(x => x.Ingredient)
                .WithMany()
                .HasForeignKey(x => x.IngredientId)
                .OnDelete(DeleteBehavior.SetNull);
            e.HasOne(x => x.InventoryItem)
                .WithMany()
                .HasForeignKey(x => x.InventoryItemId)
                .OnDelete(DeleteBehavior.SetNull);
        });

        modelBuilder.Entity<ReceiptImportLedgerEntity>(e =>
        {
            e.ToTable("ReceiptImportLedger");

            e.HasKey(x => x.ImportId);

            e.Property(x => x.Fingerprint)
                .IsRequired()
                .HasMaxLength(64);

            e.HasIndex(x => x.ReceiptId);
        });

        modelBuilder.Entity<IngredientAliasEntity>(e =>
        {
            e.ToTable("IngredientAliases");
            e.HasKey(x => x.Id);

            e.Property(x => x.NormalizedKey)
                .IsRequired()
                .HasMaxLength(200);

            e.Property(x => x.IngredientName)
                .IsRequired()
                .HasMaxLength(100)
                .UseCollation("NOCASE");

            e.Property(x => x.Store)
                .HasMaxLength(100)
                .UseCollation("NOCASE");

            // SQLite treats NULLs as distinct in a unique index, so store-less rows need their own index.
            e.HasIndex(x => new { x.NormalizedKey, x.Store })
                .IsUnique()
                .HasFilter("\"Store\" IS NOT NULL");

            e.HasIndex(x => x.NormalizedKey)
                .IsUnique()
                .HasFilter("\"Store\" IS NULL")
                .HasDatabaseName("IX_IngredientAliases_NormalizedKey_NoStore");
        });

        modelBuilder.Entity<CookedMealLedgerEntity>(e =>
        {
            e.ToTable("CookedMealLedger");

            e.HasKey(x => x.SessionId);

            e.Property(x => x.Fingerprint)
                .IsRequired()
                .HasMaxLength(200);

            e.Property(x => x.DeductionsJson)
                .IsRequired();

            e.HasIndex(x => x.RecipeId);
        });

        modelBuilder.Entity<SavedRecipeEntity>(e =>
        {
            e.ToTable("SavedRecipes");
            e.HasKey(x => x.Id);
            e.Property(x => x.Title).IsRequired().HasMaxLength(200);
            e.Property(x => x.RecipeJson).IsRequired();
            e.HasIndex(x => x.SavedAt);
        });
    }

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        var stamped = StampTimestamps();

        try
        {
            return base.SaveChanges(acceptAllChangesOnSuccess);
        }
        catch
        {
            RestoreTimestamps(stamped);
            throw;
        }
    }

    public override async Task<int> SaveChangesAsync(
        bool acceptAllChangesOnSuccess,
        CancellationToken cancellationToken = default)
    {
        var stamped = StampTimestamps();

        try
        {
            return await base.SaveChangesAsync(
                acceptAllChangesOnSuccess,
                cancellationToken);
        }
        catch
        {
            RestoreTimestamps(stamped);
            throw;
        }
    }

    /// <summary>Sets the audit timestamps and returns what each entity held before, in case the save fails.</summary>
    private List<(ITimestamped Entity, DateTime CreatedAt, DateTime UpdatedAt)> StampTimestamps()
    {
        var now = DateTime.UtcNow;
        var previous = new List<(ITimestamped, DateTime, DateTime)>();

        foreach (var entry in ChangeTracker.Entries<ITimestamped>())
        {
            switch (entry.State)
            {
                case EntityState.Added:
                    previous.Add((entry.Entity, entry.Entity.CreatedAt, entry.Entity.UpdatedAt));
                    entry.Entity.CreatedAt = now;
                    entry.Entity.UpdatedAt = now;
                    break;

                case EntityState.Modified:
                    previous.Add((entry.Entity, entry.Entity.CreatedAt, entry.Entity.UpdatedAt));
                    entry.Entity.UpdatedAt = now;

                    entry.Property(nameof(ITimestamped.CreatedAt))
                        .IsModified = false;

                    break;
            }
        }

        return previous;
    }

    /// <summary>
    /// Puts the timestamps back after a failed save. UpdatedAt is the concurrency token, and
    /// repositories save the caller's own object: if it kept a timestamp that never reached the
    /// database, the caller's next attempt would be rejected as a conflict.
    /// </summary>
    private static void RestoreTimestamps(List<(ITimestamped Entity, DateTime CreatedAt, DateTime UpdatedAt)> stamped)
    {
        foreach (var (entity, createdAt, updatedAt) in stamped)
        {
            entity.CreatedAt = createdAt;
            entity.UpdatedAt = updatedAt;
        }
    }
}
