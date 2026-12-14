using PictureOfTheDay.IntegrationTests.Infrastructure;

namespace PictureOfTheDay.IntegrationTests;

[Collection(PostgresCollection.Name)]
public sealed class BotBlockedTests(PostgresContainerFixture postgres) : IAsyncLifetime
{
    private readonly BotTestApp _app = new(postgres);

    public Task InitializeAsync() => _app.InitializeAsync();
    public Task DisposeAsync() => _app.DisposeAsync();

    [Fact]
    public async Task Broadcast_WhenUserBlockedBot_DeactivatesSubscriber()
    {
        var subscriber = await _app.Given.Subscriber().Active().CreateAsync();
        _app.Telegram.SimulateBlockedForChat(subscriber.ChatId);

        await _app.AdvanceToPublishTimeAsync();
        var updated = await _app.WaitUntilAsync(
            () => _app.Db.FindSubscriberAsync(subscriber.ChatId),
            sub => sub is { IsActive: false });

        Assert.False(updated.IsActive);
        Assert.Empty(_app.Telegram.ForChat(subscriber.ChatId).Photos);
    }

    [Fact]
    public async Task StartCommand_AfterUserBlockedBot_ReactivatesSubscriber()
    {
        var subscriber = await _app.Given.Subscriber().Active().CreateAsync();
        _app.Telegram.SimulateBlockedForChat(subscriber.ChatId);

        await _app.AdvanceToPublishTimeAsync();
        await _app.WaitUntilAsync(
            () => _app.Db.FindSubscriberAsync(subscriber.ChatId),
            sub => sub is { IsActive: false });

        _app.Telegram.UnblockForChat(subscriber.ChatId);
        await _app.SendCommandAsync(subscriber.ChatId, "/start");

        var updated = await _app.Db.FindSubscriberAsync(subscriber.ChatId);
        Assert.NotNull(updated);
        Assert.True(updated.IsActive);
    }
}
