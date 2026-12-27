using PictureOfTheDay.Bot.Data.Entities;
using PictureOfTheDay.Bot.Data.Stores;

namespace PictureOfTheDay.Tests.Fakes;

internal sealed class InMemorySubscriberStore(InMemorySentHistoryStore sentHistoryStore) : ISubscriberStore
{
    public Dictionary<long, Subscriber> Subscribers { get; } = new();

    public Task<SubscriptionChangeResult> SubscribeAsync(
        long chatId,
        DateTimeOffset subscribedAt,
        CancellationToken cancellationToken)
    {
        if (!Subscribers.TryGetValue(chatId, out var subscriber))
        {
            Subscribers[chatId] = new Subscriber
            {
                ChatId = chatId,
                SubscribedAt = subscribedAt,
                IsActive = true
            };
            return Task.FromResult(SubscriptionChangeResult.Created);
        }

        if (!subscriber.IsActive)
        {
            subscriber.IsActive = true;
            subscriber.SubscribedAt = subscribedAt;
            return Task.FromResult(SubscriptionChangeResult.Reactivated);
        }

        return Task.FromResult(SubscriptionChangeResult.AlreadyActive);
    }

    public Task<bool> UnsubscribeAsync(long chatId, CancellationToken cancellationToken)
    {
        if (!Subscribers.TryGetValue(chatId, out var subscriber) || !subscriber.IsActive)
        {
            return Task.FromResult(false);
        }

        subscriber.IsActive = false;
        return Task.FromResult(true);
    }

    public Task<bool> IsActiveAsync(long chatId, CancellationToken cancellationToken) =>
        Task.FromResult(Subscribers.TryGetValue(chatId, out var subscriber) && subscriber.IsActive);

    public Task<IReadOnlyList<long>> GetPendingChatIdsAsync(
        string artworkId,
        DateOnly publishDate,
        bool requiresPreMessage,
        CancellationToken cancellationToken)
    {
        var chatsWithOtherPhotoSent = sentHistoryStore.Items
            .Where(h => h.PublishDate == publishDate && h.ArtworkId != artworkId && h.IsPhotoSent)
            .Select(h => h.ChatId)
            .ToHashSet();

        var historyByChat = sentHistoryStore.Items
            .Where(h => h.ArtworkId == artworkId && h.PublishDate == publishDate)
            .ToDictionary(h => h.ChatId);

        IReadOnlyList<long> pending = Subscribers.Values
            .Where(s => s.IsActive)
            .Where(s => !chatsWithOtherPhotoSent.Contains(s.ChatId))
            .Where(s =>
                !historyByChat.TryGetValue(s.ChatId, out var h) ||
                (requiresPreMessage && !h.IsPreMessageSent) ||
                !h.IsPhotoSent ||
                !h.IsAuthorQuizSent ||
                !h.IsTitleQuizSent)
            .Select(s => s.ChatId)
            .ToList();

        return Task.FromResult(pending);
    }
}

internal sealed class InMemorySentHistoryStore : ISentHistoryStore
{
    private readonly Dictionary<(string ArtworkId, long ChatId, DateOnly PublishDate), SentHistory> _items = new();

    public IReadOnlyCollection<SentHistory> Items => _items.Values;

    public void AddOrUpdate(SentHistory history) =>
        _items[(history.ArtworkId, history.ChatId, history.PublishDate)] = Clone(history);

    public Task<DeliveryState> GetDeliveryStateAsync(SentHistoryKey key, CancellationToken cancellationToken)
    {
        if (!_items.TryGetValue((key.ArtworkId, key.ChatId, key.PublishDate), out var existing))
        {
            return Task.FromResult(new DeliveryState(false, false, false, false, false));
        }

        return Task.FromResult(new DeliveryState(
            existing.IsPhotoSent,
            existing.IsAuthorQuizSent,
            existing.IsTitleQuizSent,
            existing.AuthorSelectedOptionId is not null ||
            existing.TitleSelectedOptionId is not null ||
            existing.IsDescriptionSent,
            existing.IsPreMessageSent));
    }

