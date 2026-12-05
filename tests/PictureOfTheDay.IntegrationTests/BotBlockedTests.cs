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
        await _app.Given.Subscriber(8001).Active().CreateAsync();
        _app.Telegram.SimulateBlockedForChat(8001);

        await _app.AdvanceTimeAsync(TimeSpan.FromMinutes(5)); // 06:00 UTC
        await _app.WaitUntilAsync(() =>
        {
            var sub = _app.Db.FindSubscriberAsync(8001).GetAwaiter().GetResult();
            return sub is { IsActive: false };
        });

        var subscriber = await _app.Db.FindSubscriberAsync(8001);
        Assert.NotNull(subscriber);
        Assert.False(subscriber.IsActive);
        Assert.Empty(_app.Telegram.ForChat(8001).Photos);
    }

    [Fact]
    public async Task StartCommand_AfterUserBlockedBot_ReactivatesSubscriber()
    {
        await _app.Given.Subscriber(8002).Active().CreateAsync();
        _app.Telegram.SimulateBlockedForChat(8002);

        await _app.AdvanceTimeAsync(TimeSpan.FromMinutes(5));
        await _app.WaitUntilAsync(() =>
        {
            var sub = _app.Db.FindSubscriberAsync(8002).GetAwaiter().GetResult();
            return sub is { IsActive: false };
        });

        _app.Telegram.UnblockForChat(8002);
        await _app.SendCommandAsync(8002, "/start");

        var subscriber = await _app.Db.FindSubscriberAsync(8002);
        Assert.NotNull(subscriber);
        Assert.True(subscriber.IsActive);
    }
}
