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
        await _app.Given.Subscriber(7001).Active().CreateAsync();

        // Current time is 05:50 UTC, PublishTime is 06:00 UTC.
        await _app.AdvanceTimeAndWaitTickAsync(TimeSpan.FromMinutes(5)); // 05:55 UTC

        var sent = _app.Telegram.ForChat(7001);
        Assert.Empty(sent.Photos);
        Assert.Empty(sent.Polls);
    }

    [Fact]
    public async Task Broadcast_AtPublishTime_DeliversPhotoAndBothQuizzesOnlyToActiveSubscribers()
    {
        await _app.Given.Subscriber(7002).Active().CreateAsync();
        await _app.Given.Subscriber(7003).Inactive().CreateAsync();

        await _app.AdvanceTimeAndWaitTickAsync(TimeSpan.FromMinutes(10)); // 06:00 UTC

        var activeSent = _app.Telegram.ForChat(7002);
        Assert.Single(activeSent.Photos);
        Assert.Equal(2, activeSent.Polls.Count);
        Assert.Equal("Кто написал эту картину?", activeSent.Polls[0].Question);
        Assert.Equal("Как называется эта картина?", activeSent.Polls[1].Question);

        var inactiveSent = _app.Telegram.ForChat(7003);
        Assert.Empty(inactiveSent.Photos);
        Assert.Empty(inactiveSent.Polls);
    }

    [Fact]
    public async Task Broadcast_OneHourLaterSameDay_DoesNotDuplicate()
    {
        await _app.Given.Subscriber(7004).Active().CreateAsync();

        await _app.AdvanceTimeAndWaitTickAsync(TimeSpan.FromMinutes(10)); // 06:00 UTC
        await _app.AdvanceTimeAndWaitTickAsync(TimeSpan.FromHours(1)); // 07:00 UTC

        var sent = _app.Telegram.ForChat(7004);
        Assert.Single(sent.Photos);
        Assert.Equal(2, sent.Polls.Count);
    }

    [Fact]
    public async Task Broadcast_NextDay_DeliversNextArtwork()
    {
        await _app.Given.Subscriber(7005).Active().CreateAsync();

        await _app.AdvanceTimeAndWaitTickAsync(TimeSpan.FromMinutes(10)); // Day 1 06:00 UTC
        await _app.AdvanceTimeAndWaitTickAsync(TimeSpan.FromHours(24)); // Day 2 06:00 UTC

        var sent = _app.Telegram.ForChat(7005);
        Assert.Equal(2, sent.Photos.Count);
        Assert.NotEqual(sent.Photos[0].FileName, sent.Photos[1].FileName);
    }

    [Fact]
    public async Task Broadcast_PartialFailure_ResumesOnlyMissingSteps()
    {
        await _app.Given.Subscriber(7006).Active().CreateAsync();
        _app.Telegram.FailNextCall("sendPoll", HttpStatusCode.InternalServerError);

        await _app.AdvanceTimeAndWaitTickAsync(TimeSpan.FromMinutes(10)); // 06:00 UTC: photo ok, author poll fails
        await _app.AdvanceTimeAndWaitTickAsync(TimeSpan.FromMinutes(5)); // 06:05 UTC: resumes author + title polls

        var sent = _app.Telegram.ForChat(7006);
        Assert.Single(sent.Photos);
        Assert.Equal(2, sent.Polls.Count);
    }
}
