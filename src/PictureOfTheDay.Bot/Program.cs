using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using PictureOfTheDay.Bot.Data;
using PictureOfTheDay.Bot.Options;
using PictureOfTheDay.Bot.Services;
using PictureOfTheDay.Core.Content;
using Telegram.Bot;
using Telegram.Bot.Polling;

var builder = Host.CreateApplicationBuilder(args);

builder.Services.Configure<BotOptions>(builder.Configuration.GetSection(BotOptions.SectionName));
builder.Services.Configure<ScheduleOptions>(builder.Configuration.GetSection(ScheduleOptions.SectionName));
builder.Services.Configure<ContentOptions>(builder.Configuration.GetSection(ContentOptions.SectionName));

builder.Services.AddSingleton(TimeProvider.System);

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

builder.Services.AddSingleton<IContentCatalog, ContentCatalog>();

builder.Services.AddSingleton<ITelegramBotClient>(sp =>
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

var host = builder.Build();

using (var scope = host.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    await db.Database.EnsureCreatedAsync();
    if (db.Database.IsSqlite())
    {
        await db.Database.ExecuteSqlRawAsync("PRAGMA journal_mode=WAL; PRAGMA busy_timeout=5000;");
    }
}

await host.RunAsync();
