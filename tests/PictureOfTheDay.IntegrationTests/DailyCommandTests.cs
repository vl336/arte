using PictureOfTheDay.IntegrationTests.Infrastructure;

namespace PictureOfTheDay.IntegrationTests;

public sealed class DailyCommandTests : IAsyncLifetime
{
    private readonly BotTestApp _app = new();

    public Task InitializeAsync() => _app.InitializeAsync();
    public Task DisposeAsync() => _app.DisposeAsync();

    [Fact]
    public async Task DailyCommand_SendsPhotoAndTwoQuizzes()
    {
        await _app.SendCommandAsync(5001, "/daily");

        var sent = _app.Telegram.ForChat(5001);
        Assert.Single(sent.Photos);
        Assert.True(sent.Photos[0].ByteLength > 0);
        Assert.Equal(2, sent.Polls.Count);
        Assert.Equal("Кто написал эту картину?", sent.Polls[0].Question);
        Assert.Equal("Как называется эта картина?", sent.Polls[1].Question);
    }

    [Fact]
    public async Task DailyCommand_WithinCooldown_ReturnsWaitMessageWithoutResending()
    {
        await _app.SendCommandAsync(5002, "/daily");
        await _app.AdvanceTimeAsync(TimeSpan.FromSeconds(5));

        await _app.SendCommandAsync(5002, "/daily");

        var sent = _app.Telegram.ForChat(5002);
        Assert.Single(sent.Photos);
        Assert.Equal(2, sent.Polls.Count);
        Assert.Contains("подождите", sent.LastMessageText);
    }

    [Fact]
    public async Task DailyCommand_AfterCooldown_ResendsArtwork()
    {
        await _app.SendCommandAsync(5003, "/daily");
        await _app.AdvanceTimeAsync(TimeSpan.FromSeconds(11));

        await _app.SendCommandAsync(5003, "/daily");

        var sent = _app.Telegram.ForChat(5003);
        Assert.Equal(2, sent.Photos.Count);
        Assert.Equal(4, sent.Polls.Count);
    }

    [Fact]
    public async Task DailyCommand_ForUnsubscribedUser_StillDeliversWithoutSubscribing()
    {
        await _app.SendCommandAsync(5004, "/daily");

        var sent = _app.Telegram.ForChat(5004);
        Assert.Single(sent.Photos);
        Assert.Equal(2, sent.Polls.Count);
        Assert.Null(await _app.Db.FindSubscriberAsync(5004));
    }
}
