using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using PictureOfTheDay.Bot.Data;
using PictureOfTheDay.Bot.Services;
using PictureOfTheDay.Core.Models;
using Telegram.Bot;
using Telegram.Bot.Types;
using Telegram.Bot.Types.Enums;

namespace PictureOfTheDay.Tests;

public sealed class TelegramUpdateHandlerTests : IAsyncLifetime
{
    private readonly SqliteConnection _connection;
    private readonly ServiceProvider _serviceProvider;
    private readonly FakeTimeProvider _timeProvider;
    private readonly RecordingSender _sender;
    private readonly TelegramUpdateHandler _handler;

    public TelegramUpdateHandlerTests()
    {
        _connection = new SqliteConnection("DataSource=:memory:");
        _connection.Open();

        _timeProvider = new FakeTimeProvider(new DateTimeOffset(2026, 12, 2, 12, 0, 0, TimeSpan.Zero));
        _sender = new RecordingSender();

        var services = new ServiceCollection();
        services.AddDbContext<AppDbContext>(opt => opt.UseSqlite(_connection));
        _serviceProvider = services.BuildServiceProvider();

        _handler = new TelegramUpdateHandler(
            _serviceProvider.GetRequiredService<IServiceScopeFactory>(),
            _sender,
            _timeProvider,
            NullLogger<TelegramUpdateHandler>.Instance);
    }

    public async Task InitializeAsync()
    {
        await using var scope = _serviceProvider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Database.EnsureCreatedAsync();
    }

    public async Task DisposeAsync()
    {
        await _serviceProvider.DisposeAsync();
        await _connection.DisposeAsync();
    }

    [Fact]
    public async Task HandleUpdateAsync_StartAndStopCommands_ToggleSubscriberState()
    {
        ITelegramBotClient? dummyClient = null;

        await _handler.HandleUpdateAsync(dummyClient!, CreatePrivateMessage(555, "/start"), CancellationToken.None);

        await using (var scope = _serviceProvider.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var sub = await db.Subscribers.SingleAsync(s => s.ChatId == 555);
            Assert.True(sub.IsActive);
        }

        await _handler.HandleUpdateAsync(dummyClient!, CreatePrivateMessage(555, "/stop"), CancellationToken.None);

        await using (var scope = _serviceProvider.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var sub = await db.Subscribers.SingleAsync(s => s.ChatId == 555);
            Assert.False(sub.IsActive);
        }

        // Reactivate via /start
        await _handler.HandleUpdateAsync(dummyClient!, CreatePrivateMessage(555, "/start"), CancellationToken.None);

        await using (var scope = _serviceProvider.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var sub = await db.Subscribers.SingleAsync(s => s.ChatId == 555);
            Assert.True(sub.IsActive);
        }

        Assert.Equal(3, _sender.Messages.Count);
    }

    [Fact]
    public async Task HandleUpdateAsync_GroupChatMessage_IsIgnored()
    {
        ITelegramBotClient? dummyClient = null;
        var update = new Update
        {
            Message = new Message
            {
                Chat = new Chat { Id = -100123, Type = ChatType.Group },
                Text = "/start"
            }
        };

        await _handler.HandleUpdateAsync(dummyClient!, update, CancellationToken.None);

        Assert.Empty(_sender.Messages);
    }

    private static Update CreatePrivateMessage(long chatId, string text) => new()
    {
        Message = new Message
        {
            Chat = new Chat { Id = chatId, Type = ChatType.Private },
            Text = text
        }
    };

    private sealed class RecordingSender : ITelegramSender
    {
        public List<(long ChatId, string Text)> Messages { get; } = [];
        public Task SendPhotoAsync(long chatId, string imagePath, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task SendQuizPollAsync(long chatId, QuizQuestion quiz, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task SendTextAsync(long chatId, string text, CancellationToken cancellationToken)
        {
            Messages.Add((chatId, text));
            return Task.CompletedTask;
        }
    }
}
