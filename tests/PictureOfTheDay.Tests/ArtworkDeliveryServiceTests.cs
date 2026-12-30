using Microsoft.Extensions.Time.Testing;
using PictureOfTheDay.Bot.Data.Entities;
using PictureOfTheDay.Bot.Data.Stores;
using PictureOfTheDay.Bot.Services;
using PictureOfTheDay.Core.Content;
using PictureOfTheDay.Core.Models;
using PictureOfTheDay.Tests.Fakes;
using Telegram.Bot.Types.Enums;

namespace PictureOfTheDay.Tests;

public sealed class ArtworkDeliveryServiceTests
{
    private static readonly DateOnly TestDate = new(2026, 12, 2);
    private static readonly DateTimeOffset BaseTime = new(2026, 12, 2, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task DeliverAsync_NullPlan_ThrowsArgumentNullException()
    {
        var service = new ArtworkDeliveryService(
            new InMemorySentHistoryStore(),
            new FakeCatalog(),
            new RecordingSender(),
            new FakeTimeProvider(BaseTime));

        await Assert.ThrowsAsync<ArgumentNullException>(() =>
            service.DeliverAsync(100, null!, forceResend: false, CancellationToken.None));
    }

    [Fact]
    public async Task DeliverAsync_FreshDeliveryWithoutPreMessage_SendsPhotoAndQuizzesInOrderAndPersistsState()
    {
        var store = new InMemorySentHistoryStore();
        var catalog = new FakeCatalog(prefix: "/resolved/");
        var sender = new RecordingSender();
        var timeProvider = new FakeTimeProvider(BaseTime);
        var service = new ArtworkDeliveryService(store, catalog, sender, timeProvider);
        var plan = CreatePlan("42");

        await service.DeliverAsync(101, plan, forceResend: false, CancellationToken.None);

        Assert.Equal(
        [
            "photo:101:/resolved/42.jpg",
            "poll:101:a?",
            "poll:101:t?"
        ], sender.Events);

        var history = Assert.Single(store.Items);
        Assert.Equal("42", history.ArtworkId);
        Assert.Equal(101, history.ChatId);
        Assert.Equal(TestDate, history.PublishDate);
        Assert.False(history.IsPreMessageSent);
        Assert.True(history.IsPhotoSent);
        Assert.True(history.IsAuthorQuizSent);
        Assert.True(history.IsTitleQuizSent);
        Assert.Equal("poll-1", history.AuthorPollId);
        Assert.Equal(0, history.AuthorCorrectOptionId);
        Assert.Equal("poll-2", history.TitlePollId);
        Assert.Equal(1, history.TitleCorrectOptionId);
        Assert.Equal(BaseTime, history.UpdatedAt);
    }

    [Fact]
    public async Task DeliverAsync_FreshDeliveryWithPreMessage_SendsHtmlPreMessageFirstThenPhotoAndQuizzes()
    {
        var store = new InMemorySentHistoryStore();
        var catalog = new FakeCatalog();
        var sender = new RecordingSender();
        var timeProvider = new FakeTimeProvider(BaseTime);
        var service = new ArtworkDeliveryService(store, catalog, sender, timeProvider);
        var plan = CreatePlan("7", preMessageText: "<b>Тематическая неделя</b>");

        await service.DeliverAsync(102, plan, forceResend: false, CancellationToken.None);

        Assert.Equal(
        [
            "text:102:Html:<b>Тематическая неделя</b>",
            "photo:102:7.jpg",
            "poll:102:a?",
            "poll:102:t?"
        ], sender.Events);

        var history = Assert.Single(store.Items);
        Assert.True(history.IsPreMessageSent);
        Assert.True(history.IsPhotoSent);
        Assert.True(history.IsAuthorQuizSent);
        Assert.True(history.IsTitleQuizSent);
    }

    [Fact]
    public async Task DeliverAsync_WhitespacePreMessage_SkipsPreMessage()
    {
        var store = new InMemorySentHistoryStore();
        var sender = new RecordingSender();
        var service = new ArtworkDeliveryService(store, new FakeCatalog(), sender, new FakeTimeProvider(BaseTime));
        var plan = CreatePlan("8", preMessageText: "   \t\n ");

        await service.DeliverAsync(103, plan, forceResend: false, CancellationToken.None);

        Assert.Equal(
        [
            "photo:103:8.jpg",
            "poll:103:a?",
            "poll:103:t?"
        ], sender.Events);

        var history = Assert.Single(store.Items);
        Assert.False(history.IsPreMessageSent);
    }

    [Theory]
    [InlineData(true, false, false, false, new[] { "photo:104:9.jpg", "poll:104:a?", "poll:104:t?" })]
    [InlineData(true, true, false, false, new[] { "poll:104:a?", "poll:104:t?" })]
    [InlineData(true, true, true, false, new[] { "poll:104:t?" })]
    [InlineData(true, true, true, true, new string[0])]
    public async Task DeliverAsync_ForceResendFalse_ResumesOnlyMissingSteps(
        bool preMessageSent,
        bool photoSent,
        bool authorSent,
        bool titleSent,
        string[] expectedEvents)
    {
        var store = new InMemorySentHistoryStore();
        store.AddOrUpdate(new SentHistory
        {
            ArtworkId = "9",
            ChatId = 104,
            PublishDate = TestDate,
            IsPreMessageSent = preMessageSent,
            IsPhotoSent = photoSent,
            IsAuthorQuizSent = authorSent,
            IsTitleQuizSent = titleSent,
            AuthorPollId = authorSent ? "existing-a" : null,
            TitlePollId = titleSent ? "existing-t" : null,
            UpdatedAt = BaseTime
        });

        var sender = new RecordingSender();
        var service = new ArtworkDeliveryService(store, new FakeCatalog(), sender, new FakeTimeProvider(BaseTime));
        var plan = CreatePlan("9", preMessageText: "<b>Intro</b>");

        await service.DeliverAsync(104, plan, forceResend: false, CancellationToken.None);

        Assert.Equal(expectedEvents, sender.Events);
    }

    [Fact]
    public async Task DeliverAsync_ForceResendTrue_ResendsAllStepsIncludingPreMessageAndUpdatesPollIds()
    {
        var store = new InMemorySentHistoryStore();
        store.AddOrUpdate(new SentHistory
        {
            ArtworkId = "10",
            ChatId = 105,
            PublishDate = TestDate,
            IsPreMessageSent = true,
            IsPhotoSent = true,
            IsAuthorQuizSent = true,
            IsTitleQuizSent = true,
            AuthorPollId = "old-author-poll",
            TitlePollId = "old-title-poll",
            UpdatedAt = BaseTime
        });

        var timeProvider = new FakeTimeProvider(BaseTime.AddMinutes(5));
        var sender = new RecordingSender();
        var service = new ArtworkDeliveryService(store, new FakeCatalog(), sender, timeProvider);
        var plan = CreatePlan("10", preMessageText: "<b>Intro</b>");

        await service.DeliverAsync(105, plan, forceResend: true, CancellationToken.None);

        Assert.Equal(
        [
            "text:105:Html:<b>Intro</b>",
            "photo:105:10.jpg",
            "poll:105:a?",
            "poll:105:t?"
        ], sender.Events);

        var history = Assert.Single(store.Items);
        Assert.Equal("poll-1", history.AuthorPollId);
        Assert.Equal("poll-2", history.TitlePollId);
        Assert.Equal(BaseTime.AddMinutes(5), history.UpdatedAt);
    }

    [Fact]
    public async Task DeliverAsync_ForceResendTrue_WithAnswersOrDescription_ResetsQuizStateBeforeSendingPolls()
    {
        var timeline = new List<string>();
        var innerStore = new InMemorySentHistoryStore();
        innerStore.AddOrUpdate(new SentHistory
        {
            ArtworkId = "11",
            ChatId = 106,
            PublishDate = TestDate,
            IsPhotoSent = true,
            IsAuthorQuizSent = true,
            IsTitleQuizSent = true,
            AuthorPollId = "old-a",
            AuthorSelectedOptionId = 0,
            AuthorAnsweredAt = BaseTime,
            TitlePollId = "old-t",
            TitleSelectedOptionId = 1,
            TitleAnsweredAt = BaseTime,
            IsDescriptionSent = true,
            UpdatedAt = BaseTime
        });

        var spyStore = new SpySentHistoryStore(innerStore, timeline);
        var sender = new RecordingSender(timeline);
        var service = new ArtworkDeliveryService(spyStore, new FakeCatalog(), sender, new FakeTimeProvider(BaseTime.AddMinutes(1)));
        var plan = CreatePlan("11");

        await service.DeliverAsync(106, plan, forceResend: true, CancellationToken.None);

        var resetIndex = timeline.IndexOf("store:reset-quiz");
        var firstPollIndex = timeline.IndexOf("poll:106:a?");
        Assert.True(resetIndex >= 0, "Expected ResetQuizStateAsync to be called.");
        Assert.True(resetIndex < firstPollIndex, "Expected ResetQuizStateAsync before sending quiz polls.");

        var history = Assert.Single(innerStore.Items);
        Assert.Null(history.AuthorSelectedOptionId);
        Assert.Null(history.AuthorAnsweredAt);
        Assert.Null(history.TitleSelectedOptionId);
        Assert.Null(history.TitleAnsweredAt);
        Assert.False(history.IsDescriptionSent);
    }

    [Fact]
    public async Task DeliverAsync_WhenForceResendFalseOrNoAnswersOrDescription_DoesNotCallResetQuizState()
    {
        var timeline = new List<string>();
        var innerStore = new InMemorySentHistoryStore();
        innerStore.AddOrUpdate(new SentHistory
        {
            ArtworkId = "12",
            ChatId = 107,
            PublishDate = TestDate,
            IsPhotoSent = true,
            IsAuthorQuizSent = true,
            IsTitleQuizSent = false,
            AuthorPollId = "old-a",
            AuthorSelectedOptionId = 0,
            UpdatedAt = BaseTime
        });

        var spyStore = new SpySentHistoryStore(innerStore, timeline);
        var sender = new RecordingSender(timeline);
        var service = new ArtworkDeliveryService(spyStore, new FakeCatalog(), sender, new FakeTimeProvider(BaseTime));
        var plan = CreatePlan("12");

        // forceResend == false with existing answer -> must NOT reset quiz state
        await service.DeliverAsync(107, plan, forceResend: false, CancellationToken.None);
        Assert.DoesNotContain("store:reset-quiz", timeline);

        // forceResend == true with NO answers or description -> must NOT reset quiz state
        var cleanStore = new InMemorySentHistoryStore();
        cleanStore.AddOrUpdate(new SentHistory
        {
            ArtworkId = "13",
            ChatId = 108,
            PublishDate = TestDate,
            IsPhotoSent = true,
            IsAuthorQuizSent = true,
            IsTitleQuizSent = true,
            UpdatedAt = BaseTime
        });
        var cleanTimeline = new List<string>();
        var cleanService = new ArtworkDeliveryService(
            new SpySentHistoryStore(cleanStore, cleanTimeline),
            new FakeCatalog(),
            new RecordingSender(cleanTimeline),
            new FakeTimeProvider(BaseTime));

        await cleanService.DeliverAsync(108, CreatePlan("13"), forceResend: true, CancellationToken.None);
        Assert.DoesNotContain("store:reset-quiz", cleanTimeline);
    }

    [Fact]
    public async Task DeliverAsync_StepFailsMidDelivery_PreservesEarlierStepsAndReleasesChatLock()
    {
        var store = new InMemorySentHistoryStore();
        var sender = new RecordingSender { FailOnCallNumber = 3 }; // 1=pre, 2=photo, 3=author quiz fails
        var service = new ArtworkDeliveryService(store, new FakeCatalog(), sender, new FakeTimeProvider(BaseTime));
        var plan = CreatePlan("14", preMessageText: "<b>Intro</b>");

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.DeliverAsync(109, plan, forceResend: false, CancellationToken.None));

        var partial = Assert.Single(store.Items);
        Assert.True(partial.IsPreMessageSent);
        Assert.True(partial.IsPhotoSent);
        Assert.False(partial.IsAuthorQuizSent);
        Assert.False(partial.IsTitleQuizSent);

        // Subsequent call for the same chat must not deadlock (lock was released) and must resume remaining steps.
        sender.FailOnCallNumber = null;
        await service.DeliverAsync(109, plan, forceResend: false, CancellationToken.None);

        Assert.Equal(
        [
            "text:109:Html:<b>Intro</b>",
            "photo:109:14.jpg",
            "poll:109:a?",
            "poll:109:t?"
        ], sender.Events);
        var completed = Assert.Single(store.Items);
        Assert.True(completed.IsAuthorQuizSent);
        Assert.True(completed.IsTitleQuizSent);
    }

