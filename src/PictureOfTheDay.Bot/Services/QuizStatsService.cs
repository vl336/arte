using PictureOfTheDay.Bot.Data.Stores;

namespace PictureOfTheDay.Bot.Services;

public sealed record QuizStats(int AnsweredCount, int CorrectCount, int AccuracyPercent);

public interface IQuizStatsService
{
    Task<QuizStats> GetStatsAsync(long chatId, CancellationToken cancellationToken);
}

public sealed class QuizStatsService(ISentHistoryStore sentHistoryStore) : IQuizStatsService
{
    public async Task<QuizStats> GetStatsAsync(long chatId, CancellationToken cancellationToken)
    {
        var rows = await sentHistoryStore.GetQuizAnswersByChatAsync(chatId, cancellationToken);

        var answeredCount = 0;
        var correctCount = 0;

        foreach (var row in rows)
        {
            CountQuizAnswer(row.AuthorSelectedOptionId, row.AuthorCorrectOptionId, ref answeredCount, ref correctCount);
            CountQuizAnswer(row.TitleSelectedOptionId, row.TitleCorrectOptionId, ref answeredCount, ref correctCount);
        }

        var accuracyPercent = answeredCount == 0
            ? 0
            : (int)Math.Round(
                correctCount * 100.0 / answeredCount,
                MidpointRounding.AwayFromZero);

        return new QuizStats(answeredCount, correctCount, accuracyPercent);
    }

    private static void CountQuizAnswer(int? selectedOptionId, int? correctOptionId, ref int answeredCount, ref int correctCount)
    {
        if (selectedOptionId is null || correctOptionId is null)
        {
            return;
        }

        answeredCount++;
        if (selectedOptionId == correctOptionId)
        {
            correctCount++;
        }
    }
}
