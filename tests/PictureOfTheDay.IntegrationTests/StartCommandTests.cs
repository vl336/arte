using PictureOfTheDay.IntegrationTests.Infrastructure;

namespace PictureOfTheDay.IntegrationTests;

[Collection(PostgresCollection.Name)]
public sealed class StartCommandTests(PostgresContainerFixture postgres) : IAsyncLifetime
{
    private readonly BotTestApp _app = new(postgres);

    public Task InitializeAsync() => _app.InitializeAsync();
    public Task DisposeAsync() => _app.DisposeAsync();

    [Fact]
    public async Task StartCommand_CreatesActiveSubscriberAndSendsWelcome()
    {
        var chatId = _app.NewChatId();

        await _app.SendCommandAsync(chatId, "/start");

        var subscriber = await _app.Db.FindSubscriberAsync(chatId);
        Assert.NotNull(subscriber);
        Assert.True(subscriber.IsActive);
        Assert.Contains("Вы подписаны", _app.Telegram.ForChat(chatId).LastMessageText);
    }

    [Fact]
    public async Task StartCommand_WhenSubscriberInactive_ReactivatesSubscriber()
    {
        var existing = await _app.Given.Subscriber().Inactive().CreateAsync();

        await _app.SendCommandAsync(existing.ChatId, "/start");

        var subscriber = await _app.Db.FindSubscriberAsync(existing.ChatId);
        Assert.NotNull(subscriber);
        Assert.True(subscriber.IsActive);
    }

    [Fact]
    public async Task StartCommand_InGroupChat_IsIgnored()
    {
        var groupChatId = -_app.NewChatId();

        await _app.SendGroupCommandAsync(groupChatId, "/start");

        Assert.Null(await _app.Db.FindSubscriberAsync(groupChatId));
        Assert.Empty(_app.Telegram.ForChat(groupChatId).Messages);
    }

    [Fact]
    public async Task StartCommand_WithBotMention_CreatesActiveSubscriber()
    {
        var chatId = _app.NewChatId();

        await _app.SendCommandAsync(chatId, "/start@potd_test_bot");

        var subscriber = await _app.Db.FindSubscriberAsync(chatId);
        Assert.NotNull(subscriber);
        Assert.True(subscriber.IsActive);
        Assert.Contains("Вы подписаны", _app.Telegram.ForChat(chatId).LastMessageText);
    }
}
