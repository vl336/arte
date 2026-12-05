using PictureOfTheDay.IntegrationTests.Infrastructure;

namespace PictureOfTheDay.IntegrationTests;

public sealed class BotBlockedTests : IAsyncLifetime
{
    private readonly BotTestApp _app = new();

    public Task InitializeAsync() => _app.InitializeAsync();
    public Task DisposeAsync() => _app.DisposeAsync();

    [Fact]
    public async Task Broadcast_WhenUserBlockedBot_DeactivatesSubscriber()
    {
        var subscriber = await _app.Given.Subscriber().Active().CreateAsync();
        _app.Telegram.SimulateBlockedForChat(subscriber.ChatId);

        await _app.AdvanceTimeAsync(TimeSpan.FromMinutes(5)); // 06:00 UTC
        await _app.WaitUntilAsync(async () =>
        {
            var sub = await _app.Db.FindSubscriberAsync(subscriber.ChatId);
            return sub is { IsActive: false };
        });

        var updated = await _app.Db.FindSubscriberAsync(subscriber.ChatId);
        Assert.NotNull(updated);
        Assert.False(updated.IsActive);
        Assert.Empty(_app.Telegram.ForChat(subscriber.ChatId).Photos);
    }

    [Fact]
    public async Task StartCommand_AfterUserBlockedBot_ReactivatesSubscriber()
    {
        var subscriber = await _app.Given.Subscriber().Active().CreateAsync();
        _app.Telegram.SimulateBlockedForChat(subscriber.ChatId);

        await _app.AdvanceTimeAsync(TimeSpan.FromMinutes(5));
        await _app.WaitUntilAsync(async () =>
        {
            var sub = await _app.Db.FindSubscriberAsync(subscriber.ChatId);
            return sub is { IsActive: false };
        });

        _app.Telegram.UnblockForChat(subscriber.ChatId);
        await _app.SendCommandAsync(subscriber.ChatId, "/start");

        var updated = await _app.Db.FindSubscriberAsync(subscriber.ChatId);
        Assert.NotNull(updated);
        Assert.True(updated.IsActive);
    }
}
