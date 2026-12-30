using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using PictureOfTheDay.Bot.Data.Entities;
using PictureOfTheDay.Bot.Services;
using PictureOfTheDay.Core.Content;
using PictureOfTheDay.Core.Models;
using PictureOfTheDay.Tests.Fakes;
using Telegram.Bot.Types;
using Telegram.Bot.Types.Enums;

namespace PictureOfTheDay.Tests;

public sealed class PollAnswerHandlerTests
{
    private readonly InMemorySentHistoryStore _historyStore = new();
    private readonly InMemorySubscriberStore _subscriberStore;
    private readonly FakeTimeProvider _timeProvider = new(new DateTimeOffset(2026, 12, 2, 10, 0, 0, TimeSpan.Zero));
    private readonly FakeCatalog _catalog = new();
    private readonly StubSender _innerSender = new();
    private readonly PollAnswerHandler _handler;

    public PollAnswerHandlerTests()
    {
        _subscriberStore = new InMemorySubscriberStore(_historyStore);
        var subscriberService = new SubscriberService(_subscriberStore, _timeProvider, NullLogger<SubscriberService>.Instance);
        var activeSender = new ActiveSubscriberTelegramSender(
            _innerSender,
            subscriberService,
            NullLogger<ActiveSubscriberTelegramSender>.Instance);
        _handler = new PollAnswerHandler(
            _historyStore,
            _catalog,
            activeSender,
            _timeProvider,
            NullLogger<PollAnswerHandler>.Instance);
    }

    [Fact]
    public async Task HandleAsync_EmptyPollIdOrOptions_DoesNothing()
    {
        await _handler.HandleAsync(new PollAnswer { PollId = "", OptionIds = [0] }, CancellationToken.None);
        await _handler.HandleAsync(new PollAnswer { PollId = "poll-1", OptionIds = [] }, CancellationToken.None);

        Assert.Empty(_innerSender.SentTexts);
    }

    [Fact]
    public async Task HandleAsync_BothPollsAnswered_WhenBotBlockedOnDescription_DeactivatesSubscriberAndKeepsDescriptionSent()
    {
        await _subscriberStore.SubscribeAsync(500, _timeProvider.GetUtcNow(), CancellationToken.None);
        SeedCompletedPendingSecondAnswer(chatId: 500, artworkId: "art-1", titlePollId: "poll-title-1");
        _catalog.AddItem("art-1", CreateDatasetItem("art-1"));
        _innerSender.BlockedChatIds.Add(500);

        await _handler.HandleAsync(new PollAnswer { PollId = "poll-title-1", OptionIds = [1] }, CancellationToken.None);

        Assert.False(_subscriberStore.Subscribers[500].IsActive);
        var history = Assert.Single(_historyStore.Items);
        Assert.True(history.IsDescriptionSent);
    }

    [Fact]
    public async Task HandleAsync_BothPollsAnswered_WhenTransientErrorOnDescription_ResetsDescriptionSent()
    {
        SeedCompletedPendingSecondAnswer(chatId: 501, artworkId: "art-2", titlePollId: "poll-title-2");
        _catalog.AddItem("art-2", CreateDatasetItem("art-2"));
        _innerSender.ThrowTransient = true;

        await _handler.HandleAsync(new PollAnswer { PollId = "poll-title-2", OptionIds = [1] }, CancellationToken.None);

        var history = Assert.Single(_historyStore.Items);
        Assert.False(history.IsDescriptionSent);
    }

    [Fact]
    public async Task HandleAsync_BothPollsAnswered_SendsHtmlDescription()
    {
        SeedCompletedPendingSecondAnswer(chatId: 502, artworkId: "art-3", titlePollId: "poll-title-3");
        _catalog.AddItem("art-3", CreateDatasetItem("art-3"));

        await _handler.HandleAsync(new PollAnswer { PollId = "poll-title-3", OptionIds = [1] }, CancellationToken.None);

        var sent = Assert.Single(_innerSender.SentTexts);
        Assert.Equal(502, sent.ChatId);
        Assert.Equal(ParseMode.Html, sent.ParseMode);
        Assert.Contains("Test Title", sent.Text);
    }

    [Fact]
    public async Task HandleAsync_BothPollsAnswered_WhenHttpTimeoutOccurs_ResetsDescriptionSent()
    {
        SeedCompletedPendingSecondAnswer(chatId: 503, artworkId: "art-4", titlePollId: "poll-title-4");
        _catalog.AddItem("art-4", CreateDatasetItem("art-4"));
        _innerSender.ExceptionToThrow = new TaskCanceledException("HttpClient timeout");

        await _handler.HandleAsync(new PollAnswer { PollId = "poll-title-4", OptionIds = [1] }, CancellationToken.None);

        var history = Assert.Single(_historyStore.Items);
        Assert.False(history.IsDescriptionSent);
    }

