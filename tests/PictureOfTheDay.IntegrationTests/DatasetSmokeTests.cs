using PictureOfTheDay.IntegrationTests.Infrastructure;

namespace PictureOfTheDay.IntegrationTests;

public sealed class DatasetSmokeTests : IAsyncLifetime
{
    private readonly BotTestApp _app = BotTestApp.WithRealDataset();

    public Task InitializeAsync() => _app.InitializeAsync();
    public Task DisposeAsync() => _app.DisposeAsync();

    [Fact]
    public async Task DailyCommand_WithRealDataset_DeliversTodayArtwork()
    {
        await _app.SendCommandAsync(9001, "/daily");

        var sent = _app.Telegram.ForChat(9001);
        Assert.Single(sent.Photos);
        Assert.True(sent.Photos[0].ByteLength > 1000);
        Assert.Equal(2, sent.Polls.Count);
    }
}
