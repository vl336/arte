using PictureOfTheDay.IntegrationTests.Infrastructure;

namespace PictureOfTheDay.IntegrationTests;

public sealed class StartCommandTests : IAsyncLifetime
{
    private readonly BotTestApp _app = new();

    public Task InitializeAsync() => _app.InitializeAsync();
    public Task DisposeAsync() => _app.DisposeAsync();

    [Fact]
    public async Task StartCommand_CreatesActiveSubscriberAndSendsWelcome()
    {
        await _app.SendCommandAsync(1001, "/start");

        var subscriber = await _app.Db.FindSubscriberAsync(1001);
        Assert.NotNull(subscriber);
        Assert.True(subscriber.IsActive);
        Assert.Contains("Вы подписаны", _app.Telegram.ForChat(1001).LastMessageText);
    }

    [Fact]
    public async Task StartCommand_WhenSubscriberInactive_ReactivatesSubscriber()
    {
        await _app.Given.Subscriber(1002).Inactive().CreateAsync();

        await _app.SendCommandAsync(1002, "/start");

        var subscriber = await _app.Db.FindSubscriberAsync(1002);
        Assert.NotNull(subscriber);
        Assert.True(subscriber.IsActive);
    }

    [Fact]
    public async Task StartCommand_InGroupChat_IsIgnored()
    {
        await _app.SendGroupCommandAsync(-100500, "/start");

        Assert.Null(await _app.Db.FindSubscriberAsync(-100500));
        Assert.Empty(_app.Telegram.ForChat(-100500).Messages);
    }

    [Fact]
    public async Task StartCommand_WithBotMention_CreatesActiveSubscriber()
    {
        await _app.SendCommandAsync(1003, "/start@potd_test_bot");

        var subscriber = await _app.Db.FindSubscriberAsync(1003);
        Assert.NotNull(subscriber);
        Assert.True(subscriber.IsActive);
        Assert.Contains("Вы подписаны", _app.Telegram.ForChat(1003).LastMessageText);
    }
}
