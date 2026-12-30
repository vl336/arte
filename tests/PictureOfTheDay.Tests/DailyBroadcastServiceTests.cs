using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using PictureOfTheDay.Bot.Options;
using PictureOfTheDay.Bot.Services;
using PictureOfTheDay.Core.Content;
using PictureOfTheDay.Core.Models;
using PictureOfTheDay.Tests.Fakes;
using Telegram.Bot.Types.Enums;

namespace PictureOfTheDay.Tests;

public sealed class DailyBroadcastServiceTests
{
    private readonly InMemorySentHistoryStore _sentHistoryStore;
    private readonly InMemorySubscriberStore _subscriberStore;
    private readonly FakeTimeProvider _timeProvider;
    private readonly FakeTelegramSender _sender;
    private readonly FakeContentCatalog _catalog;
    private readonly FakeSchedulePlanner _schedulePlanner;

    public DailyBroadcastServiceTests()
    {
        _sentHistoryStore = new InMemorySentHistoryStore();
        _subscriberStore = new InMemorySubscriberStore(_sentHistoryStore);
        _timeProvider = new FakeTimeProvider(new DateTimeOffset(2026, 12, 2, 9, 55, 0, TimeSpan.Zero));
        _sender = new FakeTelegramSender();
        _catalog = new FakeContentCatalog();
        _schedulePlanner = new FakeSchedulePlanner(_catalog);
    }

    private DailyBroadcastService CreateService(string publishTime = "10:00")
    {
        var options = Microsoft.Extensions.Options.Options.Create(new ScheduleOptions
        {
            PublishTime = publishTime,
            CheckInterval = TimeSpan.FromMinutes(5)
        });

        var subscriberService = new SubscriberService(
            _subscriberStore,
            _timeProvider,
            NullLogger<SubscriberService>.Instance);

        var activeSender = new ActiveSubscriberTelegramSender(
            _sender,
            subscriberService,
            NullLogger<ActiveSubscriberTelegramSender>.Instance);

        var deliveryService = new ArtworkDeliveryService(
            _sentHistoryStore,
            _catalog,
            activeSender,
            _timeProvider);

        return new DailyBroadcastService(
            _subscriberStore,
            _schedulePlanner,
            deliveryService,
            _timeProvider,
            options,
            NullLogger<DailyBroadcastService>.Instance);
    }

    [Fact]
    public async Task ProcessTickAsync_BeforeTargetTime_DoesNotSendAnything()
    {
        await SeedSubscriberAsync(chatId: 1001, isActive: true);
        _catalog.Add(new DateOnly(2026, 12, 2), CreateArtwork("art-1"));

        var service = CreateService("10:00");
        await service.ProcessTickAsync(CancellationToken.None);

        Assert.Empty(_sender.SentEvents);
    }

    [Fact]
    public async Task ProcessTickAsync_AtOrAfterTargetTime_SendsAll3MessagesAndRecordsHistory()
    {
        await SeedSubscriberAsync(chatId: 1001, isActive: true);
        await SeedSubscriberAsync(chatId: 1002, isActive: false); // inactive must be skipped
        _catalog.Add(new DateOnly(2026, 12, 2), CreateArtwork("art-1"));

        _timeProvider.Advance(TimeSpan.FromMinutes(7)); // 10:02 UTC >= 10:00 UTC
        var service = CreateService("10:00");

        await service.ProcessTickAsync(CancellationToken.None);

        Assert.Equal(3, _sender.SentEvents.Count);
        Assert.Equal("photo:1001", _sender.SentEvents[0]);
        Assert.Equal("poll:1001:author?", _sender.SentEvents[1]);
        Assert.Equal("poll:1001:title?", _sender.SentEvents[2]);

        // Second tick on same day must not resend
        await service.ProcessTickAsync(CancellationToken.None);
        Assert.Equal(3, _sender.SentEvents.Count);

        var history = Assert.Single(_sentHistoryStore.Items);
        Assert.True(history.IsPhotoSent);
        Assert.True(history.IsAuthorQuizSent);
        Assert.True(history.IsTitleQuizSent);
        Assert.Equal("poll-1001-1", history.AuthorPollId);
        Assert.Equal(0, history.AuthorCorrectOptionId);
        Assert.Equal("poll-1001-2", history.TitlePollId);
        Assert.Equal(1, history.TitleCorrectOptionId);
    }

