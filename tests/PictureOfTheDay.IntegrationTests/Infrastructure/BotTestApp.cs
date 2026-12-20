using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Time.Testing;
using PictureOfTheDay.Bot;
using Telegram.Bot;
using Telegram.Bot.Types;
using Telegram.Bot.Types.Enums;

namespace PictureOfTheDay.IntegrationTests.Infrastructure;

public sealed class BotTestApp : IAsyncLifetime, IAsyncDisposable
{
    private static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan DefaultCheckInterval = TimeSpan.FromMinutes(5);
    private static long _nextChatId = 10_000;

    private readonly PostgresContainerFixture _postgres;
    private readonly bool _useRealDataset;
    private readonly string _publishTime;
    private readonly Action<string>? _configureThemes;
    private readonly string _tempDirectory;
    private readonly string _databaseName;
    private readonly ObservableTimeProvider _observableTimeProvider;
    private string? _connectionString;
    private IHost? _host;
    private bool _hostStarted;
    private HttpClient? _httpClient;

    public BotTestApp(PostgresContainerFixture postgres) : this(postgres, useRealDataset: false, publishTime: "06:00", configureThemes: null)
    {
    }

    private BotTestApp(PostgresContainerFixture postgres, bool useRealDataset, string publishTime, Action<string>? configureThemes)
    {
        _postgres = postgres;
        _useRealDataset = useRealDataset;
        _publishTime = publishTime;
        _configureThemes = configureThemes;
        _tempDirectory = Path.Combine(Path.GetTempPath(), $"potd-it-{Guid.NewGuid():N}");
        _databaseName = $"potd_it_{Guid.NewGuid():N}";
        TimeProvider = new FakeTimeProvider(new DateTimeOffset(2026, 12, 2, 5, 55, 0, TimeSpan.Zero));
        _observableTimeProvider = new ObservableTimeProvider(TimeProvider, DefaultCheckInterval);
        Telegram = new FakeTelegramApiHandler();
    }

    public static BotTestApp WithRealDataset(PostgresContainerFixture postgres) => new(postgres, useRealDataset: true, publishTime: "06:00", configureThemes: null);
    public static BotTestApp WithPublishTime(PostgresContainerFixture postgres, string publishTime) => new(postgres, useRealDataset: false, publishTime: publishTime, configureThemes: null);
    public static BotTestApp WithThemes(PostgresContainerFixture postgres, Action<string> configureThemes) => new(postgres, useRealDataset: false, publishTime: "06:00", configureThemes: configureThemes);

    public FakeTimeProvider TimeProvider { get; }
    public FakeTelegramApiHandler Telegram { get; }
    public BotGiven Given { get; private set; } = null!;
    public BotDbState Db { get; private set; } = null!;
    public DateOnly Today => DateOnly.FromDateTime(TimeProvider.GetUtcNow().UtcDateTime);

    public async Task InitializeAsync()
    {
        Directory.CreateDirectory(_tempDirectory);
        _connectionString = await _postgres.CreateDatabaseAsync(_databaseName);
        var datasetDirectory = _useRealDataset
            ? ResolveRealDatasetDirectory()
            : CreateTestDataset(_tempDirectory);

        var configValues = new Dictionary<string, string?>
        {
            ["ConnectionStrings:DefaultConnection"] = _connectionString,
            ["Bot:Token"] = "123456:TEST_TOKEN",
            ["Schedule:PublishTime"] = _publishTime,
            ["Schedule:CheckInterval"] = DefaultCheckInterval.ToString(),
            [$"Content:Datasets:{PictureOfTheDay.Core.Content.DatasetNames.Paintings}"] = datasetDirectory
        };

        if (_configureThemes is not null)
        {
            var themesRoot = Path.Combine(_tempDirectory, "dataset", "themes");
            Directory.CreateDirectory(themesRoot);
            _configureThemes(themesRoot);
            foreach (var themeDir in Directory.GetDirectories(themesRoot))
            {
                var themeName = Path.GetFileName(themeDir);
                configValues[$"Content:Datasets:{themeName}"] = themeDir;
            }
        }

        _httpClient = new HttpClient(Telegram);
        var botClient = new TelegramBotClient(new TelegramBotClientOptions("123456:TEST_TOKEN"), _httpClient);

        _host = BotHostBuilder.BuildHost([], builder =>
        {
            builder.Configuration.Sources.Clear();
            builder.Configuration.AddInMemoryCollection(configValues);

            builder.Services.AddSingleton<TimeProvider>(_observableTimeProvider);
            builder.Services.AddSingleton<ITelegramBotClient>(botClient);
        });

        await BotHostBuilder.InitializeDatabaseAsync(_host.Services);
        await _host.StartAsync();
        _hostStarted = true;

        var scopeFactory = _host.Services.GetRequiredService<IServiceScopeFactory>();
        Given = new BotGiven(scopeFactory, TimeProvider, NewChatId);
        Db = new BotDbState(scopeFactory);

        await Telegram.WaitForCommandsRegisteredAsync(DefaultTimeout);
        await _observableTimeProvider.WaitForBroadcastTimerCreatedAsync(DefaultTimeout);
    }