    [Fact]
    public async Task DeliverAsync_ConcurrentCallsForSameChat_Serialize()
    {
        var store = new InMemorySentHistoryStore();
        var catalog = new FakeCatalog();
        var sender = new TrackingSender();
        var service = new ArtworkDeliveryService(store, catalog, sender, new FakeTimeProvider());
        var plan = CreatePlan("1");

        var first = service.DeliverAsync(100, plan, forceResend: true, CancellationToken.None);
        await sender.FirstPhotoEntered.Task;

        var second = service.DeliverAsync(100, plan, forceResend: true, CancellationToken.None);
        await Task.Delay(50);

        Assert.Equal(1, sender.MaxConcurrent);
        sender.ReleaseFirstPhoto.TrySetResult();

        await Task.WhenAll(first, second);

        Assert.Equal(1, sender.MaxConcurrent);
        Assert.Equal(2, sender.PhotoCount);
    }

    [Fact]
    public async Task DeliverAsync_ConcurrentCallsForDifferentChats_RunInParallel()
    {
        var store = new InMemorySentHistoryStore();
        var catalog = new FakeCatalog();
        var sender = new BarrierSender(expectedConcurrentChats: 2);
        var service = new ArtworkDeliveryService(store, catalog, sender, new FakeTimeProvider(BaseTime));
        var plan = CreatePlan("15");

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var chat1 = service.DeliverAsync(301, plan, forceResend: false, cts.Token);
        var chat2 = service.DeliverAsync(302, plan, forceResend: false, cts.Token);

        await Task.WhenAll(chat1, chat2);

        Assert.True(sender.BothEnteredConcurrently);
    }

