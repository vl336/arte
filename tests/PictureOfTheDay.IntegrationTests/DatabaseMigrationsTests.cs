using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using PictureOfTheDay.Bot;
using PictureOfTheDay.Bot.Data;
using PictureOfTheDay.Bot.Data.Entities;
using PictureOfTheDay.Bot.Data.Stores;
using PictureOfTheDay.Bot.Services;
using Telegram.Bot.Types;
using Telegram.Bot.Types.Enums;

namespace PictureOfTheDay.IntegrationTests;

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
        }
        finally
        {
            Directory.SetCurrentDirectory(originalDir);
        }
    }

    [Fact]
    public async Task MessageLogService_WhenDatabaseFails_DoesNotThrow()
    {
        using var uninitializedConnection = new SqliteConnection("DataSource=:memory:");
        await uninitializedConnection.OpenAsync();

        var services = new ServiceCollection();
        services.AddDbContext<AppDbContext>(opt => opt.UseSqlite(uninitializedConnection));
        await using var provider = services.BuildServiceProvider();

        var store = new EfMessageLogStore(provider.GetRequiredService<IServiceScopeFactory>());
        var logService = new MessageLogService(
            store,
            TimeProvider.System,
            NullLogger<MessageLogService>.Instance);

        var message = new Message
        {
            Id = 1,
            Chat = new Chat { Id = 777, Type = ChatType.Private },
            Text = "/start"
        };

        // MessageLogs table does not exist in uninitializedConnection; must swallow DB error.
        await logService.LogIncomingMessageAsync(1, message, CancellationToken.None);
    }

    private static ServiceProvider BuildServices(string dbPath)
    {
        var services = new ServiceCollection();
        services.AddDbContext<AppDbContext>(options =>
            options.UseSqlite($"Data Source={dbPath};Pooling=False"));
        return services.BuildServiceProvider();
    }
}
