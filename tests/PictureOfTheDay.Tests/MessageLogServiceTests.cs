using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using PictureOfTheDay.Bot.Data.Entities;
using PictureOfTheDay.Bot.Services;
using PictureOfTheDay.Core.Models;
using PictureOfTheDay.Tests.Fakes;
using Telegram.Bot.Types;
using Telegram.Bot.Types.Enums;

namespace PictureOfTheDay.Tests;

public sealed class MessageLogServiceTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 30, 9, 30, 0, TimeSpan.Zero);

    private readonly InMemoryMessageLogStore _store = new();
    private readonly FakeTimeProvider _timeProvider = new(Now);
    private readonly MessageLogService _service;

    public MessageLogServiceTests()
    {
        _service = new MessageLogService(_store, _timeProvider, NullLogger<MessageLogService>.Instance);
    }

    [Fact]
    public async Task LogIncomingMessageAsync_MapsAllMetadataFieldsAndDateKinds()
    {
        var message = new Message
        {
            Id = 55,
            Date = new DateTime(2026, 12, 30, 9, 15, 0, DateTimeKind.Unspecified),
            Chat = new Chat { Id = 12345, Type = ChatType.Private, Username = "chat_user" },
            From = new User
            {
                Id = 999,
                IsBot = false,
                Username = "sender_user",
                FirstName = "Ivan",
                LastName = "Petrov"
            },
            ReplyToMessage = new Message { Id = 40 },
            Text = "/start@art_bot"
        };

        await _service.LogIncomingMessageAsync(updateId: 777, message, CancellationToken.None);

        var entry = Assert.Single(_store.Logs);
        Assert.Equal(MessageDirection.Incoming, entry.Direction);
        Assert.True(entry.IsSuccess);
        Assert.Null(entry.ErrorMessage);
        Assert.Equal(12345, entry.ChatId);
        Assert.Equal("Private", entry.ChatType);
        Assert.Equal("chat_user", entry.ChatUsername);
        Assert.Equal(999, entry.FromUserId);
        Assert.Equal("sender_user", entry.FromUsername);
        Assert.Equal("Ivan", entry.FromFirstName);
        Assert.Equal("Petrov", entry.FromLastName);
        Assert.False(entry.FromIsBot);
        Assert.Null(entry.ToChatId);
        Assert.Equal(55, entry.TelegramMessageId);
        Assert.Equal(777, entry.UpdateId);
        Assert.Equal(40, entry.ReplyToMessageId);
        Assert.Equal("Text", entry.MessageType);
        Assert.Equal("/start@art_bot", entry.Text);
        Assert.Equal("/start", entry.Command);
        Assert.Equal(new DateTimeOffset(2026, 12, 30, 9, 15, 0, TimeSpan.Zero), entry.TelegramDate);
        Assert.Equal(Now, entry.LoggedAt);
    }

    [Fact]
    public async Task LogIncomingMessageAsync_DefaultDateAndNonPositiveIds_MappedAsNull()
    {
        var message = new Message
        {
            Id = 0,
            Date = default,
            Chat = new Chat { Id = 100, Type = ChatType.Private },
            Text = "hello"
        };

        await _service.LogIncomingMessageAsync(updateId: 0, message, CancellationToken.None);

        var entry = Assert.Single(_store.Logs);
        Assert.Null(entry.TelegramMessageId);
        Assert.Null(entry.UpdateId);
        Assert.Null(entry.TelegramDate);
    }

    [Fact]
    public async Task LogIncomingMessageAsync_TextFallsBackFromCaptionToPollQuestion()
    {
        var captionMsg = new Message
        {
            Id = 1,
            Chat = new Chat { Id = 100, Type = ChatType.Private },
            Caption = "Photo caption",
            Photo = [new PhotoSize { FileId = "f1", FileUniqueId = "fu1", Width = 10, Height = 10 }]
        };
        var pollMsg = new Message
        {
            Id = 2,
            Chat = new Chat { Id = 100, Type = ChatType.Private },
            Poll = new Poll { Id = "poll-99", Question = "Poll question?" }
        };

        await _service.LogIncomingMessageAsync(1, captionMsg, CancellationToken.None);
        await _service.LogIncomingMessageAsync(2, pollMsg, CancellationToken.None);

        Assert.Equal(2, _store.Logs.Count);
        Assert.Equal("Photo caption", _store.Logs[0].Text);
        Assert.Equal("Photo", _store.Logs[0].MessageType);
        Assert.Equal("Poll question?", _store.Logs[1].Text);
        Assert.Equal("poll-99", _store.Logs[1].PollId);
        Assert.Equal("Poll", _store.Logs[1].MessageType);
    }

    [Fact]
    public async Task LogIncomingMessageAsync_TruncatesOversizedColumns()
    {
        var message = new Message
        {
            Id = 3,
            Chat = new Chat { Id = 100, Type = ChatType.Private, Username = new string('c', 200) },
            From = new User
            {
                Id = 100,
                Username = new string('u', 200),
                FirstName = new string('f', 200),
                LastName = new string('l', 200)
            },
            Text = "/" + new string('x', 100),
            Poll = new Poll { Id = new string('p', 200), Question = "q" }
        };

        await _service.LogIncomingMessageAsync(1, message, CancellationToken.None);

        var entry = Assert.Single(_store.Logs);
        Assert.Equal(128, entry.ChatUsername!.Length);
        Assert.Equal(128, entry.FromUsername!.Length);
        Assert.Equal(128, entry.FromFirstName!.Length);
        Assert.Equal(128, entry.FromLastName!.Length);
        Assert.Equal(64, entry.Command!.Length);
        Assert.Equal(128, entry.PollId!.Length);
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("", null)]
    [InlineData("   ", null)]
    [InlineData("hello world", null)]
    [InlineData("/", null)]
    [InlineData("/@my_bot", null)]
    [InlineData("/start", "/start")]
    [InlineData("/Start", "/start")]
    [InlineData("  /DAILY@picture_bot arg1 arg2", "/daily")]
    [InlineData("/HELP@Bot\nsecond line", "/help")]
    public void ExtractCommand_NormalizesAndFiltersInputs(string? input, string? expected)
    {
        Assert.Equal(expected, MessageLogService.ExtractCommand(input));
    }

    [Fact]
    public async Task LogOutgoingTextAsync_Success_RecordsSentMessageMetadata()
    {
        var sentMessage = new Message
        {
            Id = 501,
            Date = new DateTime(2026, 12, 30, 9, 29, 0, DateTimeKind.Utc),
            Chat = new Chat { Id = 2001, Type = ChatType.Private, Username = "recipient" },
            From = new User { Id = 777, IsBot = true, Username = "art_bot", FirstName = "ArtBot" },
            ReplyToMessage = new Message { Id = 500 },
            Text = "Добро пожаловать!"
        };

        await _service.LogOutgoingTextAsync(2001, "Добро пожаловать!", sentMessage, null, CancellationToken.None);

        var entry = Assert.Single(_store.Logs);
        Assert.Equal(MessageDirection.Outgoing, entry.Direction);
        Assert.True(entry.IsSuccess);
        Assert.Null(entry.ErrorMessage);
        Assert.Equal(2001, entry.ChatId);
        Assert.Equal(2001, entry.ToChatId);
        Assert.Equal("Private", entry.ChatType);
        Assert.Equal("recipient", entry.ChatUsername);
        Assert.Equal(777, entry.FromUserId);
        Assert.Equal("art_bot", entry.FromUsername);
        Assert.Equal("ArtBot", entry.FromFirstName);
        Assert.True(entry.FromIsBot);
        Assert.Equal(501, entry.TelegramMessageId);
        Assert.Equal(500, entry.ReplyToMessageId);
        Assert.Equal("Text", entry.MessageType);
        Assert.Equal("Добро пожаловать!", entry.Text);
        Assert.Null(entry.MediaFileName);
        Assert.Null(entry.PollOptionsJson);
        Assert.Equal(new DateTimeOffset(2026, 12, 30, 9, 29, 0, TimeSpan.Zero), entry.TelegramDate);
        Assert.Equal(Now, entry.LoggedAt);
    }

    [Fact]
    public async Task LogOutgoingTextAsync_Failure_RecordsTruncatedErrorAndDefaults()
    {
        var longError = new InvalidOperationException(new string('E', 3000));

        await _service.LogOutgoingTextAsync(2002, "Hello", sentMessage: null, error: longError, CancellationToken.None);

        var entry = Assert.Single(_store.Logs);
        Assert.Equal(MessageDirection.Outgoing, entry.Direction);
        Assert.False(entry.IsSuccess);
        Assert.NotNull(entry.ErrorMessage);
        Assert.Equal(2048, entry.ErrorMessage.Length);
        Assert.Equal(2002, entry.ChatId);
        Assert.Equal(2002, entry.ToChatId);
        Assert.Equal("Private", entry.ChatType);
        Assert.True(entry.FromIsBot);
        Assert.Null(entry.TelegramMessageId);
        Assert.Null(entry.TelegramDate);
        Assert.Equal("Hello", entry.Text);
    }

    [Fact]
    public async Task LogOutgoingPhotoAsync_ExtractsFileNameTruncatesAndCapturesCaption()
    {
        var longFileName = new string('a', 300) + ".jpg";
        var imagePath = Path.Combine("dataset", "paintings", longFileName);
        var sentMessage = new Message
        {
            Id = 601,
            Date = new DateTime(2026, 12, 30, 9, 29, 0, DateTimeKind.Utc),
            Chat = new Chat { Id = 3001, Type = ChatType.Private },
            Caption = "Подпись к фото"
        };

        await _service.LogOutgoingPhotoAsync(3001, imagePath, sentMessage, null, CancellationToken.None);

        var entry = Assert.Single(_store.Logs);
        Assert.Equal(MessageDirection.Outgoing, entry.Direction);
        Assert.True(entry.IsSuccess);
        Assert.Equal("Photo", entry.MessageType);
        Assert.Equal("Подпись к фото", entry.Text);
        Assert.NotNull(entry.MediaFileName);
        Assert.Equal(256, entry.MediaFileName.Length);
        Assert.Equal(601, entry.TelegramMessageId);
    }

    [Fact]
    public async Task LogOutgoingPhotoAsync_Failure_LogsErrorAndFileName()
    {
        var error = new IOException("Disk error");

        await _service.LogOutgoingPhotoAsync(3002, "/images/monet.jpg", sentMessage: null, error, CancellationToken.None);

        var entry = Assert.Single(_store.Logs);
        Assert.False(entry.IsSuccess);
        Assert.Equal("Disk error", entry.ErrorMessage);
        Assert.Equal("monet.jpg", entry.MediaFileName);
        Assert.Null(entry.Text);
    }

    [Fact]
    public async Task LogOutgoingQuizPollAsync_SerializesCyrillicOptionsWithoutUnicodeEscaping()
    {
        var quiz = new QuizQuestion
        {
            Question = "Кто написал эту картину?",
            Options = ["Клод Моне", "Винсент ван Гог", "Ян Вермеер", "Рембрандт"],
            CorrectOptionId = 0
        };
        var sentMessage = new Message
        {
            Id = 701,
            Date = new DateTime(2026, 12, 30, 9, 29, 0, DateTimeKind.Utc),
            Chat = new Chat { Id = 4001, Type = ChatType.Private },
            Poll = new Poll { Id = "poll-abc-1" }
        };

        await _service.LogOutgoingQuizPollAsync(4001, quiz, sentMessage, null, CancellationToken.None);

        var entry = Assert.Single(_store.Logs);
        Assert.Equal(MessageDirection.Outgoing, entry.Direction);
        Assert.True(entry.IsSuccess);
        Assert.Equal("Poll", entry.MessageType);
        Assert.Equal("Кто написал эту картину?", entry.Text);
        Assert.Equal("poll-abc-1", entry.PollId);
        Assert.NotNull(entry.PollOptionsJson);
        Assert.Contains("Клод Моне", entry.PollOptionsJson);
        Assert.DoesNotContain("\\u04", entry.PollOptionsJson);

        var parsed = JsonSerializer.Deserialize<string[]>(entry.PollOptionsJson);
        Assert.Equal(quiz.Options, parsed);
    }

    [Fact]
    public async Task SaveEntryAsync_StoreThrowsCancellation_RethrowsOnlyWhenCallerTokenCancelled()
    {
        var message = new Message
        {
            Id = 1,
            Chat = new Chat { Id = 5001, Type = ChatType.Private },
            Text = "test"
        };

        // Timeout / non-caller TaskCanceledException must be swallowed
        _store.ExceptionToThrow = new TaskCanceledException("DB timeout");
        await _service.LogIncomingMessageAsync(1, message, CancellationToken.None);

        // Caller cancellation must be rethrown
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        _store.ExceptionToThrow = new OperationCanceledException(cts.Token);

        await Assert.ThrowsAsync<OperationCanceledException>(() =>
            _service.LogIncomingMessageAsync(1, message, cts.Token));
    }
}
