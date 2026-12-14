using PictureOfTheDay.IntegrationTests.Infrastructure;

namespace PictureOfTheDay.IntegrationTests;

[Collection(PostgresCollection.Name)]
public sealed class HelpCommandTests(PostgresContainerFixture postgres) : IAsyncLifetime
{
    private readonly BotTestApp _app = new(postgres);

    public Task InitializeAsync() => _app.InitializeAsync();
    public Task DisposeAsync() => _app.DisposeAsync();

    [Fact]
    public async Task HelpCommand_SendsCommandsList()
    {
        var chatId = _app.NewChatId();

        await _app.SendCommandAsync(chatId, "/help");

        var text = _app.Telegram.ForChat(chatId).LastMessageText;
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
        var chatId = _app.NewChatId();

        await _app.SendCommandAsync(chatId, "/unknown");
        await _app.SendCommandAsync(chatId, "просто текст");

        Assert.Empty(_app.Telegram.ForChat(chatId).Messages);
    }
}
