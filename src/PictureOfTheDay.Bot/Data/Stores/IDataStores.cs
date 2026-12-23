using PictureOfTheDay.Bot.Data.Entities;

namespace PictureOfTheDay.Bot.Data.Stores;

public enum SubscriptionChangeResult
{
    Created,
    Reactivated,
    AlreadyActive
}

public interface ISubscriberStore
{
    Task<SubscriptionChangeResult> SubscribeAsync(long chatId, DateTimeOffset subscribedAt, CancellationToken cancellationToken);

    Task<bool> UnsubscribeAsync(long chatId, CancellationToken cancellationToken);

    Task<bool> IsActiveAsync(long chatId, CancellationToken cancellationToken);

    Task<IReadOnlyList<long>> GetPendingChatIdsAsync(
        string artworkId,
        DateOnly publishDate,
        bool requiresPreMessage,
        CancellationToken cancellationToken);
}

public sealed record QuizAnswerSummary(
    int? AuthorSelectedOptionId,
    int? AuthorCorrectOptionId,
    int? TitleSelectedOptionId,
    int? TitleCorrectOptionId);

public sealed record SentHistoryKey(string ArtworkId, long ChatId, DateOnly PublishDate);

public sealed record DeliveryState(
    bool IsPhotoSent,
    bool IsAuthorQuizSent,
    bool IsTitleQuizSent,
    bool HasAnswersOrDescription,
    bool IsPreMessageSent = false);

public interface ISentHistoryStore
{
    Task<DeliveryState> GetDeliveryStateAsync(SentHistoryKey key, CancellationToken cancellationToken);

    Task MarkPreMessageSentAsync(SentHistoryKey key, DateTimeOffset updatedAt, CancellationToken cancellationToken);

    Task MarkPhotoSentAsync(SentHistoryKey key, DateTimeOffset updatedAt, CancellationToken cancellationToken);

    Task ResetQuizStateAsync(SentHistoryKey key, DateTimeOffset updatedAt, CancellationToken cancellationToken);

    Task MarkAuthorQuizSentAsync(
        SentHistoryKey key,
        string pollId,
        int correctOptionId,
        DateTimeOffset updatedAt,
        CancellationToken cancellationToken);

    Task MarkTitleQuizSentAsync(
        SentHistoryKey key,
        string pollId,
        int correctOptionId,
        DateTimeOffset updatedAt,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<QuizAnswerSummary>> GetQuizAnswersByChatAsync(long chatId, CancellationToken cancellationToken);

    Task<bool> TryRecordPollAnswerAsync(
        string pollId,
        int selectedOptionId,
        DateTimeOffset answeredAt,
        CancellationToken cancellationToken);

    Task<SentHistoryKey?> TryClaimCompletedDescriptionAsync(
        string pollId,
        DateTimeOffset claimedAt,
        CancellationToken cancellationToken);

    Task ResetDescriptionSentAsync(SentHistoryKey key, CancellationToken cancellationToken);

    Task<string?> GetArtworkIdByPublishDateAsync(DateOnly publishDate, CancellationToken cancellationToken);

    Task<IReadOnlyDictionary<string, DateOnly>> GetLastSentDatesByArtworkAsync(
        DateOnly upToDate,
        CancellationToken cancellationToken);
}

public interface IMessageLogStore
{
    Task AddAsync(MessageLog entry, CancellationToken cancellationToken);
}
