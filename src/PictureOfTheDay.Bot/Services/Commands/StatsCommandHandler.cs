namespace PictureOfTheDay.Bot.Services.Commands;

public sealed class StatsCommandHandler(
    IQuizStatsService quizStatsService,
    ITelegramSender sender,
    ILogger<StatsCommandHandler> logger) : IBotCommandHandler
{
    public string Command => "/stats";

    public async Task HandleAsync(long chatId, CancellationToken cancellationToken)
    {
        var stats = await quizStatsService.GetStatsAsync(chatId, cancellationToken);

        var statsText = stats.AnsweredCount == 0
            ? "Вы ещё не ответили ни на один опрос. Отправьте /daily, чтобы получить сегодняшнюю картину и пройти викторину."
            : "Ваша статистика по опросам:\n" +
              $"Ответов: {stats.AnsweredCount}\n" +
              $"Правильных: {stats.CorrectCount} ({stats.AccuracyPercent}%)";

        await sender.TrySendTextAsync(chatId, statsText, logger, cancellationToken);
    }
}
