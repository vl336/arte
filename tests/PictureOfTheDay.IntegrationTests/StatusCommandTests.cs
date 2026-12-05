using PictureOfTheDay.IntegrationTests.Infrastructure;

namespace PictureOfTheDay.IntegrationTests;

public sealed class StatusCommandTests : IAsyncLifetime
{
    private readonly BotTestApp _app = new();

    public Task InitializeAsync() => _app.InitializeAsync();
    public Task DisposeAsync() => _app.DisposeAsync();

    [Fact]
    public async Task StatusCommand_WhenNotSubscribed_ReportsInactive()
    {
        await _app.SendCommandAsync(3001, "/status");

        Assert.Contains("Вы не подписаны", _app.Telegram.ForChat(3001).LastMessageText);
    }

    [Fact]
    public async Task StatusCommand_WhenSubscribed_ReportsActive()
    {
        await _app.Given.Subscriber(3002).Active().CreateAsync();

        await _app.SendCommandAsync(3002, "/status");

        Assert.Contains("Подписка активна", _app.Telegram.ForChat(3002).LastMessageText);
    }

    [Fact]
    public async Task StatusCommand_WhenUnsubscribed_ReportsInactive()
    {
        await _app.Given.Subscriber(3003).Inactive().CreateAsync();

        await _app.SendCommandAsync(3003, "/status");

        Assert.Contains("Вы не подписаны", _app.Telegram.ForChat(3003).LastMessageText);
    }
}
