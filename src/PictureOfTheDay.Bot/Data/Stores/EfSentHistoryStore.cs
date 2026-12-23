using Microsoft.EntityFrameworkCore;
using PictureOfTheDay.Bot.Data.Entities;

namespace PictureOfTheDay.Bot.Data.Stores;

public sealed class EfSentHistoryStore(IServiceScopeFactory scopeFactory) : ISentHistoryStore
{
    public async Task<DeliveryState> GetDeliveryStateAsync(SentHistoryKey key, CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var state = await db.SentHistory
            .AsNoTracking()
            .Where(x => x.ArtworkId == key.ArtworkId && x.ChatId == key.ChatId && x.PublishDate == key.PublishDate)
            .Select(x => new DeliveryState(
                x.IsPhotoSent,
                x.IsAuthorQuizSent,
                x.IsTitleQuizSent,
                x.AuthorSelectedOptionId != null || x.TitleSelectedOptionId != null || x.IsDescriptionSent,
                x.IsPreMessageSent))
            .FirstOrDefaultAsync(cancellationToken);

        return state ?? new DeliveryState(false, false, false, false, false);
    }

    public async Task MarkPreMessageSentAsync(SentHistoryKey key, DateTimeOffset updatedAt, CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var updated = await db.SentHistory
            .Where(x => x.ArtworkId == key.ArtworkId && x.ChatId == key.ChatId && x.PublishDate == key.PublishDate)
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(x => x.IsPreMessageSent, true)
                    .SetProperty(x => x.UpdatedAt, updatedAt),
                cancellationToken);

