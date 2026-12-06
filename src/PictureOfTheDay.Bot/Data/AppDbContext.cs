using Microsoft.EntityFrameworkCore;
using PictureOfTheDay.Bot.Data.Entities;

namespace PictureOfTheDay.Bot.Data;

public sealed class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    public DbSet<Subscriber> Subscribers => Set<Subscriber>();
    public DbSet<SentHistory> SentHistory => Set<SentHistory>();
    public DbSet<MessageLog> MessageLogs => Set<MessageLog>();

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
            entity.Property(x => x.AuthorPollId).HasMaxLength(128);
            entity.Property(x => x.TitlePollId).HasMaxLength(128);
            entity.HasIndex(x => x.PublishDate);
            entity.HasIndex(x => x.AuthorPollId);
            entity.HasIndex(x => x.TitlePollId);
        });

        modelBuilder.Entity<MessageLog>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Id).ValueGeneratedOnAdd();
            entity.Property(x => x.Direction)
                .HasConversion<string>()
                .HasMaxLength(16)
                .IsRequired();
            entity.Property(x => x.IsSuccess).IsRequired();
            entity.Property(x => x.ErrorMessage).HasMaxLength(2048);
            entity.Property(x => x.ChatType).HasMaxLength(32).IsRequired();
            entity.Property(x => x.ChatUsername).HasMaxLength(128);
            entity.Property(x => x.FromUsername).HasMaxLength(128);
            entity.Property(x => x.FromFirstName).HasMaxLength(128);
            entity.Property(x => x.FromLastName).HasMaxLength(128);
            entity.Property(x => x.MessageType).HasMaxLength(32).IsRequired();
            entity.Property(x => x.Command).HasMaxLength(64);
            entity.Property(x => x.MediaFileName).HasMaxLength(256);
            entity.Property(x => x.PollId).HasMaxLength(128);
            entity.Property(x => x.LoggedAt).IsRequired();

            entity.HasIndex(x => x.LoggedAt);
            entity.HasIndex(x => x.FromUserId);
            entity.HasIndex(x => new { x.ChatId, x.LoggedAt });
        });
    }
}