    public long NewChatId() => Interlocked.Increment(ref _nextChatId);

    public async Task DisposeAsync()
    {
        if (_host is not null)
        {
            if (_hostStarted)
            {
                using var stopCts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                await _host.StopAsync(stopCts.Token);
            }

            _host.Dispose();
        }

        _httpClient?.Dispose();

        if (Directory.Exists(_tempDirectory))
        {
            Directory.Delete(_tempDirectory, recursive: true);
        }

        await _postgres.DropDatabaseAsync(_databaseName, _connectionString);
    }

    ValueTask IAsyncDisposable.DisposeAsync() => new(DisposeAsync());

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

    public async Task AdvanceTimeAsync(TimeSpan delta)
    {
        TimeProvider.Advance(delta);
        await Task.Delay(50);
    }

    /// <summary>
    /// Advances time from the initial 05:55 UTC to the scheduled 06:00 UTC publish time.
    /// </summary>
    public Task AdvanceToPublishTimeAsync() => AdvanceTimeAsync(TimeSpan.FromMinutes(5));

    /// <summary>
    /// Advances time by one broadcast scheduler interval (5 minutes).
    /// </summary>
    public Task AdvanceToNextBroadcastTickAsync() => AdvanceTimeAsync(TimeSpan.FromMinutes(5));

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

    public async Task<T> WaitUntilAsync<T>(
        Func<Task<T?>> fetch,
        Func<T?, bool> condition,
        TimeSpan? timeout = null)
    {
        var deadline = DateTime.UtcNow + (timeout ?? DefaultTimeout);
        while (true)
        {
            var value = await fetch();
            if (condition(value))
            {
                return value!;
            }

            if (DateTime.UtcNow >= deadline)
            {
                throw new TimeoutException("Timed out waiting for expected integration test condition.");
            }

            await Task.Delay(15);
        }
    }

    private static string ResolveRealDatasetDirectory()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine(dir.FullName, "dataset", "paintings");
            if (Directory.Exists(candidate))
            {
                return candidate;
            }

            dir = dir.Parent;
        }

        throw new DirectoryNotFoundException("Could not locate repository 'dataset/paintings'.");
    }

    private static string CreateTestDataset(string rootDir)
    {
        var datasetDir = Path.Combine(rootDir, "dataset", "paintings");
        Directory.CreateDirectory(datasetDir);

        var items = new[]
        {
            new { id = 1, author = "Клод Моне", title = "Впечатление. Восход солнца", period = "1872", description = "Манифест импрессионизма.", file = "01.jpg" },
            new { id = 2, author = "Винсент Ван Гог", title = "Звёздная ночь", period = "1889", description = "Ночной пейзаж Сен-Реми.", file = "02.jpg" },
            new { id = 3, author = "Ян Вермеер", title = "Девушка с жемчужной серёжкой", period = "1665", description = "Жемчужина голландской живописи.", file = "03.jpg" },
            new { id = 4, author = "Сандро Боттичелли", title = "Рождение Венеры", period = "1485", description = "Шедевр Возрождения.", file = "04.jpg" }
        };

        byte[] minimalJpeg = [0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, 0x4A, 0x46, 0x49, 0x46, 0x00, 0x01, 0xFF, 0xD9];
        foreach (var item in items)
        {
            File.WriteAllBytes(Path.Combine(datasetDir, item.file), minimalJpeg);
            var stem = Path.GetFileNameWithoutExtension(item.file);
            File.WriteAllText(Path.Combine(datasetDir, $"{stem}.json"), JsonSerializer.Serialize(item));
        }

        return datasetDir;
    }

    private sealed class ObservableTimeProvider(FakeTimeProvider inner, TimeSpan expectedCheckInterval) : TimeProvider
    {
        private readonly TaskCompletionSource _broadcastTimerCreated = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task WaitForBroadcastTimerCreatedAsync(TimeSpan timeout) =>
            _broadcastTimerCreated.Task.WaitAsync(timeout);

        public override DateTimeOffset GetUtcNow() => inner.GetUtcNow();
        public override TimeZoneInfo LocalTimeZone => inner.LocalTimeZone;
        public override long GetTimestamp() => inner.GetTimestamp();

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            var timer = inner.CreateTimer(callback, state, dueTime, period);
            if (dueTime == expectedCheckInterval)
            {
                _broadcastTimerCreated.TrySetResult();
            }

            return timer;
        }
    }
}
