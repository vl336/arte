using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using PictureOfTheDay.Bot.Data;
using PictureOfTheDay.Bot.Data.Stores;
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

        var connectionString = builder.Configuration.GetConnectionString("DefaultConnection");
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new InvalidOperationException(
                "Database connection string is not configured. Set ConnectionStrings:DefaultConnection or ConnectionStrings__DefaultConnection environment variable.");
        }

        builder.Services.AddDbContext<AppDbContext>(options =>
            options.UseNpgsql(
                connectionString,
                npgsql => npgsql.EnableRetryOnFailure(5, TimeSpan.FromSeconds(10), null)));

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

        builder.Services.AddSingleton<ISubscriberStore, EfSubscriberStore>();
        builder.Services.AddSingleton<ISentHistoryStore, EfSentHistoryStore>();
        builder.Services.AddSingleton<IMessageLogStore, EfMessageLogStore>();
        builder.Services.AddSingleton<IMessageLogService, MessageLogService>();
        builder.Services.AddSingleton<ITelegramSender, TelegramBotSender>();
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
        await db.Database.MigrateAsync(cancellationToken);
    }
}