    public Task MarkPreMessageSentAsync(SentHistoryKey key, DateTimeOffset updatedAt, CancellationToken cancellationToken)
    {
        var item = GetOrAdd(key, updatedAt);
        item.IsPreMessageSent = true;
        item.UpdatedAt = updatedAt;
        return Task.CompletedTask;
    }

    public Task MarkPhotoSentAsync(SentHistoryKey key, DateTimeOffset updatedAt, CancellationToken cancellationToken)
    {
        var item = GetOrAdd(key, updatedAt);
        item.IsPhotoSent = true;
        item.UpdatedAt = updatedAt;
        return Task.CompletedTask;
    }

    public Task ResetQuizStateAsync(SentHistoryKey key, DateTimeOffset updatedAt, CancellationToken cancellationToken)
    {
        if (_items.TryGetValue((key.ArtworkId, key.ChatId, key.PublishDate), out var item))
        {
            item.AuthorSelectedOptionId = null;
            item.AuthorAnsweredAt = null;
            item.TitleSelectedOptionId = null;
            item.TitleAnsweredAt = null;
            item.IsDescriptionSent = false;
            item.UpdatedAt = updatedAt;
        }

        return Task.CompletedTask;
    }

    public Task MarkAuthorQuizSentAsync(
        SentHistoryKey key,
        string pollId,
        int correctOptionId,
        DateTimeOffset updatedAt,
        CancellationToken cancellationToken)
    {
        var item = GetOrAdd(key, updatedAt);
        item.IsAuthorQuizSent = true;
        item.AuthorPollId = pollId;
        item.AuthorCorrectOptionId = correctOptionId;
        item.AuthorSelectedOptionId = null;
        item.AuthorAnsweredAt = null;
        item.IsDescriptionSent = false;
        item.UpdatedAt = updatedAt;
        return Task.CompletedTask;
    }

    public Task MarkTitleQuizSentAsync(
        SentHistoryKey key,
        string pollId,
        int correctOptionId,
        DateTimeOffset updatedAt,
        CancellationToken cancellationToken)
    {
        var item = GetOrAdd(key, updatedAt);
        item.IsTitleQuizSent = true;
        item.TitlePollId = pollId;
        item.TitleCorrectOptionId = correctOptionId;
        item.TitleSelectedOptionId = null;
        item.TitleAnsweredAt = null;
        item.IsDescriptionSent = false;
        item.UpdatedAt = updatedAt;
        return Task.CompletedTask;
    }

    private SentHistory GetOrAdd(SentHistoryKey key, DateTimeOffset updatedAt)
    {
        if (!_items.TryGetValue((key.ArtworkId, key.ChatId, key.PublishDate), out var item))
        {
            item = new SentHistory
            {
                ArtworkId = key.ArtworkId,
                ChatId = key.ChatId,
                PublishDate = key.PublishDate,
                UpdatedAt = updatedAt
            };
            _items[(key.ArtworkId, key.ChatId, key.PublishDate)] = item;
        }

        return item;
    }

    public Task<IReadOnlyList<QuizAnswerSummary>> GetQuizAnswersByChatAsync(
        long chatId,
        CancellationToken cancellationToken)
    {
        IReadOnlyList<QuizAnswerSummary> result = _items.Values
            .Where(h => h.ChatId == chatId)
            .Select(h => new QuizAnswerSummary(
                h.AuthorSelectedOptionId,
                h.AuthorCorrectOptionId,
                h.TitleSelectedOptionId,
                h.TitleCorrectOptionId))
            .ToList();

        return Task.FromResult(result);
    }

    public Task<bool> TryRecordPollAnswerAsync(
        string pollId,
        int selectedOptionId,
        DateTimeOffset answeredAt,
        CancellationToken cancellationToken)
    {
        var updated = false;

        foreach (var h in _items.Values.Where(h => h.AuthorPollId == pollId && h.AuthorSelectedOptionId is null))
        {
            h.AuthorSelectedOptionId = selectedOptionId;
            h.AuthorAnsweredAt = answeredAt;
            h.UpdatedAt = answeredAt;
            updated = true;
        }

        if (updated)
        {
            return Task.FromResult(true);
        }

        foreach (var h in _items.Values.Where(h => h.TitlePollId == pollId && h.TitleSelectedOptionId is null))
        {
            h.TitleSelectedOptionId = selectedOptionId;
            h.TitleAnsweredAt = answeredAt;
            h.UpdatedAt = answeredAt;
            updated = true;
        }

        return Task.FromResult(updated);
    }

