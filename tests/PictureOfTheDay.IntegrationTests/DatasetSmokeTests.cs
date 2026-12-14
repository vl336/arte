using PictureOfTheDay.IntegrationTests.Infrastructure;

namespace PictureOfTheDay.IntegrationTests;

[Collection(PostgresCollection.Name)]
public sealed class DatasetSmokeTests(PostgresContainerFixture postgres) : IAsyncLifetime
{
    private readonly BotTestApp _app = BotTestApp.WithRealDataset(postgres);

    public Task InitializeAsync() => _app.InitializeAsync();
    public Task DisposeAsync() => _app.DisposeAsync();

    [Fact]
    public async Task DailyCommand_WithRealDataset_DeliversTodayArtwork()
    {
        var chatId = _app.NewChatId();

        await _app.SendCommandAsync(chatId, "/daily");

        var sent = _app.Telegram.ForChat(chatId);
        Assert.Single(sent.Photos);
        Assert.True(sent.Photos[0].ByteLength > 1000);
        Assert.Equal(2, sent.Polls.Count);
    }
}
