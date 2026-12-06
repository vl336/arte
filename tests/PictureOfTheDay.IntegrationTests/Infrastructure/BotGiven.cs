using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PictureOfTheDay.Bot.Data;
using PictureOfTheDay.Bot.Data.Entities;

namespace PictureOfTheDay.IntegrationTests.Infrastructure;

public sealed class BotGiven(IServiceScopeFactory scopeFactory, TimeProvider timeProvider, Func<long> nextChatId)
{
    public SubscriberBuilder Subscriber(long? chatId = null) =>
        new(scopeFactory, timeProvider, chatId ?? nextChatId());

    public SentHistoryBuilder SentHistory(long chatId, DateOnly publishDate, string artworkId = "1") =>
        new(scopeFactory, timeProvider, chatId, publishDate, artworkId);
}

public sealed class SubscriberBuilder(
    IServiceScopeFactory scopeFactory,
    TimeProvider timeProvider,
    long chatId)
{
    private bool _isActive = true;
    private DateTimeOffset? _subscribedAt;

    public SubscriberBuilder Active()
    {
        _isActive = true;
        return this;
    }

    public SubscriberBuilder Inactive()
    {
        _isActive = false;
        return this;
    }

    public SubscriberBuilder SubscribedAt(DateTimeOffset subscribedAt)
    {
        _subscribedAt = subscribedAt;
        return this;
    }

    public async Task<Subscriber> CreateAsync(CancellationToken cancellationToken = default)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var subscriber = new Subscriber
        {
            ChatId = chatId,
            IsActive = _isActive,
            SubscribedAt = _subscribedAt ?? timeProvider.GetUtcNow()
        };
        db.Subscribers.Add(subscriber);
        await db.SaveChangesAsync(cancellationToken);
        return subscriber;
    }
}

public sealed class SentHistoryBuilder(
    IServiceScopeFactory scopeFactory,
    TimeProvider timeProvider,
    long chatId,
    DateOnly publishDate,
    string artworkId)
{
    private bool _isPhotoSent = true;
    private bool _isAuthorQuizSent;
    private string? _authorPollId;
    private int? _authorCorrectOptionId;
    private int? _authorSelectedOptionId;
    private bool _isTitleQuizSent;
    private string? _titlePollId;
    private int? _titleCorrectOptionId;
    private int? _titleSelectedOptionId;

    public SentHistoryBuilder WithPhotoSent(bool sent = true)
    {
        _isPhotoSent = sent;
        return this;
    }

    public SentHistoryBuilder WithAuthorQuiz(string pollId, int correctOptionId = 0, int? selectedOptionId = null)
    {
        _isAuthorQuizSent = true;
        _authorPollId = pollId;
        _authorCorrectOptionId = correctOptionId;
        _authorSelectedOptionId = selectedOptionId;
        return this;
    }

    public SentHistoryBuilder WithTitleQuiz(string pollId, int correctOptionId = 0, int? selectedOptionId = null)
    {
        _isTitleQuizSent = true;
        _titlePollId = pollId;
        _titleCorrectOptionId = correctOptionId;
        _titleSelectedOptionId = selectedOptionId;
        return this;
    }

    public async Task CreateAsync(CancellationToken cancellationToken = default)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var now = timeProvider.GetUtcNow();

        db.SentHistory.Add(new SentHistory
        {
            ArtworkId = artworkId,
            ChatId = chatId,
            PublishDate = publishDate,
            IsPhotoSent = _isPhotoSent,
            IsAuthorQuizSent = _isAuthorQuizSent,
            AuthorPollId = _authorPollId,
            AuthorCorrectOptionId = _authorCorrectOptionId,
            AuthorSelectedOptionId = _authorSelectedOptionId,
            AuthorAnsweredAt = _authorSelectedOptionId.HasValue ? now : null,
            IsTitleQuizSent = _isTitleQuizSent,
            TitlePollId = _titlePollId,
            TitleCorrectOptionId = _titleCorrectOptionId,
            TitleSelectedOptionId = _titleSelectedOptionId,
            TitleAnsweredAt = _titleSelectedOptionId.HasValue ? now : null,
            UpdatedAt = now
        });
        await db.SaveChangesAsync(cancellationToken);
    }
}

public sealed class BotDbState(IServiceScopeFactory scopeFactory)
{
    public async Task<Subscriber?> FindSubscriberAsync(long chatId, CancellationToken cancellationToken = default)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return await db.Subscribers.AsNoTracking().FirstOrDefaultAsync(s => s.ChatId == chatId, cancellationToken);
    }

    public async Task<SentHistory?> FindSentHistoryAsync(long chatId, DateOnly publishDate, CancellationToken cancellationToken = default)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return await db.SentHistory.AsNoTracking()
            .FirstOrDefaultAsync(h => h.ChatId == chatId && h.PublishDate == publishDate, cancellationToken);
    }

    public async Task<List<MessageLog>> GetMessageLogsAsync(long? chatId = null, CancellationToken cancellationToken = default)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var query = db.MessageLogs.AsNoTracking();
        if (chatId is not null)
        {
            query = query.Where(m => m.ChatId == chatId.Value);
        }

        return await query.OrderBy(m => m.Id).ToListAsync(cancellationToken);
    }
}
