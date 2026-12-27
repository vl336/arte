using System.Net;
using PictureOfTheDay.IntegrationTests.Infrastructure;

namespace PictureOfTheDay.IntegrationTests;

[Collection(PostgresCollection.Name)]
public sealed class DailyBroadcastTests(PostgresContainerFixture postgres) : IAsyncLifetime
{
    private readonly BotTestApp _app = new(postgres);

    public Task InitializeAsync() => _app.InitializeAsync();
    public Task DisposeAsync() => _app.DisposeAsync();

    [Fact]
    public async Task Broadcast_BeforePublishTime_DoesNotSendAnything()
    {
        await using var app = BotTestApp.WithPublishTime(postgres, "06:10");
        await app.InitializeAsync();
        var subscriber = await app.Given.Subscriber().Active().CreateAsync();

        // Advances from 05:55 UTC to 06:00 UTC so a real scheduler tick runs before 06:10 UTC.
        await app.AdvanceToNextBroadcastTickAsync();

        var sent = app.Telegram.ForChat(subscriber.ChatId);
        Assert.Empty(sent.Photos);
        Assert.Empty(sent.Polls);
    }

    [Fact]
    public async Task Broadcast_AtPublishTime_DeliversPhotoAndBothQuizzesOnlyToActiveSubscribers()
    {
        var activeSubscriber = await _app.Given.Subscriber().Active().CreateAsync();
        var inactiveSubscriber = await _app.Given.Subscriber().Inactive().CreateAsync();

        await _app.AdvanceToPublishTimeAsync();
        await _app.WaitUntilAsync(() => _app.Telegram.ForChat(activeSubscriber.ChatId).Polls.Count == 2);

        var activeSent = _app.Telegram.ForChat(activeSubscriber.ChatId);
        Assert.Single(activeSent.Photos);
        Assert.Equal(2, activeSent.Polls.Count);
        Assert.Equal("Кто написал эту картину?", activeSent.Polls[0].Question);
        Assert.Equal("Как называется эта картина?", activeSent.Polls[1].Question);

        var inactiveSent = _app.Telegram.ForChat(inactiveSubscriber.ChatId);
        Assert.Empty(inactiveSent.Photos);
        Assert.Empty(inactiveSent.Polls);
    }

    [Fact]
    public async Task Broadcast_OneHourLaterSameDay_DoesNotDuplicate()
    {
        var subscriber = await _app.Given.Subscriber().Active().CreateAsync();

        await _app.AdvanceToPublishTimeAsync();
        await _app.WaitUntilAsync(() => _app.Telegram.ForChat(subscriber.ChatId).Polls.Count == 2);

        await _app.AdvanceTimeAsync(TimeSpan.FromHours(1));

        var sent = _app.Telegram.ForChat(subscriber.ChatId);
        Assert.Single(sent.Photos);
        Assert.Equal(2, sent.Polls.Count);
    }

    [Fact]
    public async Task Broadcast_NextDay_DeliversNextArtwork()
    {
        var subscriber = await _app.Given.Subscriber().Active().CreateAsync();

        await _app.AdvanceToPublishTimeAsync();
        await _app.WaitUntilAsync(() => _app.Telegram.ForChat(subscriber.ChatId).Polls.Count == 2);

        await _app.AdvanceTimeAsync(TimeSpan.FromHours(24));
        await _app.WaitUntilAsync(() => _app.Telegram.ForChat(subscriber.ChatId).Polls.Count == 4);

        var sent = _app.Telegram.ForChat(subscriber.ChatId);
        Assert.Equal(2, sent.Photos.Count);
        Assert.NotEqual(sent.Photos[0].FileName, sent.Photos[1].FileName);
    }

    [Fact]
    public async Task Broadcast_PartialFailure_ResumesOnlyMissingSteps()
    {
        var subscriber = await _app.Given.Subscriber().Active().CreateAsync();
        _app.Telegram.FailNextCall("sendPoll", HttpStatusCode.InternalServerError);

        await _app.AdvanceToPublishTimeAsync();
        await _app.WaitUntilAsync(() => _app.Telegram.FailedCallsCount == 1);
        var history = await _app.Db.FindSentHistoryAsync(subscriber.ChatId, _app.Today);
        Assert.NotNull(history);
        Assert.True(history.IsPhotoSent);
        Assert.False(history.IsAuthorQuizSent);

        await _app.AdvanceToNextBroadcastTickAsync();
        await _app.WaitUntilAsync(() => _app.Telegram.ForChat(subscriber.ChatId).Polls.Count == 2);

        var sent = _app.Telegram.ForChat(subscriber.ChatId);
        Assert.Single(sent.Photos);
        Assert.Equal(2, sent.Polls.Count);
    }

    [Fact]
    public async Task Broadcast_WhenOtherArtworkPhotoAlreadySentSameDay_SkipsSubscriber()
    {
        var alreadySentSubscriber = await _app.Given.Subscriber().Active().CreateAsync();
        var freshSubscriber = await _app.Given.Subscriber().Active().CreateAsync();

        // Seed a non-existent ArtworkId with IsPhotoSent=true so DailyArtworkSelector
        // falls back to picking a different valid painting from the catalog.
        await _app.Given
            .SentHistory(alreadySentSubscriber.ChatId, _app.Today, "deleted-art")
            .WithPhotoSent(true)
            .CreateAsync();

        await _app.AdvanceToPublishTimeAsync();
        await _app.WaitUntilAsync(() => _app.Telegram.ForChat(freshSubscriber.ChatId).Polls.Count == 2);
        await _app.AdvanceToNextBroadcastTickAsync();

        var alreadySent = _app.Telegram.ForChat(alreadySentSubscriber.ChatId);
        Assert.Empty(alreadySent.Photos);
        Assert.Empty(alreadySent.Polls);

        var freshSent = _app.Telegram.ForChat(freshSubscriber.ChatId);
        Assert.Single(freshSent.Photos);
        Assert.Equal(2, freshSent.Polls.Count);
    }
}
