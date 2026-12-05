using System.Net;
using PictureOfTheDay.IntegrationTests.Infrastructure;

namespace PictureOfTheDay.IntegrationTests;

public sealed class DailyBroadcastTests : IAsyncLifetime
{
    private readonly BotTestApp _app = new();

    public Task InitializeAsync() => _app.InitializeAsync();
    public Task DisposeAsync() => _app.DisposeAsync();

    [Fact]
    public async Task Broadcast_BeforePublishTime_DoesNotSendAnything()
    {
        var subscriber = await _app.Given.Subscriber().Active().CreateAsync();

        // App starts at 05:55 UTC while PublishTime is 06:00 UTC; +2 min keeps it before PublishTime.
        await _app.AdvanceTimeAsync(TimeSpan.FromMinutes(2));

        var sent = _app.Telegram.ForChat(subscriber.ChatId);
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
        await _app.WaitUntilAsync(
            () => _app.Db.FindSentHistoryAsync(subscriber.ChatId, _app.Today),
            history => history is { IsPhotoSent: true, IsAuthorQuizSent: false });

        await _app.AdvanceToNextBroadcastTickAsync();
        await _app.WaitUntilAsync(() => _app.Telegram.ForChat(subscriber.ChatId).Polls.Count == 2);

        var sent = _app.Telegram.ForChat(subscriber.ChatId);
        Assert.Single(sent.Photos);
        Assert.Equal(2, sent.Polls.Count);
    }
}
