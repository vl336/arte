using System.Collections;
using System.Reflection;
using Microsoft.Extensions.Time.Testing;
using PictureOfTheDay.Bot.Data.Entities;
using PictureOfTheDay.Bot.Data.Stores;
using PictureOfTheDay.Bot.Services;
using PictureOfTheDay.Core.Content;
using PictureOfTheDay.Core.Models;
using PictureOfTheDay.Tests.Fakes;
using Telegram.Bot.Types.Enums;

namespace PictureOfTheDay.Tests;

public sealed class ArtworkDeliveryServiceTests
{
    private static readonly DateOnly TestDate = new(2026, 12, 2);

    [Fact]
    public async Task DeliverAsync_ConcurrentCallsForSameChat_SerializeAndCleanUpLock()
    {
        var store = new InMemorySentHistoryStore();
        var catalog = new FakeCatalog();
        var sender = new TrackingSender();
        var service = new ArtworkDeliveryService(store, catalog, sender, new FakeTimeProvider());
        var plan = CreatePlan("1");

        var first = service.DeliverAsync(100, plan, forceResend: true, CancellationToken.None);
        await sender.FirstPhotoEntered.Task;

        var second = service.DeliverAsync(100, plan, forceResend: true, CancellationToken.None);
        await Task.Delay(50);

        Assert.Equal(1, sender.MaxConcurrent);
        sender.ReleaseFirstPhoto.TrySetResult();

        await Task.WhenAll(first, second);

        Assert.Equal(1, sender.MaxConcurrent);
        Assert.Equal(2, sender.PhotoCount);
        Assert.Empty(GetChatLocks(service));
    }

    [Fact]
    public async Task DeliverAsync_PreCancelledToken_ThrowsAndCleansUpLock()
    {
        var store = new InMemorySentHistoryStore();
        var catalog = new FakeCatalog();
        var sender = new TrackingSender();
        var service = new ArtworkDeliveryService(store, catalog, sender, new FakeTimeProvider());
        var plan = CreatePlan("1");

        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            service.DeliverAsync(200, plan, forceResend: false, cts.Token));

        Assert.Equal(0, sender.PhotoCount);
        Assert.Empty(GetChatLocks(service));
    }

    private static ICollection GetChatLocks(ArtworkDeliveryService service)
    {
        var field = typeof(ArtworkDeliveryService).GetField(
            "_chatLocks",
            BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(field);
        return Assert.IsAssignableFrom<ICollection>(field!.GetValue(service));
    }

    private static DailyArtworkPlan CreatePlan(string id) => new(
        TestDate,
        new Artwork
        {
            Id = id,
            ImageFile = $"{id}.jpg",
            AuthorQuiz = new QuizQuestion { Question = "a?", Options = ["A", "B"], CorrectOptionId = 0 },
            TitleQuiz = new QuizQuestion { Question = "t?", Options = ["X", "Y"], CorrectOptionId = 1 }
        },
        PreMessageText: null);

    private sealed class FakeCatalog : IContentCatalog
    {
        public IReadOnlyList<DatasetItem> Items => [];
        public IReadOnlyDictionary<string, IReadOnlyDictionary<int, DatasetItem>> ItemsByDataset =>
            new Dictionary<string, IReadOnlyDictionary<int, DatasetItem>>();
        public IReadOnlyList<ThematicPeriodDataset> ThematicPeriods => [];
        public Artwork? GetByDate(DateOnly date) => null;
        public DatasetItem? GetItemById(string artworkId) => null;
        public DatasetItem? GetItemByRef(PictureReference reference) => null;
        public Artwork BuildArtwork(DatasetItem item, DateOnly date) => throw new NotSupportedException();
        public string GetImagePath(Artwork artwork) => artwork.ImageFile;
    }

    private sealed class TrackingSender : ITelegramSender
    {
        private int _current;
        private int _max;
        private int _photoCount;

        public TaskCompletionSource FirstPhotoEntered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource ReleaseFirstPhoto { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int MaxConcurrent => Volatile.Read(ref _max);
        public int PhotoCount => Volatile.Read(ref _photoCount);

        public async Task SendPhotoAsync(long chatId, string imagePath, CancellationToken cancellationToken)
        {
            var concurrent = Interlocked.Increment(ref _current);
            UpdateMax(concurrent);
            try
            {
                if (Interlocked.Increment(ref _photoCount) == 1)
                {
                    FirstPhotoEntered.TrySetResult();
                    await ReleaseFirstPhoto.Task.WaitAsync(cancellationToken);
                }
            }
            finally
            {
                Interlocked.Decrement(ref _current);
            }
        }

        public Task<string> SendQuizPollAsync(long chatId, QuizQuestion quiz, CancellationToken cancellationToken) =>
            Task.FromResult(Guid.NewGuid().ToString("N"));

        public Task SendTextAsync(long chatId, string text, CancellationToken cancellationToken, ParseMode parseMode = ParseMode.None) =>
            Task.CompletedTask;

        private void UpdateMax(int value)
        {
            while (true)
            {
                var currentMax = Volatile.Read(ref _max);
                if (value <= currentMax || Interlocked.CompareExchange(ref _max, value, currentMax) == currentMax)
                {
                    return;
                }
            }
        }
    }
}
