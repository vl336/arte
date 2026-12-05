using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using PictureOfTheDay.Bot.Data;
using PictureOfTheDay.Bot.Options;
using PictureOfTheDay.Bot.Services;
using PictureOfTheDay.Core.Content;
using Telegram.Bot;
using Telegram.Bot.Polling;

namespace PictureOfTheDay.Bot;

public static class BotHostBuilder
{
    public static IHost BuildHost(string[] args, Action<HostApplicationBuilder>? configureBuilder = null)
    {
        var builder = Host.CreateApplicationBuilder(args);
        configureBuilder?.Invoke(builder);

        builder.Services.Configure<BotOptions>(builder.Configuration.GetSection(BotOptions.SectionName));
        builder.Services.Configure<ScheduleOptions>(builder.Configuration.GetSection(ScheduleOptions.SectionName));
        builder.Services.Configure<ContentOptions>(builder.Configuration.GetSection(ContentOptions.SectionName));

        builder.Services.TryAddSingleton(TimeProvider.System);

        var connectionString = builder.Configuration.GetConnectionString("DefaultConnection") ?? "Data Source=data/bot.db";
        var sqliteBuilder = new SqliteConnectionStringBuilder(connectionString);
        if (!string.IsNullOrWhiteSpace(sqliteBuilder.DataSource) && sqliteBuilder.DataSource != ":memory:")
        {
            var dbDirectory = Path.GetDirectoryName(Path.GetFullPath(sqliteBuilder.DataSource));
            if (!string.IsNullOrEmpty(dbDirectory))
            {
                Directory.CreateDirectory(dbDirectory);
            }
        }

        builder.Services.AddDbContext<AppDbContext>(options => options.UseSqlite(connectionString));

        builder.Services.TryAddSingleton<IContentCatalog, ContentCatalog>();

        builder.Services.TryAddSingleton<ITelegramBotClient>(sp =>
        {
            var botOptions = sp.GetRequiredService<IOptions<BotOptions>>().Value;
            var token = !string.IsNullOrWhiteSpace(botOptions.Token)
                ? botOptions.Token
                : builder.Configuration["BOT_TOKEN"];

            if (string.IsNullOrWhiteSpace(token))
            {
                throw new InvalidOperationException(
                    "Bot token is not configured. Set BOT_TOKEN or Bot__Token environment variable.");
            }

            return new TelegramBotClient(token);
        });

        builder.Services.AddSingleton<ITelegramSender, TelegramBotSender>();
        builder.Services.AddSingleton<IScheduleClock, ScheduleClock>();
        builder.Services.AddSingleton<IArtworkDeliveryService, ArtworkDeliveryService>();
        builder.Services.AddSingleton<IUpdateHandler, TelegramUpdateHandler>();
        builder.Services.AddHostedService<TelegramPollingService>();
        builder.Services.AddHostedService<DailyBroadcastService>();

        return builder.Build();
    }

    public static async Task InitializeDatabaseAsync(
        IServiceProvider services,
        CancellationToken cancellationToken = default)
    {
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Database.EnsureCreatedAsync(cancellationToken);
        if (db.Database.IsSqlite())
        {
            await db.Database.ExecuteSqlRawAsync("PRAGMA journal_mode=WAL;", cancellationToken);
            await EnsureSentHistorySchemaAsync(db, cancellationToken);
        }
    }

    private static async Task EnsureSentHistorySchemaAsync(AppDbContext db, CancellationToken cancellationToken)
    {
        var connection = db.Database.GetDbConnection();
        if (connection.State != System.Data.ConnectionState.Open)
        {
            await connection.OpenAsync(cancellationToken);
        }

        var existingColumns = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        await using (var command = connection.CreateCommand())
        {
            command.CommandText = "PRAGMA table_info('SentHistory');";
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                existingColumns.Add(reader.GetString(1));
            }
        }

        (string Name, string AlterSql)[] expectedColumns =
        [
            ("AuthorPollId", "ALTER TABLE SentHistory ADD COLUMN AuthorPollId TEXT NULL;"),
            ("AuthorCorrectOptionId", "ALTER TABLE SentHistory ADD COLUMN AuthorCorrectOptionId INTEGER NULL;"),
            ("AuthorSelectedOptionId", "ALTER TABLE SentHistory ADD COLUMN AuthorSelectedOptionId INTEGER NULL;"),
            ("AuthorAnsweredAt", "ALTER TABLE SentHistory ADD COLUMN AuthorAnsweredAt TEXT NULL;"),
            ("TitlePollId", "ALTER TABLE SentHistory ADD COLUMN TitlePollId TEXT NULL;"),
            ("TitleCorrectOptionId", "ALTER TABLE SentHistory ADD COLUMN TitleCorrectOptionId INTEGER NULL;"),
            ("TitleSelectedOptionId", "ALTER TABLE SentHistory ADD COLUMN TitleSelectedOptionId INTEGER NULL;"),
            ("TitleAnsweredAt", "ALTER TABLE SentHistory ADD COLUMN TitleAnsweredAt TEXT NULL;")
        ];

        foreach (var (name, alterSql) in expectedColumns)
        {
            if (!existingColumns.Contains(name))
            {
                await db.Database.ExecuteSqlRawAsync(alterSql, cancellationToken);
            }
        }

        await db.Database.ExecuteSqlRawAsync(
            "CREATE INDEX IF NOT EXISTS IX_SentHistory_AuthorPollId ON SentHistory (AuthorPollId);",
            cancellationToken);
        await db.Database.ExecuteSqlRawAsync(
            "CREATE INDEX IF NOT EXISTS IX_SentHistory_TitlePollId ON SentHistory (TitlePollId);",
            cancellationToken);
    }
}