    [Fact]
    public async Task ProcessTickAsync_PartialDeliveryFailure_ResumesOnlyMissingSteps()
    {
        await SeedSubscriberAsync(chatId: 2001, isActive: true);
        _catalog.Add(new DateOnly(2026, 12, 2), CreateArtwork("art-1"));

        _timeProvider.Advance(TimeSpan.FromMinutes(10)); // 10:05 UTC
        var service = CreateService("10:00");

        // Fail on the 2nd message (AuthorQuiz)
        _sender.FailOnCallNumber = 2;
        await service.ProcessTickAsync(CancellationToken.None);

        Assert.Single(_sender.SentEvents);
        Assert.Equal("photo:2001", _sender.SentEvents[0]);

        // Recover and run next tick -> should send ONLY author quiz and title quiz
        _sender.FailOnCallNumber = null;
        await service.ProcessTickAsync(CancellationToken.None);

        Assert.Equal(3, _sender.SentEvents.Count);
        Assert.Equal("poll:2001:author?", _sender.SentEvents[1]);
        Assert.Equal("poll:2001:title?", _sender.SentEvents[2]);

        var history = Assert.Single(_sentHistoryStore.Items);
        Assert.False(string.IsNullOrEmpty(history.AuthorPollId));
        Assert.Equal(0, history.AuthorCorrectOptionId);
        Assert.False(string.IsNullOrEmpty(history.TitlePollId));
        Assert.Equal(1, history.TitleCorrectOptionId);
    }

    [Fact]
    public async Task ProcessTickAsync_BotBlockedByUser_DeactivatesSubscriber()
    {
        await SeedSubscriberAsync(chatId: 3001, isActive: true);
        await SeedSubscriberAsync(chatId: 3002, isActive: true);
        _catalog.Add(new DateOnly(2026, 12, 2), CreateArtwork("art-1"));

        _sender.BlockedChatIds.Add(3001);
        _timeProvider.Advance(TimeSpan.FromMinutes(10));
        var service = CreateService("10:00");

        await service.ProcessTickAsync(CancellationToken.None);

        // 3002 still received all 3 messages
        Assert.Equal(3, _sender.SentEvents.Count);
        Assert.All(_sender.SentEvents, e => Assert.Contains(":3002", e));

        var blockedSub = _subscriberStore.Subscribers[3001];
        Assert.False(blockedSub.IsActive);
    }

    [Fact]
    public async Task ProcessTickAsync_NextDayRollover_DeliversNextDayArtwork()
    {
        await SeedSubscriberAsync(chatId: 4001, isActive: true);
        _catalog.Add(new DateOnly(2026, 12, 2), CreateArtwork("art-1"));
        _catalog.Add(new DateOnly(2026, 12, 3), CreateArtwork("art-2"));

        _timeProvider.Advance(TimeSpan.FromMinutes(10)); // 2026-12-02 10:05
        var service = CreateService("10:00");

        await service.ProcessTickAsync(CancellationToken.None);
        Assert.Equal(3, _sender.SentEvents.Count);

        // Advance 24 hours -> 2026-12-03 10:05
        _timeProvider.Advance(TimeSpan.FromDays(1));
        await service.ProcessTickAsync(CancellationToken.None);
        Assert.Equal(6, _sender.SentEvents.Count);
    }

    [Fact]
    public async Task ProcessTickAsync_WithPreMessage_SendsPreMessageFirstAndResumesOnPartialFailure()
    {
        await SeedSubscriberAsync(chatId: 5001, isActive: true);
        _catalog.Add(new DateOnly(2026, 12, 2), CreateArtwork("art-1"));
        _schedulePlanner.SetPreMessage(new DateOnly(2026, 12, 2), "<b>Неделя импрессионизма</b>");

        _timeProvider.Advance(TimeSpan.FromMinutes(10)); // 10:05 UTC
        var service = CreateService("10:00");

        // Fail on the 2nd call (photo, right after pre-message succeeded)
        _sender.FailOnCallNumber = 2;
        await service.ProcessTickAsync(CancellationToken.None);

        Assert.Single(_sender.SentEvents);
        Assert.Equal("text:5001:Html:<b>Неделя импрессионизма</b>", _sender.SentEvents[0]);

        var partialHistory = Assert.Single(_sentHistoryStore.Items);
        Assert.True(partialHistory.IsPreMessageSent);
        Assert.False(partialHistory.IsPhotoSent);

        // Recover and run next tick -> must NOT resend pre-message, only photo + 2 quizzes
        _sender.FailOnCallNumber = null;
        await service.ProcessTickAsync(CancellationToken.None);

        Assert.Equal(4, _sender.SentEvents.Count);
        Assert.Equal("photo:5001", _sender.SentEvents[1]);
        Assert.Equal("poll:5001:author?", _sender.SentEvents[2]);
        Assert.Equal("poll:5001:title?", _sender.SentEvents[3]);

        // Third tick must not resend anything
        await service.ProcessTickAsync(CancellationToken.None);
        Assert.Equal(4, _sender.SentEvents.Count);
    }

