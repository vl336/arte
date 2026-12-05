using PictureOfTheDay.IntegrationTests.Infrastructure;

namespace PictureOfTheDay.IntegrationTests;

public sealed class HelpCommandTests : IAsyncLifetime
{
    private readonly BotTestApp _app = new();

    public Task InitializeAsync() => _app.InitializeAsync();
    public Task DisposeAsync() => _app.DisposeAsync();

    [Fact]
    public async Task HelpCommand_SendsCommandsList()
    {
        await _app.SendCommandAsync(4001, "/help");

        var text = _app.Telegram.ForChat(4001).LastMessageText;
        Assert.NotNull(text);
        Assert.Contains("/start", text);
        Assert.Contains("/daily", text);
        Assert.Contains("/stats", text);
        Assert.Contains("/status", text);
        Assert.Contains("/stop", text);
    }

    [Fact]
    public async Task UnknownCommand_AndPlainText_AreIgnored()
    {
        await _app.SendCommandAsync(4002, "/unknown");
        await _app.SendCommandAsync(4002, "просто текст");

        Assert.Empty(_app.Telegram.ForChat(4002).Messages);
    }
}
