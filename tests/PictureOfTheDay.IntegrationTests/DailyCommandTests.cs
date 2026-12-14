using PictureOfTheDay.IntegrationTests.Infrastructure;

namespace PictureOfTheDay.IntegrationTests;

[Collection(PostgresCollection.Name)]
public sealed class DailyCommandTests(PostgresContainerFixture postgres) : IAsyncLifetime
{
    private readonly BotTestApp _app = new(postgres);

    public Task InitializeAsync() => _app.InitializeAsync();
    public Task DisposeAsync() => _app.DisposeAsync();

    [Fact]
    public async Task DailyCommand_SendsPhotoAndTwoQuizzes()
    {
        var chatId = _app.NewChatId();

        await _app.SendCommandAsync(chatId, "/daily");

        var sent = _app.Telegram.ForChat(chatId);
        Assert.Single(sent.Photos);
        Assert.True(sent.Photos[0].ByteLength > 0);
        Assert.Equal(2, sent.Polls.Count);
        Assert.Equal("Кто написал эту картину?", sent.Polls[0].Question);
        Assert.Equal("Как называется эта картина?", sent.Polls[1].Question);
    }

    [Fact]
    public async Task DailyCommand_WithinCooldown_ReturnsWaitMessageWithoutResending()
    {
        var chatId = _app.NewChatId();
        await _app.SendCommandAsync(chatId, "/daily");
        _app.AdvanceTime(TimeSpan.FromSeconds(5));

        await _app.SendCommandAsync(chatId, "/daily");

        var sent = _app.Telegram.ForChat(chatId);
        Assert.Single(sent.Photos);
        Assert.Equal(2, sent.Polls.Count);
        Assert.Contains("подождите", sent.LastMessageText);
    }

    [Fact]
    public async Task DailyCommand_AfterCooldown_ResendsArtwork()
    {
        var chatId = _app.NewChatId();
        await _app.SendCommandAsync(chatId, "/daily");
        _app.AdvanceTime(TimeSpan.FromSeconds(11));

        await _app.SendCommandAsync(chatId, "/daily");

        var sent = _app.Telegram.ForChat(chatId);
        Assert.Equal(2, sent.Photos.Count);
        Assert.Equal(4, sent.Polls.Count);
    }

    [Fact]
    public async Task DailyCommand_ForUnsubscribedUser_StillDeliversWithoutSubscribing()
    {
        var chatId = _app.NewChatId();

        await _app.SendCommandAsync(chatId, "/daily");

        var sent = _app.Telegram.ForChat(chatId);
        Assert.Single(sent.Photos);
        Assert.Equal(2, sent.Polls.Count);
        Assert.Null(await _app.Db.FindSubscriberAsync(chatId));
    }
}