    public Task<SentHistoryKey?> TryClaimCompletedDescriptionAsync(
        string pollId,
        DateTimeOffset claimedAt,
        CancellationToken cancellationToken)
    {
        var target = _items.Values
            .Where(h =>
                (h.AuthorPollId == pollId || h.TitlePollId == pollId) &&
                h.AuthorSelectedOptionId is not null &&
                h.TitleSelectedOptionId is not null &&
                !h.IsDescriptionSent)
            .OrderByDescending(h => h.PublishDate)
            .FirstOrDefault();

        if (target is null)
        {
            return Task.FromResult<SentHistoryKey?>(null);
        }

        target.IsDescriptionSent = true;
        target.UpdatedAt = claimedAt;
        return Task.FromResult<SentHistoryKey?>(new SentHistoryKey(target.ArtworkId, target.ChatId, target.PublishDate));
    }

    public Task ResetDescriptionSentAsync(SentHistoryKey key, CancellationToken cancellationToken)
    {
        if (_items.TryGetValue((key.ArtworkId, key.ChatId, key.PublishDate), out var target))
        {
            target.IsDescriptionSent = false;
        }

        return Task.CompletedTask;
    }

    public Task<string?> GetArtworkIdByPublishDateAsync(DateOnly publishDate, CancellationToken cancellationToken)
    {
        var artworkId = _items.Values
            .Where(h => h.PublishDate == publishDate)
            .OrderByDescending(h => h.IsPhotoSent)
            .ThenByDescending(h => h.UpdatedAt)
            .ThenBy(h => h.ArtworkId, StringComparer.Ordinal)
            .Select(h => h.ArtworkId)
            .FirstOrDefault();

        return Task.FromResult(artworkId);
    }

    public Task<IReadOnlyDictionary<string, DateOnly>> GetLastSentDatesByArtworkAsync(
        DateOnly upToDate,
        CancellationToken cancellationToken)
    {
        IReadOnlyDictionary<string, DateOnly> result = _items.Values
            .Where(h => h.IsPhotoSent && h.PublishDate <= upToDate)
            .GroupBy(h => h.ArtworkId)
            .ToDictionary(g => g.Key, g => g.Max(x => x.PublishDate), StringComparer.Ordinal);

        return Task.FromResult(result);
    }

    private static SentHistory Clone(SentHistory source) => new()
    {
        ArtworkId = source.ArtworkId,
        ChatId = source.ChatId,
        PublishDate = source.PublishDate,
        IsPreMessageSent = source.IsPreMessageSent,
        IsPhotoSent = source.IsPhotoSent,
        IsAuthorQuizSent = source.IsAuthorQuizSent,
        IsTitleQuizSent = source.IsTitleQuizSent,
        AuthorPollId = source.AuthorPollId,
        TitlePollId = source.TitlePollId,
        AuthorCorrectOptionId = source.AuthorCorrectOptionId,
        AuthorSelectedOptionId = source.AuthorSelectedOptionId,
        AuthorAnsweredAt = source.AuthorAnsweredAt,
        TitleCorrectOptionId = source.TitleCorrectOptionId,
        TitleSelectedOptionId = source.TitleSelectedOptionId,
        TitleAnsweredAt = source.TitleAnsweredAt,
        IsDescriptionSent = source.IsDescriptionSent,
        UpdatedAt = source.UpdatedAt
    };
}

internal sealed class InMemoryMessageLogStore : IMessageLogStore
{
    public List<MessageLog> Logs { get; } = [];
    public Exception? ExceptionToThrow { get; set; }

    public Task AddAsync(MessageLog entry, CancellationToken cancellationToken)
    {
        if (ExceptionToThrow is not null)
        {
            throw ExceptionToThrow;
        }

        Logs.Add(entry);
        return Task.CompletedTask;
    }
}
