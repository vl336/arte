using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PictureOfTheDay.Bot;
using PictureOfTheDay.Bot.Data;
using PictureOfTheDay.Bot.Data.Entities;

namespace PictureOfTheDay.Tests;

public sealed class DatabaseMigrationsTests : IAsyncLifetime
{
    private readonly string _tempDirectory = Path.Combine(Path.GetTempPath(), $"potd-mig-{Guid.NewGuid():N}");

    public Task InitializeAsync()
    {
        Directory.CreateDirectory(_tempDirectory);
        return Task.CompletedTask;
    }

    public Task DisposeAsync()
    {
        if (Directory.Exists(_tempDirectory))
        {
            Directory.Delete(_tempDirectory, recursive: true);
        }

        return Task.CompletedTask;
    }

    [Fact]
    public async Task InitializeDatabaseAsync_FreshDatabase_AppliesMigrationsAndIsWritable()
    {
        var dbPath = Path.Combine(_tempDirectory, "fresh.db");
        await using var services = BuildServices(dbPath);

        await BotHostBuilder.InitializeDatabaseAsync(services);
        // Calling a second time must be idempotent
        await BotHostBuilder.InitializeDatabaseAsync(services);

        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var applied = (await db.Database.GetAppliedMigrationsAsync()).ToList();
        var pending = (await db.Database.GetPendingMigrationsAsync()).ToList();

        Assert.NotEmpty(applied);
        Assert.Empty(pending);
        Assert.False(db.Database.HasPendingModelChanges());

        db.Subscribers.Add(new Subscriber
        {
            ChatId = 100,
            SubscribedAt = DateTimeOffset.UtcNow,
            IsActive = true
        });
        await db.SaveChangesAsync();

        Assert.Equal(1, await db.Subscribers.CountAsync());
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task InitializeDatabaseAsync_LegacyDatabase_BaselinesAndUpgradesSchema(
        bool createEmptyMigrationsTable,
        bool includePollColumns)
    {
        var dbPath = Path.Combine(_tempDirectory, $"legacy-{Guid.NewGuid():N}.db");
        var connectionString = $"Data Source={dbPath};Pooling=False";

        await using (var connection = new SqliteConnection(connectionString))
        {
            await connection.OpenAsync();
            await using var cmd = connection.CreateCommand();
            var extraCols = includePollColumns
                ? """
                    , AuthorPollId TEXT NULL
                    , AuthorCorrectOptionId INTEGER NULL
                    , AuthorSelectedOptionId INTEGER NULL
                    , AuthorAnsweredAt TEXT NULL
                    , TitlePollId TEXT NULL
                    , TitleCorrectOptionId INTEGER NULL
                    , TitleSelectedOptionId INTEGER NULL
                    , TitleAnsweredAt TEXT NULL
                  """
                : string.Empty;

            var migrationsTableSql = createEmptyMigrationsTable
                ? """
                  CREATE TABLE "__EFMigrationsHistory" (
                      "MigrationId" TEXT NOT NULL CONSTRAINT "PK___EFMigrationsHistory" PRIMARY KEY,
                      "ProductVersion" TEXT NOT NULL
                  );
                  """
                : string.Empty;

            cmd.CommandText = $"""
                CREATE TABLE Subscribers (
                    ChatId INTEGER NOT NULL CONSTRAINT PK_Subscribers PRIMARY KEY,
                    SubscribedAt TEXT NOT NULL,
                    IsActive INTEGER NOT NULL
                );
                CREATE TABLE SentHistory (
                    ArtworkId TEXT NOT NULL,
                    ChatId INTEGER NOT NULL,
                    PublishDate TEXT NOT NULL,
                    IsPhotoSent INTEGER NOT NULL,
                    IsAuthorQuizSent INTEGER NOT NULL,
                    IsTitleQuizSent INTEGER NOT NULL,
                    UpdatedAt TEXT NOT NULL
                    {extraCols},
                    CONSTRAINT PK_SentHistory PRIMARY KEY (ArtworkId, ChatId, PublishDate)
                );
                {migrationsTableSql}
                INSERT INTO Subscribers (ChatId, SubscribedAt, IsActive)
                VALUES (42, '2026-12-01T00:00:00+00:00', 1);
                INSERT INTO SentHistory (ArtworkId, ChatId, PublishDate, IsPhotoSent, IsAuthorQuizSent, IsTitleQuizSent, UpdatedAt)
                VALUES ('001', 42, '2026-12-01', 1, 1, 1, '2026-12-01T06:00:00+00:00');
                """;
            await cmd.ExecuteNonQueryAsync();
        }

        await using var services = BuildServices(dbPath);
        await BotHostBuilder.InitializeDatabaseAsync(services);

        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var applied = (await db.Database.GetAppliedMigrationsAsync()).ToList();
        var pending = (await db.Database.GetPendingMigrationsAsync()).ToList();
        Assert.NotEmpty(applied);
        Assert.Empty(pending);

        var subscriber = await db.Subscribers.SingleAsync(x => x.ChatId == 42);
        Assert.True(subscriber.IsActive);

        var history = await db.SentHistory.SingleAsync(x => x.ChatId == 42 && x.ArtworkId == "001");
        history.AuthorPollId = "poll-123";
        await db.SaveChangesAsync();

        var reloaded = await db.SentHistory.AsNoTracking().SingleAsync(x => x.AuthorPollId == "poll-123");
        Assert.Equal("001", reloaded.ArtworkId);
    }

    [Fact]
    public void AppDbContextFactory_CreateDbContext_ReturnsContextWithMigrations()
    {
        var originalDir = Directory.GetCurrentDirectory();
        Directory.SetCurrentDirectory(_tempDirectory);
        try
        {
            var factory = new AppDbContextFactory();
            using var db = factory.CreateDbContext([]);

            Assert.NotEmpty(db.Database.GetMigrations());
            Assert.False(db.Database.HasPendingModelChanges());
            Assert.True(Directory.Exists(Path.Combine(_tempDirectory, "data")));
        }
        finally
        {
            Directory.SetCurrentDirectory(originalDir);
        }
    }

    private static ServiceProvider BuildServices(string dbPath)
    {
        var services = new ServiceCollection();
        services.AddDbContext<AppDbContext>(options =>
            options.UseSqlite($"Data Source={dbPath};Pooling=False"));
        return services.BuildServiceProvider();
    }
}
