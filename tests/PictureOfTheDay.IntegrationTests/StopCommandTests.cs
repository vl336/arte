using PictureOfTheDay.IntegrationTests.Infrastructure;

namespace PictureOfTheDay.IntegrationTests;

[Collection(PostgresCollection.Name)]
public sealed class StopCommandTests(PostgresContainerFixture postgres) : IAsyncLifetime
{
    private readonly BotTestApp _app = new(postgres);

    public Task InitializeAsync() => _app.InitializeAsync();
    public Task DisposeAsync() => _app.DisposeAsync();

    [Fact]
    public async Task StopCommand_WhenSubscribed_DeactivatesSubscriberAndSendsConfirmation()
    {
        var existing = await _app.Given.Subscriber().Active().CreateAsync();

        await _app.SendCommandAsync(existing.ChatId, "/stop");

        var subscriber = await _app.Db.FindSubscriberAsync(existing.ChatId);
        Assert.NotNull(subscriber);
        Assert.False(subscriber.IsActive);
        Assert.Contains("отписались", _app.Telegram.ForChat(existing.ChatId).LastMessageText);
    }

    [Fact]
    public async Task StopCommand_WhenNotSubscribed_SendsConfirmationWithoutError()
    {
        var chatId = _app.NewChatId();

        await _app.SendCommandAsync(chatId, "/stop");

        Assert.Null(await _app.Db.FindSubscriberAsync(chatId));
        Assert.Contains("отписались", _app.Telegram.ForChat(chatId).LastMessageText);
    }
}
