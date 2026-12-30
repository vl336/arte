using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using PictureOfTheDay.Bot.Data.Entities;
using PictureOfTheDay.Bot.Services;
using PictureOfTheDay.Bot.Services.Commands;
using PictureOfTheDay.Core.Models;
using PictureOfTheDay.Tests.Fakes;
using Telegram.Bot.Types.Enums;

namespace PictureOfTheDay.Tests;

public sealed class CommandHandlersTests
{
    private readonly InMemorySentHistoryStore _historyStore = new();
    private readonly InMemorySubscriberStore _subscriberStore;
    private readonly SubscriberService _subscriberService;
    private readonly QuizStatsService _quizStatsService;
    private readonly RecordingSender _sender = new();

    public CommandHandlersTests()
    {
        _subscriberStore = new InMemorySubscriberStore(_historyStore);
        var timeProvider = new FakeTimeProvider(new DateTimeOffset(2026, 12, 30, 10, 0, 0, TimeSpan.Zero));
        _subscriberService = new SubscriberService(
            _subscriberStore,
            timeProvider,
            NullLogger<SubscriberService>.Instance);
        _quizStatsService = new QuizStatsService(_historyStore);
    }

    [Fact]
    public async Task StartCommandHandler_SubscribesUserAndSendsWelcomeMessage()
    {
        var handler = new StartCommandHandler(
            _subscriberService,
            _sender,
            NullLogger<StartCommandHandler>.Instance);

        Assert.Equal("/start", handler.Command);

        await handler.HandleAsync(101, CancellationToken.None);

        Assert.True(await _subscriberService.IsActiveAsync(101, CancellationToken.None));
        var msg = Assert.Single(_sender.Messages);
        Assert.Equal(101, msg.ChatId);
        Assert.Contains("/daily", msg.Text);
        Assert.Contains("/stop", msg.Text);
    }

    [Fact]
    public async Task StopCommandHandler_UnsubscribesUserAndSendsConfirmation()
    {
        await _subscriberService.SubscribeAsync(102, CancellationToken.None);
        var handler = new StopCommandHandler(
            _subscriberService,
            _sender,
            NullLogger<StopCommandHandler>.Instance);

        Assert.Equal("/stop", handler.Command);

        await handler.HandleAsync(102, CancellationToken.None);

        Assert.False(await _subscriberService.IsActiveAsync(102, CancellationToken.None));
        var msg = Assert.Single(_sender.Messages);
        Assert.Equal(102, msg.ChatId);
        Assert.Contains("/start", msg.Text);
    }

    [Fact]
    public async Task StatusCommandHandler_ReportsActiveAndInactiveStates()
    {
        var handler = new StatusCommandHandler(
            _subscriberService,
            _sender,
            NullLogger<StatusCommandHandler>.Instance);

        Assert.Equal("/status", handler.Command);

        await handler.HandleAsync(103, CancellationToken.None);
        await _subscriberService.SubscribeAsync(103, CancellationToken.None);
        await handler.HandleAsync(103, CancellationToken.None);

        Assert.Equal(2, _sender.Messages.Count);
        Assert.Contains("не подписаны", _sender.Messages[0].Text);
        Assert.Contains("/start", _sender.Messages[0].Text);
        Assert.Contains("активна", _sender.Messages[1].Text);
        Assert.Contains("/stop", _sender.Messages[1].Text);
    }

    [Fact]
    public async Task StatsCommandHandler_FormatsEmptyAndPopulatedStatistics()
    {
        var handler = new StatsCommandHandler(
            _quizStatsService,
            _sender,
            NullLogger<StatsCommandHandler>.Instance);

        Assert.Equal("/stats", handler.Command);

        await handler.HandleAsync(104, CancellationToken.None);

        _historyStore.AddOrUpdate(new SentHistory
        {
            ArtworkId = "1",
            ChatId = 104,
            PublishDate = new DateOnly(2026, 12, 30),
            AuthorCorrectOptionId = 0,
            AuthorSelectedOptionId = 0,
            TitleCorrectOptionId = 1,
            TitleSelectedOptionId = 2
        });

        await handler.HandleAsync(104, CancellationToken.None);

        Assert.Equal(2, _sender.Messages.Count);
        Assert.Contains("не ответили ни на один опрос", _sender.Messages[0].Text);
        Assert.Contains("Ответов: 2", _sender.Messages[1].Text);
        Assert.Contains("Правильных: 1 (50%)", _sender.Messages[1].Text);
    }

    [Fact]
    public async Task HelpCommandHandler_ListsAllSupportedCommands()
    {
        var handler = new HelpCommandHandler(_sender, NullLogger<HelpCommandHandler>.Instance);

        Assert.Equal("/help", handler.Command);

        await handler.HandleAsync(105, CancellationToken.None);

        var msg = Assert.Single(_sender.Messages);
        Assert.Equal(105, msg.ChatId);
        Assert.Contains("/start", msg.Text);
        Assert.Contains("/stop", msg.Text);
        Assert.Contains("/status", msg.Text);
        Assert.Contains("/daily", msg.Text);
        Assert.Contains("/stats", msg.Text);
        Assert.Contains("/help", msg.Text);
    }

    [Fact]
    public async Task CommandHandlers_WhenSendFails_SuppressTransientSendFailure()
    {
        _sender.ExceptionToThrow = new InvalidOperationException("Simulated network error");

        var start = new StartCommandHandler(_subscriberService, _sender, NullLogger<StartCommandHandler>.Instance);
        var status = new StatusCommandHandler(_subscriberService, _sender, NullLogger<StatusCommandHandler>.Instance);
        var help = new HelpCommandHandler(_sender, NullLogger<HelpCommandHandler>.Instance);

        await start.HandleAsync(106, CancellationToken.None);
        await status.HandleAsync(106, CancellationToken.None);
        await help.HandleAsync(106, CancellationToken.None);

        // Subscription still persisted even though welcome message failed to send.
        Assert.True(await _subscriberService.IsActiveAsync(106, CancellationToken.None));
    }

    private sealed class RecordingSender : ITelegramSender
    {
        public Exception? ExceptionToThrow { get; set; }
        public List<(long ChatId, string Text, ParseMode ParseMode)> Messages { get; } = [];

        public Task SendPhotoAsync(long chatId, string imagePath, CancellationToken cancellationToken) =>
            Task.CompletedTask;

        public Task<string> SendQuizPollAsync(long chatId, QuizQuestion quiz, CancellationToken cancellationToken) =>
            Task.FromResult("poll-1");

        public Task SendTextAsync(
            long chatId,
            string text,
            CancellationToken cancellationToken,
            ParseMode parseMode = ParseMode.None)
        {
            if (ExceptionToThrow is not null)
            {
                throw ExceptionToThrow;
            }

            Messages.Add((chatId, text, parseMode));
            return Task.CompletedTask;
        }
    }
}
