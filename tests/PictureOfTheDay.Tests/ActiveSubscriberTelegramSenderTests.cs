using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using PictureOfTheDay.Bot.Services;
using PictureOfTheDay.Core.Models;
using PictureOfTheDay.Tests.Fakes;
using Telegram.Bot.Types.Enums;

namespace PictureOfTheDay.Tests;

public sealed class ActiveSubscriberTelegramSenderTests
{
    private readonly InMemorySubscriberStore _subscriberStore;
    private readonly SubscriberService _subscriberService;
    private readonly StubTelegramSender _inner;
    private readonly ActiveSubscriberTelegramSender _sender;

    public ActiveSubscriberTelegramSenderTests()
    {
        var historyStore = new InMemorySentHistoryStore();
        _subscriberStore = new InMemorySubscriberStore(historyStore);
        var timeProvider = new FakeTimeProvider(new DateTimeOffset(2026, 12, 2, 10, 0, 0, TimeSpan.Zero));
        _subscriberService = new SubscriberService(_subscriberStore, timeProvider, NullLogger<SubscriberService>.Instance);
        _inner = new StubTelegramSender();
        _sender = new ActiveSubscriberTelegramSender(
            _inner,
            _subscriberService,
            NullLogger<ActiveSubscriberTelegramSender>.Instance);
    }

    [Fact]
    public async Task SendPhotoAsync_WhenBlocked_DeactivatesSubscriberAndRethrows()
    {
        await _subscriberService.SubscribeAsync(101, CancellationToken.None);
        _inner.ExceptionToThrow = new BotBlockedByUserException(101, new InvalidOperationException("Forbidden"));

        await Assert.ThrowsAsync<BotBlockedByUserException>(() =>
            _sender.SendPhotoAsync(101, "img.png", CancellationToken.None));

        Assert.False(_subscriberStore.Subscribers[101].IsActive);
    }

    [Fact]
    public async Task SendQuizPollAsync_WhenBlocked_DeactivatesSubscriberAndRethrows()
    {
        await _subscriberService.SubscribeAsync(102, CancellationToken.None);
        _inner.ExceptionToThrow = new BotBlockedByUserException(102, new InvalidOperationException("Forbidden"));

        var quiz = new QuizQuestion { Question = "q?", Options = ["A", "B"], CorrectOptionId = 0 };

        await Assert.ThrowsAsync<BotBlockedByUserException>(() =>
            _sender.SendQuizPollAsync(102, quiz, CancellationToken.None));

        Assert.False(_subscriberStore.Subscribers[102].IsActive);
    }

    [Fact]
    public async Task SendTextAsync_WhenBlocked_DeactivatesSubscriberAndRethrows()
    {
        await _subscriberService.SubscribeAsync(103, CancellationToken.None);
        _inner.ExceptionToThrow = new BotBlockedByUserException(103, new InvalidOperationException("Forbidden"));

        await Assert.ThrowsAsync<BotBlockedByUserException>(() =>
            _sender.SendTextAsync(103, "hello", CancellationToken.None, ParseMode.Html));

        Assert.False(_subscriberStore.Subscribers[103].IsActive);
    }

    [Fact]
    public async Task SendTextAsync_WhenTransientError_DoesNotDeactivateSubscriber()
    {
        await _subscriberService.SubscribeAsync(104, CancellationToken.None);
        _inner.ExceptionToThrow = new HttpRequestException("Network timeout");

        await Assert.ThrowsAsync<HttpRequestException>(() =>
            _sender.SendTextAsync(104, "hello", CancellationToken.None));

        Assert.True(_subscriberStore.Subscribers[104].IsActive);
    }

    [Fact]
    public async Task SendTextAsync_WhenDeactivationFails_StillRethrowsOriginalBotBlockedException()
    {
        var failingSubscriberService = new FailingDeactivateSubscriberService();
        var sender = new ActiveSubscriberTelegramSender(
            _inner,
            failingSubscriberService,
            NullLogger<ActiveSubscriberTelegramSender>.Instance);
        _inner.ExceptionToThrow = new BotBlockedByUserException(105, new InvalidOperationException("Forbidden"));

        await Assert.ThrowsAsync<BotBlockedByUserException>(() =>
            sender.SendTextAsync(105, "hello", CancellationToken.None));
    }

    [Fact]
    public async Task TrySendTextAsync_SuppressesBlockedAndTransientErrors_RethrowsCancellation()
    {
        await _subscriberService.SubscribeAsync(106, CancellationToken.None);
        _inner.ExceptionToThrow = new BotBlockedByUserException(106, new InvalidOperationException("Forbidden"));

        await _sender.TrySendTextAsync(106, "hi", NullLogger.Instance, CancellationToken.None);
        Assert.False(_subscriberStore.Subscribers[106].IsActive);

        _inner.ExceptionToThrow = new TaskCanceledException("HttpClient timeout");
        await _sender.TrySendTextAsync(106, "hi", NullLogger.Instance, CancellationToken.None);

        using var cts = new CancellationTokenSource();
        cts.Cancel();
        _inner.ExceptionToThrow = new OperationCanceledException(cts.Token);
        await Assert.ThrowsAsync<OperationCanceledException>(() =>
            _sender.TrySendTextAsync(106, "hi", NullLogger.Instance, cts.Token));
    }

    private sealed class FailingDeactivateSubscriberService : ISubscriberService
    {
        public Task<Bot.Data.Stores.SubscriptionChangeResult> SubscribeAsync(long chatId, CancellationToken cancellationToken) =>
            Task.FromResult(Bot.Data.Stores.SubscriptionChangeResult.Created);
        public Task<bool> UnsubscribeAsync(long chatId, CancellationToken cancellationToken) => Task.FromResult(true);
        public Task<bool> IsActiveAsync(long chatId, CancellationToken cancellationToken) => Task.FromResult(true);
        public Task DeactivateBlockedAsync(long chatId, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("DB unavailable");
    }

    private sealed class StubTelegramSender : ITelegramSender
    {
        public Exception? ExceptionToThrow { get; set; }

        public Task SendPhotoAsync(long chatId, string imagePath, CancellationToken cancellationToken)
        {
            if (ExceptionToThrow is not null) throw ExceptionToThrow;
            return Task.CompletedTask;
        }

        public Task<string> SendQuizPollAsync(long chatId, QuizQuestion quiz, CancellationToken cancellationToken)
        {
            if (ExceptionToThrow is not null) throw ExceptionToThrow;
            return Task.FromResult("poll-1");
        }

        public Task SendTextAsync(long chatId, string text, CancellationToken cancellationToken, ParseMode parseMode = ParseMode.None)
        {
            if (ExceptionToThrow is not null) throw ExceptionToThrow;
            return Task.CompletedTask;
        }
    }
}