    [Fact]
    public async Task ProcessTickAsync_WhenArtworkChangesSameDay_SkipsSubscriberWithPhotoSentForOtherArtwork()
    {
        var today = new DateOnly(2026, 12, 2);
        await SeedSubscriberAsync(chatId: 6001, isActive: true); // full delivery for art-1
        await SeedSubscriberAsync(chatId: 6002, isActive: true); // photo sent for art-1, quizzes failed
        await SeedSubscriberAsync(chatId: 6003, isActive: true); // nothing sent yet today

        _sentHistoryStore.AddOrUpdate(new PictureOfTheDay.Bot.Data.Entities.SentHistory
        {
            ArtworkId = "art-1",
            ChatId = 6001,
            PublishDate = today,
            IsPhotoSent = true,
            IsAuthorQuizSent = true,
            IsTitleQuizSent = true,
            UpdatedAt = _timeProvider.GetUtcNow()
        });
        _sentHistoryStore.AddOrUpdate(new PictureOfTheDay.Bot.Data.Entities.SentHistory
        {
            ArtworkId = "art-1",
            ChatId = 6002,
            PublishDate = today,
            IsPhotoSent = true,
            IsAuthorQuizSent = false,
            IsTitleQuizSent = false,
            UpdatedAt = _timeProvider.GetUtcNow()
        });

        _catalog.Add(today, CreateArtwork("art-2"));
        _schedulePlanner.SetPreMessage(today, "<b>Replacement</b>");
        _timeProvider.Advance(TimeSpan.FromMinutes(10)); // 10:05 UTC

        var service = CreateService("10:00");
        await service.ProcessTickAsync(CancellationToken.None);

        // 6001 and 6002 already received a photo today, so only 6003 gets art-2 (including pre-message).
        Assert.Equal(4, _sender.SentEvents.Count);
        Assert.All(_sender.SentEvents, e => Assert.Contains(":6003", e));
    }

    [Fact]
    public async Task ProcessTickAsync_WhenArtworkChangesSameDay_StillDeliversIfOnlyPreMessageWasSent()
    {
        var today = new DateOnly(2026, 12, 2);
        await SeedSubscriberAsync(chatId: 7001, isActive: true);

        _sentHistoryStore.AddOrUpdate(new PictureOfTheDay.Bot.Data.Entities.SentHistory
        {
            ArtworkId = "art-1",
            ChatId = 7001,
            PublishDate = today,
            IsPreMessageSent = true,
            IsPhotoSent = false,
            UpdatedAt = _timeProvider.GetUtcNow()
        });

        _catalog.Add(today, CreateArtwork("art-2"));
        _timeProvider.Advance(TimeSpan.FromMinutes(10)); // 10:05 UTC

        var service = CreateService("10:00");
        await service.ProcessTickAsync(CancellationToken.None);

        Assert.Equal(3, _sender.SentEvents.Count);
        Assert.All(_sender.SentEvents, e => Assert.Contains(":7001", e));
    }

    [Theory]
    [InlineData("")]
    [InlineData("9:00")]
    [InlineData("25:00")]
    [InlineData("10:60")]
    [InlineData("not-a-time")]
    public void Constructor_InvalidPublishTime_ThrowsInvalidOperationException(string invalidTime)
    {
        var ex = Assert.Throws<InvalidOperationException>(() => CreateService(invalidTime));
        Assert.Contains("Schedule:PublishTime", ex.Message);
    }

    [Fact]
    public async Task ProcessTickAsync_NoArtworkForToday_DoesNotDeliverAnything()
    {
        await SeedSubscriberAsync(chatId: 8001, isActive: true);
        _timeProvider.Advance(TimeSpan.FromMinutes(10)); // 10:05 UTC >= 10:00 UTC

        var service = CreateService("10:00");
        await service.ProcessTickAsync(CancellationToken.None);

        Assert.Empty(_sender.SentEvents);
    }

