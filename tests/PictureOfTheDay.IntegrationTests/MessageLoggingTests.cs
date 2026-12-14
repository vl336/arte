using System.Net;
using PictureOfTheDay.Bot.Data.Entities;
using PictureOfTheDay.IntegrationTests.Infrastructure;

namespace PictureOfTheDay.IntegrationTests;

[Collection(PostgresCollection.Name)]
public sealed class MessageLoggingTests(PostgresContainerFixture postgres) : IAsyncLifetime
{
    private readonly BotTestApp _app = new(postgres);

    public Task InitializeAsync() => _app.InitializeAsync();
    public Task DisposeAsync() => _app.DisposeAsync();

    [Fact]
    public async Task StartAndDailyCommands_LogIncomingAndOutgoingMessagesAcrossChats()
    {
        var chat1 = _app.NewChatId();
        var chat2 = _app.NewChatId();

        await _app.SendCommandAsync(chat1, "/start");
        await _app.SendCommandAsync(chat2, "/help");
        await _app.SendCommandAsync(chat1, "/daily");

        var allLogs = await _app.Db.GetMessageLogsAsync();
        Assert.Contains(allLogs, m => m.ChatId == chat1);
        Assert.Contains(allLogs, m => m.ChatId == chat2);

        var chat1Logs = await _app.Db.GetMessageLogsAsync(chat1);
        // Incoming /start -> Outgoing welcome -> Incoming /daily -> Outgoing photo + 2 quiz polls
        Assert.Equal(6, chat1Logs.Count);

        Assert.Equal(MessageDirection.Incoming, chat1Logs[0].Direction);
        Assert.Equal("/start", chat1Logs[0].Command);
        Assert.Equal("Text", chat1Logs[0].MessageType);
        Assert.True(chat1Logs[0].IsSuccess);

        Assert.Equal(MessageDirection.Outgoing, chat1Logs[1].Direction);
        Assert.Equal(chat1, chat1Logs[1].ToChatId);
        Assert.Equal("Text", chat1Logs[1].MessageType);
        Assert.Contains("подписаны", chat1Logs[1].Text, StringComparison.OrdinalIgnoreCase);
        Assert.NotNull(chat1Logs[1].TelegramMessageId);
        Assert.True(chat1Logs[1].IsSuccess);

        Assert.Equal(MessageDirection.Incoming, chat1Logs[2].Direction);
        Assert.Equal("/daily", chat1Logs[2].Command);

        Assert.Equal(MessageDirection.Outgoing, chat1Logs[3].Direction);
        Assert.Equal("Photo", chat1Logs[3].MessageType);
        Assert.False(string.IsNullOrWhiteSpace(chat1Logs[3].MediaFileName));
        Assert.True(chat1Logs[3].IsSuccess);

        Assert.Equal(MessageDirection.Outgoing, chat1Logs[4].Direction);
        Assert.Equal("Poll", chat1Logs[4].MessageType);
        Assert.False(string.IsNullOrWhiteSpace(chat1Logs[4].PollId));
        Assert.False(string.IsNullOrWhiteSpace(chat1Logs[4].PollOptionsJson));
        Assert.DoesNotContain("\\u04", chat1Logs[4].PollOptionsJson);
        Assert.True(chat1Logs[4].IsSuccess);

        Assert.Equal(MessageDirection.Outgoing, chat1Logs[5].Direction);
        Assert.Equal("Poll", chat1Logs[5].MessageType);
        Assert.False(string.IsNullOrWhiteSpace(chat1Logs[5].PollId));
        Assert.True(chat1Logs[5].IsSuccess);

        // Answer both polls and verify the outgoing artwork description is logged
        await _app.AnswerPollAsync(chat1, chat1Logs[4].PollId!, 0);
        await _app.AnswerPollAsync(chat1, chat1Logs[5].PollId!, 0);

        var updatedChat1Logs = await _app.Db.GetMessageLogsAsync(chat1);
        Assert.Equal(7, updatedChat1Logs.Count);
        Assert.Equal(MessageDirection.Outgoing, updatedChat1Logs[6].Direction);
        Assert.Equal("Text", updatedChat1Logs[6].MessageType);
        Assert.True(updatedChat1Logs[6].IsSuccess);
        Assert.False(string.IsNullOrWhiteSpace(updatedChat1Logs[6].Text));

        var chat2Logs = await _app.Db.GetMessageLogsAsync(chat2);
        Assert.Equal(2, chat2Logs.Count);
        Assert.Equal("/help", chat2Logs[0].Command);
        Assert.Equal(MessageDirection.Outgoing, chat2Logs[1].Direction);
    }

    [Fact]
    public async Task BlockedUser_LogsFailedOutgoingAttempt()
    {
        var chatId = _app.NewChatId();
        _app.Telegram.SimulateBlockedForChat(chatId);

        await _app.SendCommandAsync(chatId, "/help");

        var logs = await _app.Db.GetMessageLogsAsync(chatId);
        Assert.Equal(2, logs.Count);

        Assert.Equal(MessageDirection.Incoming, logs[0].Direction);
        Assert.True(logs[0].IsSuccess);

        Assert.Equal(MessageDirection.Outgoing, logs[1].Direction);
        Assert.False(logs[1].IsSuccess);
        Assert.False(string.IsNullOrWhiteSpace(logs[1].ErrorMessage));
        Assert.Null(logs[1].TelegramMessageId);
    }

    [Fact]
    public async Task Non403SendError_LogsFailedOutgoingAttempt()
    {
        var chatId = _app.NewChatId();
        _app.Telegram.FailNextCall("sendMessage", HttpStatusCode.InternalServerError);

        await _app.SendCommandAsync(chatId, "/help");

        var logs = await _app.Db.GetMessageLogsAsync(chatId);
        Assert.Equal(2, logs.Count);

        Assert.Equal(MessageDirection.Incoming, logs[0].Direction);
        Assert.True(logs[0].IsSuccess);

        Assert.Equal(MessageDirection.Outgoing, logs[1].Direction);
        Assert.False(logs[1].IsSuccess);
        Assert.False(string.IsNullOrWhiteSpace(logs[1].ErrorMessage));
        Assert.Null(logs[1].TelegramMessageId);
    }
}
