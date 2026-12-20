using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using PictureOfTheDay.Bot.Data.Stores;
using PictureOfTheDay.Bot.Services;
using PictureOfTheDay.Tests.Fakes;

namespace PictureOfTheDay.Tests;

public sealed class SubscriberServiceTests
{
    private readonly InMemorySubscriberStore _store;
    private readonly FakeTimeProvider _timeProvider;
    private readonly SubscriberService _service;

    public SubscriberServiceTests()
    {
        var historyStore = new InMemorySentHistoryStore();
        _store = new InMemorySubscriberStore(historyStore);
        _timeProvider = new FakeTimeProvider(new DateTimeOffset(2026, 12, 2, 10, 0, 0, TimeSpan.Zero));
        _service = new SubscriberService(_store, _timeProvider, NullLogger<SubscriberService>.Instance);
    }

    [Fact]
    public async Task SubscribeAsync_TransitionsCreatedAlreadyActiveReactivated()
    {
        var created = await _service.SubscribeAsync(100, CancellationToken.None);
        Assert.Equal(SubscriptionChangeResult.Created, created);
        Assert.True(await _service.IsActiveAsync(100, CancellationToken.None));

        var alreadyActive = await _service.SubscribeAsync(100, CancellationToken.None);
        Assert.Equal(SubscriptionChangeResult.AlreadyActive, alreadyActive);

        Assert.True(await _service.UnsubscribeAsync(100, CancellationToken.None));
        Assert.False(await _service.IsActiveAsync(100, CancellationToken.None));

        var reactivated = await _service.SubscribeAsync(100, CancellationToken.None);
        Assert.Equal(SubscriptionChangeResult.Reactivated, reactivated);
        Assert.True(await _service.IsActiveAsync(100, CancellationToken.None));
    }

    [Fact]
    public async Task UnsubscribeAsync_UnknownChat_ReturnsFalse()
    {
        Assert.False(await _service.UnsubscribeAsync(999, CancellationToken.None));
    }

    [Fact]
    public async Task DeactivateBlockedAsync_DeactivatesActiveSubscriber()
    {
        await _service.SubscribeAsync(200, CancellationToken.None);

        await _service.DeactivateBlockedAsync(200, CancellationToken.None);

        Assert.False(await _service.IsActiveAsync(200, CancellationToken.None));
    }
}