    [Fact]
    public async Task DeliverAsync_PreCancelledToken_Throws()
    {
        var store = new InMemorySentHistoryStore();
        var catalog = new FakeCatalog();
        var sender = new TrackingSender();
        var service = new ArtworkDeliveryService(store, catalog, sender, new FakeTimeProvider());
        var plan = CreatePlan("1");

        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            service.DeliverAsync(200, plan, forceResend: false, cts.Token));

        Assert.Equal(0, sender.PhotoCount);
    }

    private static DailyArtworkPlan CreatePlan(string id, string? preMessageText = null) => new(
        TestDate,
        new Artwork
        {
            Id = id,
            ImageFile = $"{id}.jpg",
            AuthorQuiz = new QuizQuestion { Question = "a?", Options = ["A", "B"], CorrectOptionId = 0 },
            TitleQuiz = new QuizQuestion { Question = "t?", Options = ["X", "Y"], CorrectOptionId = 1 }
        },
        PreMessageText: preMessageText);

    private sealed class FakeCatalog(string prefix = "") : IContentCatalog
    {
        public IReadOnlyList<DatasetItem> Items => [];
        public IReadOnlyDictionary<string, IReadOnlyDictionary<int, DatasetItem>> ItemsByDataset =>
            new Dictionary<string, IReadOnlyDictionary<int, DatasetItem>>();
        public IReadOnlyList<ThematicPeriodDataset> ThematicPeriods => [];
        public DatasetItem? GetItemById(string artworkId) => null;
        public DatasetItem? GetItemByRef(PictureReference reference) => null;
        public Artwork BuildArtwork(DatasetItem item, DateOnly date) => throw new NotSupportedException();
        public string GetImagePath(Artwork artwork) => prefix + artwork.ImageFile;
    }

    private sealed class RecordingSender(List<string>? sharedTimeline = null) : ITelegramSender
    {
        private int _callNumber;
        private int _pollCounter;

        public List<string> Events { get; } = [];
        public int? FailOnCallNumber { get; set; }

        public Task SendPhotoAsync(long chatId, string imagePath, CancellationToken cancellationToken)
        {
            CheckFailure();
            Record($"photo:{chatId}:{imagePath}");
            return Task.CompletedTask;
        }

        public Task<string> SendQuizPollAsync(long chatId, QuizQuestion quiz, CancellationToken cancellationToken)
        {
            CheckFailure();
            Record($"poll:{chatId}:{quiz.Question}");
            return Task.FromResult($"poll-{++_pollCounter}");
        }

        public Task SendTextAsync(long chatId, string text, CancellationToken cancellationToken, ParseMode parseMode = ParseMode.None)
        {
            CheckFailure();
            Record($"text:{chatId}:{parseMode}:{text}");
            return Task.CompletedTask;
        }

        private void CheckFailure()
        {
            _callNumber++;
            if (FailOnCallNumber == _callNumber)
            {
                throw new InvalidOperationException($"Simulated failure on call {_callNumber}");
            }
        }

        private void Record(string entry)
        {
            Events.Add(entry);
            sharedTimeline?.Add(entry);
        }
    }

    private sealed class SpySentHistoryStore(InMemorySentHistoryStore inner, List<string> timeline) : ISentHistoryStore
    {
        public Task<DeliveryState> GetDeliveryStateAsync(SentHistoryKey key, CancellationToken cancellationToken) =>
            inner.GetDeliveryStateAsync(key, cancellationToken);

        public Task MarkPreMessageSentAsync(SentHistoryKey key, DateTimeOffset updatedAt, CancellationToken cancellationToken)
        {
            timeline.Add("store:mark-pre");
            return inner.MarkPreMessageSentAsync(key, updatedAt, cancellationToken);
        }

        public Task MarkPhotoSentAsync(SentHistoryKey key, DateTimeOffset updatedAt, CancellationToken cancellationToken)
        {
            timeline.Add("store:mark-photo");
            return inner.MarkPhotoSentAsync(key, updatedAt, cancellationToken);
        }

        public Task ResetQuizStateAsync(SentHistoryKey key, DateTimeOffset updatedAt, CancellationToken cancellationToken)
        {
            timeline.Add("store:reset-quiz");
            return inner.ResetQuizStateAsync(key, updatedAt, cancellationToken);
        }

        public Task MarkAuthorQuizSentAsync(SentHistoryKey key, string pollId, int correctOptionId, DateTimeOffset updatedAt, CancellationToken cancellationToken)
        {
            timeline.Add("store:mark-author");
            return inner.MarkAuthorQuizSentAsync(key, pollId, correctOptionId, updatedAt, cancellationToken);
        }

        public Task MarkTitleQuizSentAsync(SentHistoryKey key, string pollId, int correctOptionId, DateTimeOffset updatedAt, CancellationToken cancellationToken)
        {
            timeline.Add("store:mark-title");
            return inner.MarkTitleQuizSentAsync(key, pollId, correctOptionId, updatedAt, cancellationToken);
        }

        public Task<IReadOnlyList<QuizAnswerSummary>> GetQuizAnswersByChatAsync(long chatId, CancellationToken cancellationToken) =>
            inner.GetQuizAnswersByChatAsync(chatId, cancellationToken);

        public Task<bool> TryRecordPollAnswerAsync(string pollId, int selectedOptionId, DateTimeOffset answeredAt, CancellationToken cancellationToken) =>
            inner.TryRecordPollAnswerAsync(pollId, selectedOptionId, answeredAt, cancellationToken);

        public Task<SentHistoryKey?> TryClaimCompletedDescriptionAsync(string pollId, DateTimeOffset claimedAt, CancellationToken cancellationToken) =>
            inner.TryClaimCompletedDescriptionAsync(pollId, claimedAt, cancellationToken);

        public Task ResetDescriptionSentAsync(SentHistoryKey key, CancellationToken cancellationToken) =>
            inner.ResetDescriptionSentAsync(key, cancellationToken);

        public Task<string?> GetArtworkIdByPublishDateAsync(DateOnly publishDate, CancellationToken cancellationToken) =>
            inner.GetArtworkIdByPublishDateAsync(publishDate, cancellationToken);

        public Task<IReadOnlyDictionary<string, DateOnly>> GetLastSentDatesByArtworkAsync(DateOnly upToDate, CancellationToken cancellationToken) =>
            inner.GetLastSentDatesByArtworkAsync(upToDate, cancellationToken);
    }

    private sealed class BarrierSender(int expectedConcurrentChats) : ITelegramSender
    {
        private int _entered;
        private readonly TaskCompletionSource _allEntered = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public bool BothEnteredConcurrently => _allEntered.Task.IsCompletedSuccessfully;

        public async Task SendPhotoAsync(long chatId, string imagePath, CancellationToken cancellationToken)
        {
            if (Interlocked.Increment(ref _entered) >= expectedConcurrentChats)
            {
                _allEntered.TrySetResult();
            }

            await _allEntered.Task.WaitAsync(cancellationToken);
        }

        public Task<string> SendQuizPollAsync(long chatId, QuizQuestion quiz, CancellationToken cancellationToken) =>
            Task.FromResult(Guid.NewGuid().ToString("N"));

        public Task SendTextAsync(long chatId, string text, CancellationToken cancellationToken, ParseMode parseMode = ParseMode.None) =>
            Task.CompletedTask;
    }

    private sealed class TrackingSender : ITelegramSender
    {
        private int _current;
        private int _max;
        private int _photoCount;

        public TaskCompletionSource FirstPhotoEntered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource ReleaseFirstPhoto { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int MaxConcurrent => Volatile.Read(ref _max);
        public int PhotoCount => Volatile.Read(ref _photoCount);

        public async Task SendPhotoAsync(long chatId, string imagePath, CancellationToken cancellationToken)
        {
            var concurrent = Interlocked.Increment(ref _current);
            UpdateMax(concurrent);
            try
            {
                if (Interlocked.Increment(ref _photoCount) == 1)
                {
                    FirstPhotoEntered.TrySetResult();
                    await ReleaseFirstPhoto.Task.WaitAsync(cancellationToken);
                }
            }
            finally
            {
                Interlocked.Decrement(ref _current);
            }
        }

        public Task<string> SendQuizPollAsync(long chatId, QuizQuestion quiz, CancellationToken cancellationToken) =>
            Task.FromResult(Guid.NewGuid().ToString("N"));

        public Task SendTextAsync(long chatId, string text, CancellationToken cancellationToken, ParseMode parseMode = ParseMode.None) =>
            Task.CompletedTask;

        private void UpdateMax(int value)
        {
            while (true)
            {
                var currentMax = Volatile.Read(ref _max);
                if (value <= currentMax || Interlocked.CompareExchange(ref _max, value, currentMax) == currentMax)
                {
                    return;
                }
            }
        }
    }
}