    [Fact]
    public async Task ProcessTickAsync_TransientFailureAndTimeoutForOneSubscriber_ContinuesToRemainingSubscribers()
    {
        await SeedSubscriberAsync(chatId: 8101, isActive: true);
        await SeedSubscriberAsync(chatId: 8102, isActive: true);
        await SeedSubscriberAsync(chatId: 8103, isActive: true);
        _catalog.Add(new DateOnly(2026, 12, 2), CreateArtwork("art-1"));

        _sender.ExceptionByChatId[8101] = new InvalidOperationException("Temporary error");
        _sender.ExceptionByChatId[8102] = new TaskCanceledException("HttpClient timeout");
        _timeProvider.Advance(TimeSpan.FromMinutes(10));

        var service = CreateService("10:00");
        await service.ProcessTickAsync(CancellationToken.None);

        // Subscriber 8103 still receives all 3 messages; 8101 and 8102 remain active for retry.
        Assert.Equal(3, _sender.SentEvents.Count);
        Assert.All(_sender.SentEvents, e => Assert.Contains(":8103", e));
        Assert.True(_subscriberStore.Subscribers[8101].IsActive);
        Assert.True(_subscriberStore.Subscribers[8102].IsActive);
    }

    [Fact]
    public async Task ProcessTickAsync_WhenCancelledDuringDeliveryLoop_StopsAndRethrows()
    {
        await SeedSubscriberAsync(chatId: 8201, isActive: true);
        await SeedSubscriberAsync(chatId: 8202, isActive: true);
        _catalog.Add(new DateOnly(2026, 12, 2), CreateArtwork("art-1"));

        using var cts = new CancellationTokenSource();
        _sender.OnBeforeSend = chatId =>
        {
            if (chatId == 8201)
            {
                cts.Cancel();
                cts.Token.ThrowIfCancellationRequested();
            }
        };

        _timeProvider.Advance(TimeSpan.FromMinutes(10));
        var service = CreateService("10:00");

        await Assert.ThrowsAsync<OperationCanceledException>(() => service.ProcessTickAsync(cts.Token));
        Assert.Empty(_sender.SentEvents);
    }

    [Fact]
    public async Task ExecuteAsync_RunsInitialAndPeriodicTicksAndSurvivesUnhandledTickException()
    {
        await SeedSubscriberAsync(chatId: 8301, isActive: true);
        var today = new DateOnly(2026, 12, 2);
        _catalog.Add(today, CreateArtwork("art-periodic"));

        // Start at 10:00 UTC so the initial tick is at or after target time.
        _timeProvider.Advance(TimeSpan.FromMinutes(5));

        var firstTickAttempted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var secondTickDelivered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var selectorCalls = 0;

        var flakySelector = new DelegatingArtworkSelector((date, ct) =>
        {
            var call = Interlocked.Increment(ref selectorCalls);
            if (call == 1)
            {
                firstTickAttempted.TrySetResult();
                throw new InvalidOperationException("Transient DB error on first tick");
            }

            return _schedulePlanner.GetPlanForDateAsync(date, ct);
        });

        _sender.OnAfterSend = () =>
        {
            if (_sender.SentEvents.Count == 3)
            {
                secondTickDelivered.TrySetResult();
            }
        };

        var options = Microsoft.Extensions.Options.Options.Create(new ScheduleOptions
        {
            PublishTime = "10:00",
            CheckInterval = TimeSpan.FromMinutes(5)
        });
        var deliveryService = new ArtworkDeliveryService(_sentHistoryStore, _catalog, _sender, _timeProvider);
        var service = new DailyBroadcastService(
            _subscriberStore,
            flakySelector,
            deliveryService,
            _timeProvider,
            options,
            NullLogger<DailyBroadcastService>.Instance);

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        await service.StartAsync(cts.Token);
        await firstTickAttempted.Task.WaitAsync(cts.Token);

        // Give PeriodicTimer a moment to register on FakeTimeProvider, then advance one interval.
        await Task.Delay(50, cts.Token);
        _timeProvider.Advance(TimeSpan.FromMinutes(5));

        await secondTickDelivered.Task.WaitAsync(cts.Token);
        await service.StopAsync(CancellationToken.None);

        Assert.Equal(3, _sender.SentEvents.Count);
        Assert.True(selectorCalls >= 2);
    }

    private sealed class DelegatingArtworkSelector(
        Func<DateOnly, CancellationToken, Task<DailyArtworkPlan?>> func) : IDailyArtworkSelector
    {
        public Task<DailyArtworkPlan?> GetPlanForDateAsync(DateOnly date, CancellationToken cancellationToken) =>
            func(date, cancellationToken);
    }