    [Fact]
    public async Task HandleAsync_BothPollsAnswered_WhenArtworkMissingFromCatalog_DoesNotSend()
    {
        SeedCompletedPendingSecondAnswer(chatId: 504, artworkId: "missing-art", titlePollId: "poll-title-5");

        await _handler.HandleAsync(new PollAnswer { PollId = "poll-title-5", OptionIds = [1] }, CancellationToken.None);

        Assert.Empty(_innerSender.SentTexts);
    }

    [Fact]
    public async Task HandleAsync_BothPollsAnswered_WhenCancelledDuringSendDescription_RethrowsWithoutResettingDescriptionSent()
    {
        SeedCompletedPendingSecondAnswer(chatId: 505, artworkId: "art-5", titlePollId: "poll-title-6");
        _catalog.AddItem("art-5", CreateDatasetItem("art-5"));

        using var cts = new CancellationTokenSource();
        cts.Cancel();
        _innerSender.ExceptionToThrow = new OperationCanceledException(cts.Token);

        await Assert.ThrowsAsync<OperationCanceledException>(() =>
            _handler.HandleAsync(new PollAnswer { PollId = "poll-title-6", OptionIds = [1] }, cts.Token));

        var history = Assert.Single(_historyStore.Items);
        Assert.True(history.IsDescriptionSent);
    }

    [Fact]
    public async Task HandleAsync_UnknownPollId_DoesNotClaimOrSendDescription()
    {
        SeedCompletedPendingSecondAnswer(chatId: 506, artworkId: "art-6", titlePollId: "poll-title-7");
        _catalog.AddItem("art-6", CreateDatasetItem("art-6"));

        await _handler.HandleAsync(new PollAnswer { PollId = "unknown-poll", OptionIds = [1] }, CancellationToken.None);

        Assert.Empty(_innerSender.SentTexts);
        var history = Assert.Single(_historyStore.Items);
        Assert.Null(history.TitleSelectedOptionId);
        Assert.False(history.IsDescriptionSent);
    }

    private void SeedCompletedPendingSecondAnswer(long chatId, string artworkId, string titlePollId)
    {
        _historyStore.AddOrUpdate(new SentHistory
        {
            ArtworkId = artworkId,
            ChatId = chatId,
            PublishDate = new DateOnly(2026, 12, 2),
            IsPhotoSent = true,
            IsAuthorQuizSent = true,
            IsTitleQuizSent = true,
            AuthorPollId = "poll-author-1",
            AuthorCorrectOptionId = 0,
            AuthorSelectedOptionId = 0,
            AuthorAnsweredAt = _timeProvider.GetUtcNow(),
            TitlePollId = titlePollId,
            TitleCorrectOptionId = 1
        });
    }

    private static DatasetItem CreateDatasetItem(string id) => new()
    {
        Id = 1,
        Title = "Test Title",
        Author = "Test Author",
        CreationYear = 1889,
        File = $"{id}.jpg",
        Description = "Test description."
    };

    private sealed class FakeCatalog : IContentCatalog
    {
        private readonly Dictionary<string, DatasetItem> _items = new();
        public void AddItem(string id, DatasetItem item) => _items[id] = item;
        public DatasetItem? GetItemById(string artworkId) => _items.GetValueOrDefault(artworkId);
        public DatasetItem? GetItemByRef(PictureReference reference) => null;
        public Artwork BuildArtwork(DatasetItem item, DateOnly date) => throw new NotImplementedException();
        public string GetImagePath(Artwork artwork) => artwork.ImageFile;
        public IReadOnlyList<DatasetItem> Items => [.. _items.Values];
        public IReadOnlyDictionary<string, IReadOnlyDictionary<int, DatasetItem>> ItemsByDataset { get; } =
            new Dictionary<string, IReadOnlyDictionary<int, DatasetItem>>();
        public IReadOnlyList<ThematicPeriodDataset> ThematicPeriods { get; } = [];
    }

    private sealed class StubSender : ITelegramSender
    {
        public HashSet<long> BlockedChatIds { get; } = [];
        public bool ThrowTransient { get; set; }
        public Exception? ExceptionToThrow { get; set; }
        public List<(long ChatId, string Text, ParseMode ParseMode)> SentTexts { get; } = [];

        public Task SendPhotoAsync(long chatId, string imagePath, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task<string> SendQuizPollAsync(long chatId, QuizQuestion quiz, CancellationToken cancellationToken) => Task.FromResult("poll");

        public Task SendTextAsync(long chatId, string text, CancellationToken cancellationToken, ParseMode parseMode = ParseMode.None)
        {
            if (ExceptionToThrow is not null)
            {
                throw ExceptionToThrow;
            }

            if (BlockedChatIds.Contains(chatId))
            {
                throw new BotBlockedByUserException(chatId, new InvalidOperationException("Forbidden"));
            }

            if (ThrowTransient)
            {
                throw new InvalidOperationException("Transient error");
            }

            SentTexts.Add((chatId, text, parseMode));
            return Task.CompletedTask;
        }
    }
}