        if (updated == 0)
        {
            db.SentHistory.Add(new SentHistory
            {
                ArtworkId = key.ArtworkId,
                ChatId = key.ChatId,
                PublishDate = key.PublishDate,
                IsPreMessageSent = true,
                UpdatedAt = updatedAt
            });
            await db.SaveChangesAsync(cancellationToken);
        }
    }

    public async Task MarkPhotoSentAsync(SentHistoryKey key, DateTimeOffset updatedAt, CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var updated = await db.SentHistory
            .Where(x => x.ArtworkId == key.ArtworkId && x.ChatId == key.ChatId && x.PublishDate == key.PublishDate)
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(x => x.IsPhotoSent, true)
                    .SetProperty(x => x.UpdatedAt, updatedAt),
                cancellationToken);

        if (updated == 0)
        {
            db.SentHistory.Add(new SentHistory
            {
                ArtworkId = key.ArtworkId,
                ChatId = key.ChatId,
                PublishDate = key.PublishDate,
                IsPhotoSent = true,
                UpdatedAt = updatedAt
            });
            await db.SaveChangesAsync(cancellationToken);
        }
    }

    public async Task ResetQuizStateAsync(SentHistoryKey key, DateTimeOffset updatedAt, CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        await db.SentHistory
            .Where(x => x.ArtworkId == key.ArtworkId && x.ChatId == key.ChatId && x.PublishDate == key.PublishDate)
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(x => x.AuthorSelectedOptionId, (int?)null)
                    .SetProperty(x => x.AuthorAnsweredAt, (DateTimeOffset?)null)
                    .SetProperty(x => x.TitleSelectedOptionId, (int?)null)
                    .SetProperty(x => x.TitleAnsweredAt, (DateTimeOffset?)null)
                    .SetProperty(x => x.IsDescriptionSent, false)
                    .SetProperty(x => x.UpdatedAt, updatedAt),
                cancellationToken);
    }

    public async Task MarkAuthorQuizSentAsync(
        SentHistoryKey key,
        string pollId,
        int correctOptionId,
        DateTimeOffset updatedAt,
        CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var updated = await db.SentHistory
            .Where(x => x.ArtworkId == key.ArtworkId && x.ChatId == key.ChatId && x.PublishDate == key.PublishDate)
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(x => x.IsAuthorQuizSent, true)
                    .SetProperty(x => x.AuthorPollId, pollId)
                    .SetProperty(x => x.AuthorCorrectOptionId, correctOptionId)
                    .SetProperty(x => x.AuthorSelectedOptionId, (int?)null)
                    .SetProperty(x => x.AuthorAnsweredAt, (DateTimeOffset?)null)
                    .SetProperty(x => x.IsDescriptionSent, false)
                    .SetProperty(x => x.UpdatedAt, updatedAt),
                cancellationToken);

        if (updated == 0)
        {
            db.SentHistory.Add(new SentHistory
            {
                ArtworkId = key.ArtworkId,
                ChatId = key.ChatId,
                PublishDate = key.PublishDate,
                IsAuthorQuizSent = true,
                AuthorPollId = pollId,
                AuthorCorrectOptionId = correctOptionId,
                UpdatedAt = updatedAt
            });
            await db.SaveChangesAsync(cancellationToken);
        }
    }

    public async Task MarkTitleQuizSentAsync(
        SentHistoryKey key,
        string pollId,
        int correctOptionId,
        DateTimeOffset updatedAt,
        CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var updated = await db.SentHistory
            .Where(x => x.ArtworkId == key.ArtworkId && x.ChatId == key.ChatId && x.PublishDate == key.PublishDate)
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(x => x.IsTitleQuizSent, true)
                    .SetProperty(x => x.TitlePollId, pollId)
                    .SetProperty(x => x.TitleCorrectOptionId, correctOptionId)
                    .SetProperty(x => x.TitleSelectedOptionId, (int?)null)
                    .SetProperty(x => x.TitleAnsweredAt, (DateTimeOffset?)null)
                    .SetProperty(x => x.IsDescriptionSent, false)
                    .SetProperty(x => x.UpdatedAt, updatedAt),
                cancellationToken);

        if (updated == 0)
        {
            db.SentHistory.Add(new SentHistory
            {
                ArtworkId = key.ArtworkId,
                ChatId = key.ChatId,
                PublishDate = key.PublishDate,
                IsTitleQuizSent = true,
                TitlePollId = pollId,
                TitleCorrectOptionId = correctOptionId,
                UpdatedAt = updatedAt
            });
            await db.SaveChangesAsync(cancellationToken);
        }
    }

    public async Task<IReadOnlyList<QuizAnswerSummary>> GetQuizAnswersByChatAsync(
        long chatId,
        CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        return await db.SentHistory
            .AsNoTracking()
            .Where(h => h.ChatId == chatId)
            .Select(h => new QuizAnswerSummary(
                h.AuthorSelectedOptionId,
                h.AuthorCorrectOptionId,
                h.TitleSelectedOptionId,
                h.TitleCorrectOptionId))
            .ToListAsync(cancellationToken);
    }

    public async Task<bool> TryRecordPollAnswerAsync(
        string pollId,
        int selectedOptionId,
        DateTimeOffset answeredAt,
        CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var authorUpdated = await db.SentHistory
            .Where(h => h.AuthorPollId == pollId && h.AuthorSelectedOptionId == null)
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(h => h.AuthorSelectedOptionId, selectedOptionId)
                    .SetProperty(h => h.AuthorAnsweredAt, answeredAt)
                    .SetProperty(h => h.UpdatedAt, answeredAt),
                cancellationToken);

        if (authorUpdated > 0)
        {
            return true;
        }

        var titleUpdated = await db.SentHistory
            .Where(h => h.TitlePollId == pollId && h.TitleSelectedOptionId == null)
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(h => h.TitleSelectedOptionId, selectedOptionId)
                    .SetProperty(h => h.TitleAnsweredAt, answeredAt)
                    .SetProperty(h => h.UpdatedAt, answeredAt),
                cancellationToken);

        return titleUpdated > 0;
    }

    public async Task<SentHistoryKey?> TryClaimCompletedDescriptionAsync(
        string pollId,
        DateTimeOffset claimedAt,
        CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var completed = await db.SentHistory
            .AsNoTracking()
            .Where(h =>
                (h.AuthorPollId == pollId || h.TitlePollId == pollId) &&
                h.AuthorSelectedOptionId != null &&
                h.TitleSelectedOptionId != null &&
                !h.IsDescriptionSent)
            .OrderByDescending(h => h.PublishDate)
            .Select(h => new SentHistoryKey(h.ArtworkId, h.ChatId, h.PublishDate))
            .FirstOrDefaultAsync(cancellationToken);

        if (completed is null)
        {
            return null;
        }

        var claimed = await db.SentHistory
            .Where(h =>
                h.ArtworkId == completed.ArtworkId &&
                h.ChatId == completed.ChatId &&
                h.PublishDate == completed.PublishDate &&
                h.AuthorSelectedOptionId != null &&
                h.TitleSelectedOptionId != null &&
                !h.IsDescriptionSent)
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(h => h.IsDescriptionSent, true)
                    .SetProperty(h => h.UpdatedAt, claimedAt),
                cancellationToken);

        return claimed > 0 ? completed : null;
    }

    public async Task ResetDescriptionSentAsync(SentHistoryKey key, CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        await db.SentHistory
            .Where(h =>
                h.ArtworkId == key.ArtworkId &&
                h.ChatId == key.ChatId &&
                h.PublishDate == key.PublishDate)
            .ExecuteUpdateAsync(
                setters => setters.SetProperty(h => h.IsDescriptionSent, false),
                cancellationToken);
    }

    public async Task<string?> GetArtworkIdByPublishDateAsync(DateOnly publishDate, CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        return await db.SentHistory
            .AsNoTracking()
            .Where(h => h.PublishDate == publishDate)
            .OrderByDescending(h => h.IsPhotoSent)
            .ThenByDescending(h => h.UpdatedAt)
            .ThenBy(h => h.ArtworkId)
            .Select(h => h.ArtworkId)
            .FirstOrDefaultAsync(cancellationToken);
    }

    public async Task<IReadOnlyDictionary<string, DateOnly>> GetLastSentDatesByArtworkAsync(
        DateOnly upToDate,
        CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        // Only count entries where the photo was actually delivered; partial deliveries
        // (e.g. pre-message only) remain eligible for retry on the next day.
        return await db.SentHistory
            .AsNoTracking()
            .Where(h => h.IsPhotoSent && h.PublishDate <= upToDate)
            .GroupBy(h => h.ArtworkId)
            .Select(g => new { ArtworkId = g.Key, LastPublishDate = g.Max(x => x.PublishDate) })
            .ToDictionaryAsync(x => x.ArtworkId, x => x.LastPublishDate, StringComparer.Ordinal, cancellationToken);
    }
}
