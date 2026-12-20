using PictureOfTheDay.Bot.Data.Entities;
using PictureOfTheDay.Bot.Services;
using PictureOfTheDay.Tests.Fakes;

namespace PictureOfTheDay.Tests;

public sealed class QuizStatsServiceTests
{
    private readonly InMemorySentHistoryStore _historyStore = new();
    private readonly QuizStatsService _service;

    public QuizStatsServiceTests()
    {
        _service = new QuizStatsService(_historyStore);
    }

    [Fact]
    public async Task GetStatsAsync_NoAnswers_ReturnsZeros()
    {
        var stats = await _service.GetStatsAsync(100, CancellationToken.None);

        Assert.Equal(new QuizStats(0, 0, 0), stats);
    }

    [Fact]
    public async Task GetStatsAsync_MixedAnswers_ComputesAccuracyAwayFromZeroAndIgnoresNulls()
    {
        // 3 answered, 2 correct -> 66.67% -> 67%
        _historyStore.AddOrUpdate(new SentHistory
        {
            ArtworkId = "art-1",
            ChatId = 100,
            PublishDate = new DateOnly(2026, 12, 1),
            AuthorCorrectOptionId = 1,
            AuthorSelectedOptionId = 1, // correct
            TitleCorrectOptionId = 2,
            TitleSelectedOptionId = 0   // wrong
        });
        _historyStore.AddOrUpdate(new SentHistory
        {
            ArtworkId = "art-2",
            ChatId = 100,
            PublishDate = new DateOnly(2026, 12, 2),
            AuthorCorrectOptionId = 0,
            AuthorSelectedOptionId = 0, // correct
            TitleCorrectOptionId = null,
            TitleSelectedOptionId = 1   // ignored because correct is null
        });
        _historyStore.AddOrUpdate(new SentHistory
        {
            ArtworkId = "art-3",
            ChatId = 100,
            PublishDate = new DateOnly(2026, 12, 3),
            AuthorCorrectOptionId = 0,
            AuthorSelectedOptionId = null // unanswered
        });

        var stats = await _service.GetStatsAsync(100, CancellationToken.None);

        Assert.Equal(new QuizStats(3, 2, 67), stats);
    }

    [Fact]
    public async Task GetStatsAsync_HalfwayPercentage_RoundsAwayFromZero()
    {
        // 8 answered, 1 correct -> 12.5% -> 13%
        for (var i = 0; i < 4; i++)
        {
            _historyStore.AddOrUpdate(new SentHistory
            {
                ArtworkId = $"art-{i}",
                ChatId = 200,
                PublishDate = new DateOnly(2026, 12, i + 1),
                AuthorCorrectOptionId = 0,
                AuthorSelectedOptionId = i == 0 ? 0 : 1,
                TitleCorrectOptionId = 0,
                TitleSelectedOptionId = 1
            });
        }

        var stats = await _service.GetStatsAsync(200, CancellationToken.None);

        Assert.Equal(new QuizStats(8, 1, 13), stats);
    }
}
