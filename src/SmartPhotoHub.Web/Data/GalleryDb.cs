using Microsoft.EntityFrameworkCore;
using SmartPhotoHub.Web.Models;

namespace SmartPhotoHub.Web.Data;

public sealed class GalleryDb(DbContextOptions<GalleryDb> options) : DbContext(options)
{
    public DbSet<Photo> Photos => Set<Photo>();
    public DbSet<PhotoTag> PhotoTags => Set<PhotoTag>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        builder.Entity<Photo>(e =>
        {
            e.Property(x => x.FileName).HasMaxLength(200);
            e.Property(x => x.Description).HasMaxLength(1000).UseCollation("Latin1_General_100_CI_AS_SC");
            e.Property(x => x.Provider).HasMaxLength(20);
            e.Property(x => x.MimeType).HasMaxLength(20);
            e.Property(x => x.DemoKey).HasMaxLength(100);
            e.HasIndex(x => x.StorageId).IsUnique();
            e.HasIndex(x => x.DemoKey).IsUnique();
            e.HasIndex(x => x.UploadedAt);
            e.ToTable(t => t.HasCheckConstraint("CK_Photo_Confidence", "[DescriptionConfidence] BETWEEN 0 AND 1"));
        });
        builder.Entity<PhotoTag>(e =>
        {
            e.Property(x => x.Name).HasMaxLength(80).UseCollation("Latin1_General_100_CI_AS_SC");
            e.HasIndex(x => new { x.Name, x.PhotoId }).IsUnique();
            e.HasOne(x => x.Photo).WithMany(x => x.Tags).HasForeignKey(x => x.PhotoId).OnDelete(DeleteBehavior.Cascade);
            e.ToTable(t => t.HasCheckConstraint("CK_PhotoTag_Confidence", "[Confidence] BETWEEN 0 AND 1"));
        });
    }
}

public sealed class GalleryDesignFactory : Microsoft.EntityFrameworkCore.Design.IDesignTimeDbContextFactory<GalleryDb>
{
    public GalleryDb CreateDbContext(string[] args) => new(new DbContextOptionsBuilder<GalleryDb>()
        .UseSqlServer(Environment.GetEnvironmentVariable("ConnectionStrings__DefaultConnection")
            ?? "Server=127.0.0.1;Database=SmartPhotoHub;Integrated Security=true;Encrypt=true;TrustServerCertificate=false")
        .Options);
}
