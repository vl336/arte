using Microsoft.EntityFrameworkCore;
using PictureOfTheDay.Bot.Data.Entities;

namespace PictureOfTheDay.Bot.Data;

public sealed class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    public DbSet<Subscriber> Subscribers => Set<Subscriber>();
    public DbSet<SentHistory> SentHistory => Set<SentHistory>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Subscriber>(entity =>
        {
            entity.HasKey(x => x.ChatId);
            entity.Property(x => x.ChatId).ValueGeneratedNever();
            entity.Property(x => x.SubscribedAt).IsRequired();
            entity.Property(x => x.IsActive).IsRequired();
        });

        modelBuilder.Entity<SentHistory>(entity =>
        {
            entity.HasKey(x => new { x.ArtworkId, x.ChatId, x.PublishDate });
            entity.Property(x => x.ArtworkId).HasMaxLength(128).IsRequired();
            entity.Property(x => x.PublishDate).IsRequired();
            entity.Property(x => x.UpdatedAt).IsRequired();
            entity.HasIndex(x => x.PublishDate);
        });
    }
}
