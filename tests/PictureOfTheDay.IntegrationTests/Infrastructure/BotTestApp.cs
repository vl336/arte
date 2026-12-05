using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Time.Testing;
using PictureOfTheDay.Bot;
using PictureOfTheDay.Bot.Services;
using Telegram.Bot;
using Telegram.Bot.Types;
using Telegram.Bot.Types.Enums;

namespace PictureOfTheDay.IntegrationTests.Infrastructure;

public sealed class BotTestApp : IAsyncLifetime
{
    private static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(10);

    private readonly bool _useRealDataset;
    private readonly string _tempDirectory;
    private IHost? _host;
    private HttpClient? _httpClient;
    private DailyBroadcastService? _broadcastService;

    public BotTestApp() : this(useRealDataset: false)
    {
    }

    private BotTestApp(bool useRealDataset)
    {
        _useRealDataset = useRealDataset;
        _tempDirectory = Path.Combine(Path.GetTempPath(), $"potd-it-{Guid.NewGuid():N}");
        TimeProvider = new FakeTimeProvider(new DateTimeOffset(2026, 12, 2, 5, 50, 0, TimeSpan.Zero));
        Telegram = new FakeTelegramApiHandler();
    }

    public static BotTestApp WithRealDataset() => new(useRealDataset: true);

    public FakeTimeProvider TimeProvider { get; }
    public FakeTelegramApiHandler Telegram { get; }
    public BotGiven Given { get; private set; } = null!;
    public BotDbState Db { get; private set; } = null!;
    public DateOnly Today => DateOnly.FromDateTime(TimeProvider.GetUtcNow().UtcDateTime);

    public async Task InitializeAsync()
    {
        Directory.CreateDirectory(_tempDirectory);
        var dbPath = Path.Combine(_tempDirectory, "bot.db");
        var (datasetJsonPath, datasetDirectory) = _useRealDataset
            ? ResolveRealDatasetPaths()
            : CreateTestDataset(_tempDirectory);

        _httpClient = new HttpClient(Telegram);
        var botClient = new TelegramBotClient(new TelegramBotClientOptions("123456:TEST_TOKEN"), _httpClient);

        _host = BotHostBuilder.BuildHost([], builder =>
        {
            builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:DefaultConnection"] = $"Data Source={dbPath};Pooling=False",
                ["Bot:Token"] = "123456:TEST_TOKEN",
                ["Schedule:PublishTime"] = "06:00",
                ["Schedule:TimeZoneId"] = "UTC",
                ["Schedule:CheckInterval"] = "00:05:00",
                ["Content:DatasetJsonPath"] = datasetJsonPath,
                ["Content:DatasetDirectory"] = datasetDirectory
            });

            builder.Services.AddSingleton<TimeProvider>(TimeProvider);
            builder.Services.AddSingleton<ITelegramBotClient>(botClient);
        });

        await BotHostBuilder.InitializeDatabaseAsync(_host.Services);
        await _host.StartAsync();

        var scopeFactory = _host.Services.GetRequiredService<IServiceScopeFactory>();
        Given = new BotGiven(scopeFactory, TimeProvider);
        Db = new BotDbState(scopeFactory);
        _broadcastService = _host.Services.GetServices<IHostedService>().OfType<DailyBroadcastService>().Single();

        await Telegram.WaitForCommandsRegisteredAsync(DefaultTimeout);
        await WaitUntilAsync(() => _broadcastService.CompletedTicks >= 1);
    }

    public async Task DisposeAsync()
    {
        if (_host is not null)
        {
            await _host.StopAsync();
            _host.Dispose();
        }

        _httpClient?.Dispose();

        if (Directory.Exists(_tempDirectory))
        {
            Directory.Delete(_tempDirectory, recursive: true);
        }
    }

    public Task SendCommandAsync(long chatId, string text) =>
        Telegram.EnqueueUpdateAndWaitProcessedAsync(new Update
        {
            Message = new Message
            {
                Chat = new Chat { Id = chatId, Type = ChatType.Private },
                Text = text
            }
        }, DefaultTimeout);

    public Task SendGroupCommandAsync(long groupChatId, string text) =>
        Telegram.EnqueueUpdateAndWaitProcessedAsync(new Update
        {
            Message = new Message
            {
                Chat = new Chat { Id = groupChatId, Type = ChatType.Group },
                Text = text
            }
        }, DefaultTimeout);

    public Task AnswerPollAsync(long chatId, string pollId, int optionId) =>
        Telegram.EnqueueUpdateAndWaitProcessedAsync(new Update
        {
            PollAnswer = new PollAnswer
            {
                PollId = pollId,
                User = new User { Id = chatId, FirstName = "TestUser" },
                OptionIds = [optionId]
            }
        }, DefaultTimeout);

    public void AdvanceTime(TimeSpan delta) => TimeProvider.Advance(delta);

    public async Task AdvanceTimeAndWaitTickAsync(TimeSpan delta)
    {
        var beforeTicks = _broadcastService!.CompletedTicks;
        TimeProvider.Advance(delta);
        await WaitUntilAsync(() => _broadcastService.CompletedTicks > beforeTicks);
    }

    public async Task WaitUntilAsync(Func<bool> condition, TimeSpan? timeout = null) =>
        await WaitUntilAsync(() => Task.FromResult(condition()), timeout);

    public async Task WaitUntilAsync(Func<Task<bool>> condition, TimeSpan? timeout = null)
    {
        var deadline = DateTime.UtcNow + (timeout ?? DefaultTimeout);
        while (!await condition())
        {
            if (DateTime.UtcNow >= deadline)
            {
                throw new TimeoutException("Timed out waiting for expected integration test condition.");
            }

            await Task.Delay(15);
        }
    }

    private static (string DatasetJsonPath, string DatasetDirectory) ResolveRealDatasetPaths()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine(dir.FullName, "dataset", "dataset.json");
            if (File.Exists(candidate))
            {
                return (candidate, Path.Combine(dir.FullName, "dataset"));
            }

            dir = dir.Parent;
        }

        throw new DirectoryNotFoundException("Could not locate repository 'dataset/dataset.json'.");
    }

    private static (string DatasetJsonPath, string DatasetDirectory) CreateTestDataset(string rootDir)
    {
        var datasetDir = Path.Combine(rootDir, "dataset");
        var imagesDir = Path.Combine(datasetDir, "images");
        Directory.CreateDirectory(imagesDir);

        var items = new[]
        {
            new { id = 1, author = "Клод Моне", title = "Впечатление. Восход солнца", period = "1872", description = "Манифест импрессионизма.", file = "images/01.jpg" },
            new { id = 2, author = "Винсент Ван Гог", title = "Звёздная ночь", period = "1889", description = "Ночной пейзаж Сен-Реми.", file = "images/02.jpg" },
            new { id = 3, author = "Ян Вермеер", title = "Девушка с жемчужной серёжкой", period = "1665", description = "Жемчужина голландской живописи.", file = "images/03.jpg" },
            new { id = 4, author = "Сандро Боттичелли", title = "Рождение Венеры", period = "1485", description = "Шедевр Возрождения.", file = "images/04.jpg" }
        };

        byte[] minimalJpeg = [0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, 0x4A, 0x46, 0x49, 0x46, 0x00, 0x01, 0xFF, 0xD9];
        foreach (var item in items)
        {
            File.WriteAllBytes(Path.Combine(datasetDir, item.file), minimalJpeg);
        }

        var jsonPath = Path.Combine(datasetDir, "dataset.json");
        File.WriteAllText(jsonPath, JsonSerializer.Serialize(items));
        return (jsonPath, datasetDir);
    }
}