    private async Task SeedSubscriberAsync(long chatId, bool isActive)
    {
        await _subscriberStore.SubscribeAsync(chatId, _timeProvider.GetUtcNow(), CancellationToken.None);
        if (!isActive)
        {
            await _subscriberStore.UnsubscribeAsync(chatId, CancellationToken.None);
        }
    }

    private static Artwork CreateArtwork(string id) => new()
    {
        Id = id,
        ImageFile = $"{id}.png",
        AuthorQuiz = new QuizQuestion
        {
            Question = "author?",
            Options = ["A", "B"],
            CorrectOptionId = 0
        },
        TitleQuiz = new QuizQuestion
        {
            Question = "title?",
            Options = ["X", "Y"],
            CorrectOptionId = 1
        }
    };

    private sealed class FakeContentCatalog : IContentCatalog
    {
        private readonly Dictionary<DateOnly, Artwork> _items = new();
        public void Add(DateOnly date, Artwork artwork) => _items[date] = artwork;
        public Artwork? GetScheduledArtwork(DateOnly date) => _items.GetValueOrDefault(date);
        public DatasetItem? GetItemById(string artworkId) => null;
        public DatasetItem? GetItemByRef(PictureReference reference) => null;
        public Artwork BuildArtwork(DatasetItem item, DateOnly date) => throw new NotImplementedException();
        public string GetImagePath(Artwork artwork) => artwork.ImageFile;
        public IReadOnlyList<DatasetItem> Items { get; } = [];
        public IReadOnlyDictionary<string, IReadOnlyDictionary<int, DatasetItem>> ItemsByDataset { get; } =
            new Dictionary<string, IReadOnlyDictionary<int, DatasetItem>>();
        public IReadOnlyList<ThematicPeriodDataset> ThematicPeriods { get; } = [];
    }

    private sealed class FakeSchedulePlanner(FakeContentCatalog catalog) : IDailyArtworkSelector
    {
        private readonly Dictionary<DateOnly, string> _preMessages = new();
        public void SetPreMessage(DateOnly date, string text) => _preMessages[date] = text;

        public Task<DailyArtworkPlan?> GetPlanForDateAsync(DateOnly date, CancellationToken cancellationToken)
        {
            var artwork = catalog.GetScheduledArtwork(date);
            if (artwork is null)
            {
                return Task.FromResult<DailyArtworkPlan?>(null);
            }

            return Task.FromResult<DailyArtworkPlan?>(
                new DailyArtworkPlan(date, artwork, _preMessages.GetValueOrDefault(date)));
        }
    }

    private sealed class FakeTelegramSender : ITelegramSender
    {
        private int _callCounter;
        public List<string> SentEvents { get; } = [];
        public HashSet<long> BlockedChatIds { get; } = [];
        public Dictionary<long, Exception> ExceptionByChatId { get; } = [];
        public Action<long>? OnBeforeSend { get; set; }
        public Action? OnAfterSend { get; set; }
        public int? FailOnCallNumber { get; set; }

        public Task SendPhotoAsync(long chatId, string imagePath, CancellationToken cancellationToken)
        {
            CheckFailures(chatId);
            SentEvents.Add($"photo:{chatId}");
            OnAfterSend?.Invoke();
            return Task.CompletedTask;
        }

        private int _pollCounter;
        public Task<string> SendQuizPollAsync(long chatId, QuizQuestion quiz, CancellationToken cancellationToken)
        {
            CheckFailures(chatId);
            SentEvents.Add($"poll:{chatId}:{quiz.Question}");
            _pollCounter++;
            OnAfterSend?.Invoke();
            return Task.FromResult($"poll-{chatId}-{_pollCounter}");
        }

        public Task SendTextAsync(
            long chatId,
            string text,
            CancellationToken cancellationToken,
            ParseMode parseMode = ParseMode.None)
        {
            CheckFailures(chatId);
            SentEvents.Add($"text:{chatId}:{parseMode}:{text}");
            OnAfterSend?.Invoke();
            return Task.CompletedTask;
        }

        private void CheckFailures(long chatId)
        {
            OnBeforeSend?.Invoke(chatId);
            _callCounter++;
            if (ExceptionByChatId.TryGetValue(chatId, out var specific))
            {
                throw specific;
            }

            if (BlockedChatIds.Contains(chatId))
            {
                throw new BotBlockedByUserException(chatId, new InvalidOperationException("Forbidden"));
            }

            if (FailOnCallNumber == _callCounter)
            {
                throw new InvalidOperationException("Simulated network error");
            }
        }
    }
}
