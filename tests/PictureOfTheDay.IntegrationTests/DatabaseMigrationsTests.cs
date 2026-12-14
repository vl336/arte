using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using PictureOfTheDay.Bot;
using PictureOfTheDay.Bot.Data;
using PictureOfTheDay.Bot.Data.Entities;
using PictureOfTheDay.Bot.Data.Stores;
using PictureOfTheDay.Bot.Services;
using PictureOfTheDay.IntegrationTests.Infrastructure;
using Telegram.Bot.Types;
using Telegram.Bot.Types.Enums;

namespace PictureOfTheDay.IntegrationTests;

[Collection(PostgresCollection.Name)]
public sealed class DatabaseMigrationsTests(PostgresContainerFixture postgres)
{
    [Fact]
    public async Task InitializeDatabaseAsync_FreshDatabase_AppliesMigrationsAndIsWritable()
    {
        var dbName = $"potd_mig_{Guid.NewGuid():N}";
        var connectionString = await postgres.CreateDatabaseAsync(dbName);
        try
        {
            await using var services = BuildServices(connectionString);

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
        finally
        {
            await postgres.DropDatabaseAsync(dbName, connectionString);
        }
    }

    [Fact]
    public void AppDbContextFactory_CreateDbContext_ReturnsContextWithMigrations()
    {
        var factory = new AppDbContextFactory();
        using var db = factory.CreateDbContext([]);

        Assert.NotEmpty(db.Database.GetMigrations());
        Assert.False(db.Database.HasPendingModelChanges());
    }

    [Fact]
    public async Task MessageLogService_WhenDatabaseFails_DoesNotThrow()
    {
        var dbName = $"potd_mig_fail_{Guid.NewGuid():N}";
        var connectionString = await postgres.CreateDatabaseAsync(dbName);
        try
        {
            // Intentionally configure UseNpgsql without EnableRetryOnFailure so the test fails fast.
            await using var provider = BuildServices(connectionString);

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

            // MessageLogs table does not exist in unmigrated DB; must swallow DB error.
            await logService.LogIncomingMessageAsync(1, message, CancellationToken.None);
        }
        finally
        {
            await postgres.DropDatabaseAsync(dbName, connectionString);
        }
    }

    [Fact]
    public void BuildHost_WithoutConnectionString_ThrowsInvalidOperationException()
    {
        var ex = Assert.Throws<InvalidOperationException>(() =>
            BotHostBuilder.BuildHost([], builder =>
                builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["ConnectionStrings:DefaultConnection"] = ""
                })));

        Assert.Contains("DefaultConnection", ex.Message);
    }

    private static ServiceProvider BuildServices(string connectionString)
    {
        var services = new ServiceCollection();
        services.AddDbContext<AppDbContext>(options => options.UseNpgsql(connectionString));
        return services.BuildServiceProvider();
    }
}
