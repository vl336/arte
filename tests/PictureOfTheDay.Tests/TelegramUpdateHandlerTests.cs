using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using PictureOfTheDay.Bot.Data;
using PictureOfTheDay.Bot.Data.Entities;
using PictureOfTheDay.Bot.Options;
using PictureOfTheDay.Bot.Services;
using PictureOfTheDay.Core.Content;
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
    private readonly FakeContentCatalog _catalog;
    private readonly ArtworkDeliveryService _deliveryService;
    private readonly TelegramUpdateHandler _handler;

    public TelegramUpdateHandlerTests()
    {
        _connection = new SqliteConnection("DataSource=:memory:");
        _connection.Open();

        _timeProvider = new FakeTimeProvider(new DateTimeOffset(2026, 12, 2, 5, 0, 0, TimeSpan.Zero));
        _sender = new RecordingSender();
        _catalog = new FakeContentCatalog();

        var services = new ServiceCollection();
        services.AddDbContext<AppDbContext>(opt => opt.UseSqlite(_connection));
        _serviceProvider = services.BuildServiceProvider();

        _deliveryService = new ArtworkDeliveryService(
            _serviceProvider.GetRequiredService<IServiceScopeFactory>(),
            _catalog,
            _sender,
            _timeProvider,
            NullLogger<ArtworkDeliveryService>.Instance);

        var messageLogService = new MessageLogService(
            _serviceProvider.GetRequiredService<IServiceScopeFactory>(),
            _timeProvider,
            NullLogger<MessageLogService>.Instance);

        _handler = new TelegramUpdateHandler(
            _serviceProvider.GetRequiredService<IServiceScopeFactory>(),
            _sender,
            _catalog,
            _deliveryService,
            messageLogService,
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
        Assert.Contains("/daily", _sender.Messages[0].Text);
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

    [Fact]
    public async Task HandleUpdateAsync_DailyCommand_UnsubscribedUser_SendsArtworkAndRecordsHistory()
    {
        ITelegramBotClient? dummyClient = null;
        _catalog.Add(new DateOnly(2026, 12, 2), CreateArtwork("art-daily-1"));

        await _handler.HandleUpdateAsync(dummyClient!, CreatePrivateMessage(777, "/daily"), CancellationToken.None);

        Assert.Equal(3, _sender.SentEvents.Count);
        Assert.Equal("photo:777", _sender.SentEvents[0]);
        Assert.Equal("poll:777:author?", _sender.SentEvents[1]);
        Assert.Equal("poll:777:title?", _sender.SentEvents[2]);

        await using var scope = _serviceProvider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var history = await db.SentHistory.SingleAsync(h => h.ChatId == 777);
        Assert.True(history.IsPhotoSent);
        Assert.True(history.IsAuthorQuizSent);
        Assert.True(history.IsTitleQuizSent);
        Assert.Equal("poll-777-1", history.AuthorPollId);
        Assert.Equal(0, history.AuthorCorrectOptionId);
        Assert.Equal("poll-777-2", history.TitlePollId);
        Assert.Equal(1, history.TitleCorrectOptionId);
    }

    [Fact]
    public async Task HandleUpdateAsync_DailyCommand_FollowedByBroadcastTick_DoesNotSendDuplicate()
    {
        ITelegramBotClient? dummyClient = null;
        _catalog.Add(new DateOnly(2026, 12, 2), CreateArtwork("art-daily-2"));

        await _handler.HandleUpdateAsync(dummyClient!, CreatePrivateMessage(888, "/start"), CancellationToken.None);
        _sender.SentEvents.Clear();

        // User calls /daily at 05:00 UTC (before 06:00 PublishTime)
        await _handler.HandleUpdateAsync(dummyClient!, CreatePrivateMessage(888, "/daily"), CancellationToken.None);
        Assert.Equal(3, _sender.SentEvents.Count);

        // Advance past PublishTime (06:05 UTC) and run scheduled broadcast
        _timeProvider.Advance(TimeSpan.FromMinutes(65));
        var scheduleOptions = Microsoft.Extensions.Options.Options.Create(new ScheduleOptions
        {
            PublishTime = "06:00",
            CheckInterval = TimeSpan.FromMinutes(5)
        });
        var broadcastService = new DailyBroadcastService(
            _serviceProvider.GetRequiredService<IServiceScopeFactory>(),
            _catalog,
            _deliveryService,
            _timeProvider,
            scheduleOptions,
            NullLogger<DailyBroadcastService>.Instance);

        await broadcastService.ProcessTickAsync(CancellationToken.None);

        // No duplicate messages sent by the scheduler
        Assert.Equal(3, _sender.SentEvents.Count);
    }

    [Fact]
    public async Task HandleUpdateAsync_DailyCommand_CalledTwiceSameDay_ResendsArtwork()
    {
        ITelegramBotClient? dummyClient = null;
        _catalog.Add(new DateOnly(2026, 12, 2), CreateArtwork("art-daily-3"));

        await _handler.HandleUpdateAsync(dummyClient!, CreatePrivateMessage(999, "/daily"), CancellationToken.None);
        await _handler.HandleUpdateAsync(dummyClient!, new Update
        {
            PollAnswer = new PollAnswer
            {
                PollId = "poll-999-1",
                OptionIds = [0]
            }
        }, CancellationToken.None);

        _timeProvider.Advance(TimeSpan.FromSeconds(15));
        await _handler.HandleUpdateAsync(dummyClient!, CreatePrivateMessage(999, "/daily"), CancellationToken.None);

        Assert.Equal(6, _sender.SentEvents.Count);

        await using var scope = _serviceProvider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var history = await db.SentHistory.SingleAsync(h => h.ChatId == 999);
        Assert.True(history.IsPhotoSent);
        Assert.True(history.IsAuthorQuizSent);
        Assert.True(history.IsTitleQuizSent);
        Assert.Equal("poll-999-3", history.AuthorPollId);
        Assert.Equal(0, history.AuthorCorrectOptionId);
        Assert.Null(history.AuthorSelectedOptionId);
        Assert.Null(history.AuthorAnsweredAt);
        Assert.Equal("poll-999-4", history.TitlePollId);
        Assert.Equal(1, history.TitleCorrectOptionId);
        Assert.Null(history.TitleSelectedOptionId);
        Assert.Null(history.TitleAnsweredAt);
    }

    [Fact]
    public async Task HandleUpdateAsync_DailyCommand_CalledWithinCooldown_ThrottlesRequest()
    {
        ITelegramBotClient? dummyClient = null;
        _catalog.Add(new DateOnly(2026, 12, 2), CreateArtwork("art-daily-cooldown"));

        await _handler.HandleUpdateAsync(dummyClient!, CreatePrivateMessage(1010, "/daily"), CancellationToken.None);
        _timeProvider.Advance(TimeSpan.FromSeconds(3));
        await _handler.HandleUpdateAsync(dummyClient!, CreatePrivateMessage(1010, "/daily"), CancellationToken.None);

        Assert.Equal(3, _sender.SentEvents.Count);
        Assert.Single(_sender.Messages);
        Assert.Contains("подождите", _sender.Messages[0].Text);
    }

    [Fact]
    public async Task HandleUpdateAsync_DailyCommand_BotBlockedByUser_DeactivatesSubscriber()
    {
        ITelegramBotClient? dummyClient = null;
        _catalog.Add(new DateOnly(2026, 12, 2), CreateArtwork("art-daily-blocked"));

        await _handler.HandleUpdateAsync(dummyClient!, CreatePrivateMessage(1212, "/start"), CancellationToken.None);
        _sender.BlockedChatIds.Add(1212);

        await _handler.HandleUpdateAsync(dummyClient!, CreatePrivateMessage(1212, "/daily"), CancellationToken.None);

        await using var scope = _serviceProvider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var sub = await db.Subscribers.SingleAsync(s => s.ChatId == 1212);
        Assert.False(sub.IsActive);
    }

    [Fact]
    public async Task HandleUpdateAsync_DailyCommand_DeliveryAndFallbackFail_DoesNotThrow()
    {
        ITelegramBotClient? dummyClient = null;
        _catalog.Add(new DateOnly(2026, 12, 2), CreateArtwork("art-daily-fail"));
        _sender.ThrowOnSend = true;

        var exception = await Record.ExceptionAsync(() =>
            _handler.HandleUpdateAsync(dummyClient!, CreatePrivateMessage(1313, "/daily"), CancellationToken.None));

        Assert.Null(exception);
    }

    [Fact]
    public async Task HandleUpdateAsync_DailyCommandWithBotMention_SendsArtwork()
    {
        ITelegramBotClient? dummyClient = null;
        _catalog.Add(new DateOnly(2026, 12, 2), CreateArtwork("art-daily-mention"));

        await _handler.HandleUpdateAsync(dummyClient!, CreatePrivateMessage(1414, "/daily@picture_bot"), CancellationToken.None);

        Assert.Equal(3, _sender.SentEvents.Count);
    }

    [Fact]
    public async Task HandleUpdateAsync_HelpCommand_ListsDailyAndHelp()
    {
        ITelegramBotClient? dummyClient = null;

        await _handler.HandleUpdateAsync(dummyClient!, CreatePrivateMessage(1515, "/help"), CancellationToken.None);

        Assert.Single(_sender.Messages);
        Assert.Contains("/daily", _sender.Messages[0].Text);
        Assert.Contains("/help", _sender.Messages[0].Text);
    }

    [Fact]
    public async Task HandleUpdateAsync_DailyCommand_NoArtworkForToday_SendsFallbackText()
    {
        ITelegramBotClient? dummyClient = null;

        await _handler.HandleUpdateAsync(dummyClient!, CreatePrivateMessage(111, "/daily"), CancellationToken.None);

        Assert.Single(_sender.Messages);
        Assert.Equal((111, "На сегодня картина не запланирована."), _sender.Messages[0]);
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

    [Fact]
    public async Task HandleUpdateAsync_PollAnswer_RecordsSelectedOptionsAndTimestamps()
    {
        ITelegramBotClient? dummyClient = null;
        var initialTime = _timeProvider.GetUtcNow();
        await using (var scope = _serviceProvider.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            db.SentHistory.Add(new PictureOfTheDay.Bot.Data.Entities.SentHistory
            {
                ArtworkId = "42",
                ChatId = 777,
                PublishDate = new DateOnly(2026, 12, 2),
                IsPhotoSent = true,
                IsAuthorQuizSent = true,
                IsTitleQuizSent = true,
                AuthorPollId = "poll-author-777",
                AuthorCorrectOptionId = 2,
                TitlePollId = "poll-title-777",
                TitleCorrectOptionId = 1,
                UpdatedAt = initialTime
            });
            await db.SaveChangesAsync();
        }

        // Correct author answer
        var authorAnsweredAt = _timeProvider.GetUtcNow();
        await _handler.HandleUpdateAsync(dummyClient!, new Update
        {
            PollAnswer = new PollAnswer
            {
                PollId = "poll-author-777",
                OptionIds = [2]
            }
        }, CancellationToken.None);

        // Incorrect title answer
        _timeProvider.Advance(TimeSpan.FromMinutes(1));
        var titleAnsweredAt = _timeProvider.GetUtcNow();
        await _handler.HandleUpdateAsync(dummyClient!, new Update
        {
            PollAnswer = new PollAnswer
            {
                PollId = "poll-title-777",
                OptionIds = [0]
            }
        }, CancellationToken.None);

        // Duplicate PollAnswer must not overwrite existing answer or timestamp
        _timeProvider.Advance(TimeSpan.FromMinutes(1));
        await _handler.HandleUpdateAsync(dummyClient!, new Update
        {
            PollAnswer = new PollAnswer
            {
                PollId = "poll-author-777",
                OptionIds = [3]
            }
        }, CancellationToken.None);

        // Unknown PollId and empty OptionIds must be safely ignored
        await _handler.HandleUpdateAsync(dummyClient!, new Update
        {
            PollAnswer = new PollAnswer
            {
                PollId = "unknown-poll",
                OptionIds = [1]
            }
        }, CancellationToken.None);

        await _handler.HandleUpdateAsync(dummyClient!, new Update
        {
            PollAnswer = new PollAnswer
            {
                PollId = "poll-author-777",
                OptionIds = []
            }
        }, CancellationToken.None);

        await using (var scope = _serviceProvider.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var history = await db.SentHistory.SingleAsync();
            Assert.Equal(2, history.AuthorSelectedOptionId);
            Assert.Equal(history.AuthorCorrectOptionId, history.AuthorSelectedOptionId);
            Assert.Equal(authorAnsweredAt, history.AuthorAnsweredAt);
            Assert.Equal(0, history.TitleSelectedOptionId);
            Assert.NotEqual(history.TitleCorrectOptionId, history.TitleSelectedOptionId);
            Assert.Equal(titleAnsweredAt, history.TitleAnsweredAt);
            Assert.Equal(titleAnsweredAt, history.UpdatedAt);
        }
    }

    [Fact]
    public async Task HandleUpdateAsync_PollAnswer_SendsArtworkDescriptionOnceAfterBothPollsAnswered()
    {
        ITelegramBotClient? dummyClient = null;
        var initialTime = _timeProvider.GetUtcNow();
        _catalog.AddItem(new DatasetItem
        {
            Id = 42,
            Title = "Звёздная ночь",
            Author = "Винсент ван Гог",
            Period = "XIX век · Постимпрессионизм",
            Description = "Одна из самых известных картин художника.",
            CreationYear = 1889,
            AuthorBirthYear = 1853,
            AuthorDeathYear = 1890,
            Movements = ["постимпрессионизм"],
            Countries = ["Нидерланды"]
        });

        await using (var scope = _serviceProvider.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            db.SentHistory.Add(new PictureOfTheDay.Bot.Data.Entities.SentHistory
            {
                ArtworkId = "42",
                ChatId = 888,
                PublishDate = new DateOnly(2026, 12, 2),
                IsPhotoSent = true,
                IsAuthorQuizSent = true,
                IsTitleQuizSent = true,
                AuthorPollId = "poll-author-888",
                AuthorCorrectOptionId = 0,
                TitlePollId = "poll-title-888",
                TitleCorrectOptionId = 1,
                UpdatedAt = initialTime
            });
            await db.SaveChangesAsync();
        }

        // Answer title poll first -> no description yet
        await _handler.HandleUpdateAsync(dummyClient!, new Update
        {
            PollAnswer = new PollAnswer { PollId = "poll-title-888", OptionIds = [1] }
        }, CancellationToken.None);

        Assert.Empty(_sender.Messages);

        // Answer author poll second -> description sent once
        await _handler.HandleUpdateAsync(dummyClient!, new Update
        {
            PollAnswer = new PollAnswer { PollId = "poll-author-888", OptionIds = [0] }
        }, CancellationToken.None);

        Assert.Single(_sender.Messages);
        Assert.Equal(888, _sender.Messages[0].ChatId);
        Assert.Contains("«Звёздная ночь» (1889)", _sender.Messages[0].Text);
        Assert.Contains("Автор: Винсент ван Гог (1853–1890)", _sender.Messages[0].Text);
        Assert.Contains("Страна: Нидерланды", _sender.Messages[0].Text);
        Assert.Contains("Направление: постимпрессионизм", _sender.Messages[0].Text);
        Assert.Contains("Одна из самых известных картин художника.", _sender.Messages[0].Text);
        Assert.Equal(ParseMode.Html, Assert.Single(_sender.MessageParseModes));

        // Duplicate PollAnswer must not resend description
        await _handler.HandleUpdateAsync(dummyClient!, new Update
        {
            PollAnswer = new PollAnswer { PollId = "poll-author-888", OptionIds = [1] }
        }, CancellationToken.None);

        Assert.Single(_sender.Messages);

        await using (var scope = _serviceProvider.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var history = await db.SentHistory.SingleAsync();
            Assert.True(history.IsDescriptionSent);
        }
    }

    [Fact]
    public async Task HandleUpdateAsync_PollAnswer_TransientSendFailure_ResetsIsDescriptionSent()
    {
        ITelegramBotClient? dummyClient = null;
        _catalog.AddItem(new DatasetItem
        {
            Id = 42,
            Title = "Звёздная ночь",
            Author = "Винсент ван Гог",
            Description = "Описание."
        });

        await using (var scope = _serviceProvider.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            db.SentHistory.Add(new PictureOfTheDay.Bot.Data.Entities.SentHistory
            {
                ArtworkId = "42",
                ChatId = 999,
                PublishDate = new DateOnly(2026, 12, 2),
                IsPhotoSent = true,
                IsAuthorQuizSent = true,
                IsTitleQuizSent = true,
                AuthorPollId = "poll-author-999",
                AuthorCorrectOptionId = 0,
                AuthorSelectedOptionId = 0,
                TitlePollId = "poll-title-999",
                TitleCorrectOptionId = 1,
                UpdatedAt = _timeProvider.GetUtcNow()
            });
            await db.SaveChangesAsync();
        }

        _sender.ThrowOnSend = true;
        await _handler.HandleUpdateAsync(dummyClient!, new Update
        {
            PollAnswer = new PollAnswer { PollId = "poll-title-999", OptionIds = [1] }
        }, CancellationToken.None);

        Assert.Empty(_sender.Messages);
        await using (var scope = _serviceProvider.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var history = await db.SentHistory.SingleAsync();
            Assert.False(history.IsDescriptionSent);
        }
    }

    [Fact]
    public async Task HandleUpdateAsync_StatsCommand_WithNoAnswers_ReturnsEmptyStateMessage()
    {
        ITelegramBotClient? dummyClient = null;

        // No SentHistory rows at all
        await _handler.HandleUpdateAsync(dummyClient!, CreatePrivateMessage(500, "/stats"), CancellationToken.None);

        // SentHistory row with unanswered polls
        await using (var scope = _serviceProvider.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            db.SentHistory.Add(new PictureOfTheDay.Bot.Data.Entities.SentHistory
            {
                ArtworkId = "1",
                ChatId = 500,
                PublishDate = new DateOnly(2026, 12, 2),
                IsPhotoSent = true,
                IsAuthorQuizSent = true,
                IsTitleQuizSent = true,
                AuthorPollId = "poll-a",
                AuthorCorrectOptionId = 1,
                TitlePollId = "poll-t",
                TitleCorrectOptionId = 2,
                UpdatedAt = _timeProvider.GetUtcNow()
            });
            await db.SaveChangesAsync();
        }

        await _handler.HandleUpdateAsync(dummyClient!, CreatePrivateMessage(500, "/stats"), CancellationToken.None);

        Assert.Equal(2, _sender.Messages.Count);
        Assert.All(_sender.Messages, m =>
        {
            Assert.Equal(500, m.ChatId);
            Assert.Contains("Вы ещё не ответили ни на один опрос", m.Text);
        });
    }

    [Fact]
    public async Task HandleUpdateAsync_StatsCommand_WithAnsweredPolls_ReturnsTotalAndAccuracy()
    {
        ITelegramBotClient? dummyClient = null;
        var now = _timeProvider.GetUtcNow();

        await using (var scope = _serviceProvider.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            db.SentHistory.AddRange(
                // User 600: 2 correct (author + title)
                new PictureOfTheDay.Bot.Data.Entities.SentHistory
                {
                    ArtworkId = "1",
                    ChatId = 600,
                    PublishDate = new DateOnly(2026, 12, 1),
                    AuthorCorrectOptionId = 1,
                    AuthorSelectedOptionId = 1,
                    TitleCorrectOptionId = 2,
                    TitleSelectedOptionId = 2,
                    UpdatedAt = now
                },
                // User 600: 1 wrong (author), title unanswered
                new PictureOfTheDay.Bot.Data.Entities.SentHistory
                {
                    ArtworkId = "2",
                    ChatId = 600,
                    PublishDate = new DateOnly(2026, 12, 2),
                    AuthorCorrectOptionId = 0,
                    AuthorSelectedOptionId = 3,
                    TitleCorrectOptionId = 1,
                    TitleSelectedOptionId = null,
                    UpdatedAt = now
                },
                // Different user 601: must not affect user 600 stats
                new PictureOfTheDay.Bot.Data.Entities.SentHistory
                {
                    ArtworkId = "1",
                    ChatId = 601,
                    PublishDate = new DateOnly(2026, 12, 1),
                    AuthorCorrectOptionId = 0,
                    AuthorSelectedOptionId = 0,
                    UpdatedAt = now
                });
            await db.SaveChangesAsync();
        }

        await _handler.HandleUpdateAsync(dummyClient!, CreatePrivateMessage(600, "/stats"), CancellationToken.None);

        var message = Assert.Single(_sender.Messages);
        Assert.Equal(600, message.ChatId);
        Assert.Contains("Ответов: 3", message.Text);
        Assert.Contains("Правильных: 2 (67%)", message.Text);
    }

    [Fact]
    public async Task HandleUpdateAsync_StatsCommand_AfterPollAnswerUpdates_ReflectsNewAnswers()
    {
        ITelegramBotClient? dummyClient = null;
        var now = _timeProvider.GetUtcNow();

        await using (var scope = _serviceProvider.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            db.SentHistory.Add(new PictureOfTheDay.Bot.Data.Entities.SentHistory
            {
                ArtworkId = "10",
                ChatId = 700,
                PublishDate = new DateOnly(2026, 12, 2),
                IsPhotoSent = true,
                IsAuthorQuizSent = true,
                IsTitleQuizSent = true,
                AuthorPollId = "stats-poll-author",
                AuthorCorrectOptionId = 1,
                TitlePollId = "stats-poll-title",
                TitleCorrectOptionId = 2,
                UpdatedAt = now
            });
            await db.SaveChangesAsync();
        }

        await _handler.HandleUpdateAsync(dummyClient!, new Update
        {
            PollAnswer = new PollAnswer
            {
                PollId = "stats-poll-author",
                OptionIds = [1]
            }
        }, CancellationToken.None);

        await _handler.HandleUpdateAsync(dummyClient!, new Update
        {
            PollAnswer = new PollAnswer
            {
                PollId = "stats-poll-title",
                OptionIds = [0]
            }
        }, CancellationToken.None);

        await _handler.HandleUpdateAsync(dummyClient!, CreatePrivateMessage(700, "/stats"), CancellationToken.None);

        var message = Assert.Single(_sender.Messages);
        Assert.Equal(700, message.ChatId);
        Assert.Contains("Ответов: 2", message.Text);
        Assert.Contains("Правильных: 1 (50%)", message.Text);
    }

    [Fact]
    public async Task HandleUpdateAsync_PrivateMessages_AreLoggedWithSenderAndCommandInfo()
    {
        var commandUpdate = new Update
        {
            Id = 101,
            Message = new Message
            {
                Id = 55,
                Date = new DateTime(2026, 12, 2, 5, 1, 0, DateTimeKind.Utc),
                Chat = new Chat { Id = 12345, Type = ChatType.Private, Username = "alice_chat" },
                From = new User
                {
                    Id = 12345,
                    IsBot = false,
                    FirstName = "Alice",
                    LastName = "Art",
                    Username = "alice_user"
                },
                Text = "/start"
            }
        };

        var plainTextUpdate = new Update
        {
            Id = 102,
            Message = new Message
            {
                Id = 56,
                Date = new DateTime(2026, 12, 2, 5, 2, 0, DateTimeKind.Utc),
                Chat = new Chat { Id = 12345, Type = ChatType.Private, Username = "alice_chat" },
                From = new User { Id = 12345, IsBot = false, FirstName = "Alice" },
                Text = "Привет, бот!"
            }
        };

        var nonTextUpdate = new Update
        {
            Id = 103,
            Message = new Message
            {
                Id = 57,
                Date = new DateTime(2026, 12, 2, 5, 3, 0, DateTimeKind.Utc),
                Chat = new Chat { Id = 12345, Type = ChatType.Private },
                From = new User { Id = 12345, IsBot = false, FirstName = "Alice" },
                Sticker = new Sticker { FileId = "stk_1", FileUniqueId = "stk_u1", Width = 512, Height = 512 }
            }
        };

        await _handler.HandleUpdateAsync(null!, commandUpdate, CancellationToken.None);
        await _handler.HandleUpdateAsync(null!, plainTextUpdate, CancellationToken.None);
        await _handler.HandleUpdateAsync(null!, nonTextUpdate, CancellationToken.None);

        await using var scope = _serviceProvider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var logs = await db.MessageLogs.OrderBy(x => x.Id).ToListAsync();

        Assert.Equal(3, logs.Count);

        Assert.Equal(MessageDirection.Incoming, logs[0].Direction);
        Assert.True(logs[0].IsSuccess);
        Assert.Equal(12345, logs[0].ChatId);
        Assert.Equal("Private", logs[0].ChatType);
        Assert.Equal("alice_chat", logs[0].ChatUsername);
        Assert.Equal(12345, logs[0].FromUserId);
        Assert.Equal("alice_user", logs[0].FromUsername);
        Assert.Equal("Alice", logs[0].FromFirstName);
        Assert.Equal("Art", logs[0].FromLastName);
        Assert.False(logs[0].FromIsBot);
        Assert.Null(logs[0].ToChatId);
        Assert.Equal(55, logs[0].TelegramMessageId);
        Assert.Equal(101, logs[0].UpdateId);
        Assert.Equal("/start", logs[0].Command);
        Assert.Equal("/start", logs[0].Text);
        Assert.Equal("Text", logs[0].MessageType);

        Assert.Null(logs[1].Command);
        Assert.Equal("Привет, бот!", logs[1].Text);

        Assert.Equal("Sticker", logs[2].MessageType);
        Assert.Null(logs[2].Text);
    }

    [Fact]
    public async Task HandleUpdateAsync_NonPrivateMessage_IsNotLogged()
    {
        var groupUpdate = new Update
        {
            Id = 201,
            Message = new Message
            {
                Id = 77,
                Chat = new Chat { Id = -100999, Type = ChatType.Group, Title = "Art Group" },
                From = new User { Id = 42, IsBot = false, FirstName = "Bob" },
                Text = "/start"
            }
        };

        await _handler.HandleUpdateAsync(null!, groupUpdate, CancellationToken.None);

        await using var scope = _serviceProvider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.Empty(await db.MessageLogs.ToListAsync());
    }

    [Fact]
    public async Task HandleUpdateAsync_CommandNormalizationAndBareSlash_AreHandledCorrectly()
    {
        var botCommandUpdate = new Update
        {
            Id = 301,
            Message = new Message
            {
                Id = 81,
                Chat = new Chat { Id = 555, Type = ChatType.Private },
                Text = "/HELP@picture_bot\nextra"
            }
        };

        var bareSlashUpdate = new Update
        {
            Id = 302,
            Message = new Message
            {
                Id = 82,
                Chat = new Chat { Id = 555, Type = ChatType.Private },
                Text = "/"
            }
        };

        await _handler.HandleUpdateAsync(null!, botCommandUpdate, CancellationToken.None);
        await _handler.HandleUpdateAsync(null!, bareSlashUpdate, CancellationToken.None);

        await using var scope = _serviceProvider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var logs = await db.MessageLogs.Where(x => x.ChatId == 555).OrderBy(x => x.Id).ToListAsync();

        Assert.Equal(2, logs.Count);
        Assert.Equal("/help", logs[0].Command);
        Assert.Single(_sender.Messages); // /help replied once
        Assert.Null(logs[1].Command); // bare "/" is not treated as a command
    }

    [Fact]
    public async Task MessageLogService_WhenDatabaseFails_DoesNotThrow()
    {
        using var uninitializedConnection = new SqliteConnection("DataSource=:memory:");
        uninitializedConnection.Open();

        var services = new ServiceCollection();
        services.AddDbContext<AppDbContext>(opt => opt.UseSqlite(uninitializedConnection));
        await using var provider = services.BuildServiceProvider();

        var logService = new MessageLogService(
            provider.GetRequiredService<IServiceScopeFactory>(),
            _timeProvider,
            NullLogger<MessageLogService>.Instance);

        var message = new Message
        {
            Id = 1,
            Chat = new Chat { Id = 777, Type = ChatType.Private },
            Text = "/start"
        };

        // MessageLogs table does not exist in uninitializedConnection; must swallow DB error.
        await logService.LogIncomingMessageAsync(1, message, CancellationToken.None);
    }

    private static Update CreatePrivateMessage(long chatId, string text) => new()
    {
        Message = new Message
        {
            Chat = new Chat { Id = chatId, Type = ChatType.Private },
            Text = text
        }
    };

    private sealed class FakeContentCatalog : IContentCatalog
    {
        private readonly Dictionary<DateOnly, Artwork> _items = new();
        private readonly Dictionary<string, DatasetItem> _datasetItems = new(StringComparer.Ordinal);

        public void Add(DateOnly date, Artwork artwork) => _items[date] = artwork;
        public void AddItem(DatasetItem item) => _datasetItems[item.Id.ToString()] = item;
        public Artwork? GetByDate(DateOnly date) => _items.GetValueOrDefault(date);
        public DatasetItem? GetItemById(string artworkId) => _datasetItems.GetValueOrDefault(artworkId);
        public string GetImagePath(Artwork artwork) => artwork.ImageFile;
    }

    private sealed class RecordingSender : ITelegramSender
    {
        public List<(long ChatId, string Text)> Messages { get; } = [];
        public List<ParseMode> MessageParseModes { get; } = [];
        private int _pollCounter;
        public List<string> SentEvents { get; } = [];
        public HashSet<long> BlockedChatIds { get; } = [];
        public bool ThrowOnSend { get; set; }

        public Task SendPhotoAsync(long chatId, string imagePath, CancellationToken cancellationToken)
        {
            CheckFailures(chatId);
            SentEvents.Add($"photo:{chatId}");
            return Task.CompletedTask;
        }

        public Task<string> SendQuizPollAsync(long chatId, QuizQuestion quiz, CancellationToken cancellationToken)
        {
            CheckFailures(chatId);
            SentEvents.Add($"poll:{chatId}:{quiz.Question}");
            _pollCounter++;
            return Task.FromResult($"poll-{chatId}-{_pollCounter}");
        }

        public Task SendTextAsync(
            long chatId,
            string text,
            CancellationToken cancellationToken,
            ParseMode parseMode = ParseMode.None)
        {
            CheckFailures(chatId);
            Messages.Add((chatId, text));
            MessageParseModes.Add(parseMode);
            return Task.CompletedTask;
        }

        private void CheckFailures(long chatId)
        {
            if (BlockedChatIds.Contains(chatId))
            {
                throw new BotBlockedByUserException(chatId, new InvalidOperationException("Forbidden"));
            }

            if (ThrowOnSend)
            {
                throw new InvalidOperationException("Simulated send failure");
            }
        }
    }
}
