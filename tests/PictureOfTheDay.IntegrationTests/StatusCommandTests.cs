using PictureOfTheDay.IntegrationTests.Infrastructure;

namespace PictureOfTheDay.IntegrationTests;

[Collection(PostgresCollection.Name)]
public sealed class StatusCommandTests(PostgresContainerFixture postgres) : IAsyncLifetime
{
    private readonly BotTestApp _app = new(postgres);

    public Task InitializeAsync() => _app.InitializeAsync();
    public Task DisposeAsync() => _app.DisposeAsync();

    [Fact]
    public async Task StatusCommand_WhenNotSubscribed_ReportsInactive()
    {
        var chatId = _app.NewChatId();

        await _app.SendCommandAsync(chatId, "/status");

        Assert.Contains("Вы не подписаны", _app.Telegram.ForChat(chatId).LastMessageText);
    }

    [Fact]
    public async Task StatusCommand_WhenSubscribed_ReportsActive()
    {
        var subscriber = await _app.Given.Subscriber().Active().CreateAsync();

        await _app.SendCommandAsync(subscriber.ChatId, "/status");

        Assert.Contains("Подписка активна", _app.Telegram.ForChat(subscriber.ChatId).LastMessageText);
    }

    [Fact]
    public async Task StatusCommand_WhenUnsubscribed_ReportsInactive()
    {
        var subscriber = await _app.Given.Subscriber().Inactive().CreateAsync();

        await _app.SendCommandAsync(subscriber.ChatId, "/status");

        Assert.Contains("Вы не подписаны", _app.Telegram.ForChat(subscriber.ChatId).LastMessageText);
    }
}
