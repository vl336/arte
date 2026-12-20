namespace PictureOfTheDay.Bot.Services.Commands;

public sealed class HelpCommandHandler(
    ITelegramSender sender,
    ILogger<HelpCommandHandler> logger) : IBotCommandHandler
{
    public string Command => "/help";

    public Task HandleAsync(long chatId, CancellationToken cancellationToken) =>
        sender.TrySendTextAsync(
            chatId,
            "Бот «Картина дня» каждый день присылает картину и две короткие викторины: по автору и по названию.\n\n" +
            "Команды:\n" +
            "/start — подписаться на ежедневную рассылку\n" +
            "/stop — отписаться от рассылки\n" +
            "/status — проверить статус подписки\n" +
            "/daily — получить сегодняшнюю картину прямо сейчас\n" +
            "/stats — посмотреть статистику ответов на опросы\n" +
            "/help — показать список команд",
            logger,
            cancellationToken);
}
