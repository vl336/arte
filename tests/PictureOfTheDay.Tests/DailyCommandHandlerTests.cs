using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using PictureOfTheDay.Bot.Services;
using PictureOfTheDay.Bot.Services.Commands;
using PictureOfTheDay.Core.Content;
using PictureOfTheDay.Core.Models;
using Telegram.Bot.Types.Enums;

namespace PictureOfTheDay.Tests;

public sealed class DailyCommandHandlerTests
{
    private readonly FakeTimeProvider _timeProvider = new(new DateTimeOffset(2026, 12, 2, 10, 0, 0, TimeSpan.Zero));
    private readonly FakeSchedulePlanner _schedulePlanner = new();
    private readonly StubDeliveryService _deliveryService = new();
    private readonly StubSender _sender = new();
    private readonly DailyCommandHandler _handler;

    public DailyCommandHandlerTests()
    {
        _handler = new DailyCommandHandler(
            _schedulePlanner,
            _deliveryService,
            _sender,
            _timeProvider,
            NullLogger<DailyCommandHandler>.Instance);
    }

    [Fact]
    public async Task HandleAsync_NoArtworkScheduled_SendsNotice()
    {
        await _handler.HandleAsync(100, CancellationToken.None);

        var text = Assert.Single(_sender.Texts);
        Assert.Contains("не запланирована", text);
        Assert.Equal(0, _deliveryService.CallCount);
    }

    [Fact]
    public async Task HandleAsync_WithinCooldown_ThrottlesSecondRequest()
    {
        _schedulePlanner.Add(new DateOnly(2026, 12, 2), CreateArtwork("art-1"));

        await _handler.HandleAsync(100, CancellationToken.None);
        _timeProvider.Advance(TimeSpan.FromSeconds(5));
        await _handler.HandleAsync(100, CancellationToken.None);

        Assert.Equal(1, _deliveryService.CallCount);
        var text = Assert.Single(_sender.Texts);
        Assert.Contains("подождите", text);
    }

    [Fact]
    public async Task HandleAsync_DeliveryFails_SendsFallbackMessage()
    {
        _schedulePlanner.Add(new DateOnly(2026, 12, 2), CreateArtwork("art-1"));
        _deliveryService.ExceptionToThrow = new InvalidOperationException("Boom");

        await _handler.HandleAsync(100, CancellationToken.None);

        var text = Assert.Single(_sender.Texts);
        Assert.Contains("Не удалось отправить", text);
    }

    [Fact]
    public async Task HandleAsync_BotBlockedDuringDelivery_DoesNotSendFallbackMessage()
    {
        _schedulePlanner.Add(new DateOnly(2026, 12, 2), CreateArtwork("art-1"));
        _deliveryService.ExceptionToThrow = new BotBlockedByUserException(100, new InvalidOperationException("Forbidden"));

        await _handler.HandleAsync(100, CancellationToken.None);

        Assert.Empty(_sender.Texts);
    }

    [Fact]
    public async Task HandleAsync_AfterCooldownExpires_DeliversAgain()
    {
        _schedulePlanner.Add(new DateOnly(2026, 12, 2), CreateArtwork("art-1"));

        await _handler.HandleAsync(100, CancellationToken.None);
        _timeProvider.Advance(TimeSpan.FromSeconds(10));
        await _handler.HandleAsync(100, CancellationToken.None);

        Assert.Equal(2, _deliveryService.CallCount);
        Assert.Empty(_sender.Texts);
    }

    [Fact]
    public async Task HandleAsync_WhenCancelled_RethrowsOperationCanceledException()
    {
        _schedulePlanner.Add(new DateOnly(2026, 12, 2), CreateArtwork("art-1"));
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        _deliveryService.ExceptionToThrow = new OperationCanceledException(cts.Token);

        await Assert.ThrowsAsync<OperationCanceledException>(() =>
            _handler.HandleAsync(100, cts.Token));
    }

    private static Artwork CreateArtwork(string id) => new()
    {
        Id = id,
        ImageFile = $"{id}.png",
        AuthorQuiz = new QuizQuestion { Question = "a?", Options = ["A", "B"], CorrectOptionId = 0 },
        TitleQuiz = new QuizQuestion { Question = "t?", Options = ["X", "Y"], CorrectOptionId = 1 }
    };

    private sealed class FakeSchedulePlanner : IDailyArtworkSelector
    {
        private readonly Dictionary<DateOnly, DailyArtworkPlan> _plans = new();
        public void Add(DateOnly date, Artwork artwork, string? preMessage = null) =>
            _plans[date] = new DailyArtworkPlan(date, artwork, preMessage);
        public Task<DailyArtworkPlan?> GetPlanForDateAsync(DateOnly date, CancellationToken cancellationToken) =>
            Task.FromResult(_plans.GetValueOrDefault(date));
    }

    private sealed class StubDeliveryService : IArtworkDeliveryService
    {
        public int CallCount { get; private set; }
        public Exception? ExceptionToThrow { get; set; }

        public Task DeliverAsync(long chatId, DailyArtworkPlan plan, bool forceResend, CancellationToken cancellationToken)
        {
            CallCount++;
            if (ExceptionToThrow is not null) throw ExceptionToThrow;
            return Task.CompletedTask;
        }
    }

    private sealed class StubSender : ITelegramSender
    {
        public List<string> Texts { get; } = [];
        public Task SendPhotoAsync(long chatId, string imagePath, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task<string> SendQuizPollAsync(long chatId, QuizQuestion quiz, CancellationToken cancellationToken) => Task.FromResult("poll");

        public Task SendTextAsync(long chatId, string text, CancellationToken cancellationToken, ParseMode parseMode = ParseMode.None)
        {
            Texts.Add(text);
            return Task.CompletedTask;
        }
    }
}
