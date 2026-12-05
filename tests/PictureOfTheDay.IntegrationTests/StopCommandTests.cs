using PictureOfTheDay.IntegrationTests.Infrastructure;

namespace PictureOfTheDay.IntegrationTests;

public sealed class StopCommandTests : IAsyncLifetime
{
    private readonly BotTestApp _app = new();

    public Task InitializeAsync() => _app.InitializeAsync();
    public Task DisposeAsync() => _app.DisposeAsync();

    [Fact]
    public async Task StopCommand_WhenSubscribed_DeactivatesSubscriberAndSendsConfirmation()
    {
        await _app.Given.Subscriber(2001).Active().CreateAsync();

        await _app.SendCommandAsync(2001, "/stop");

        var subscriber = await _app.Db.FindSubscriberAsync(2001);
        Assert.NotNull(subscriber);
        Assert.False(subscriber.IsActive);
        Assert.Contains("отписались", _app.Telegram.ForChat(2001).LastMessageText);
    }

    [Fact]
    public async Task StopCommand_WhenNotSubscribed_SendsConfirmationWithoutError()
    {
        await _app.SendCommandAsync(2002, "/stop");

        Assert.Null(await _app.Db.FindSubscriberAsync(2002));
        Assert.Contains("отписались", _app.Telegram.ForChat(2002).LastMessageText);
    }
}
