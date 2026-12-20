namespace PictureOfTheDay.Bot.Services.Commands;

public sealed class StartCommandHandler(
    ISubscriberService subscriberService,
    ITelegramSender sender,
    ILogger<StartCommandHandler> logger) : IBotCommandHandler
{
    public string Command => "/start";

    public async Task HandleAsync(long chatId, CancellationToken cancellationToken)
    {
        await subscriberService.SubscribeAsync(chatId, cancellationToken);

        await sender.TrySendTextAsync(
            chatId,
            "Вы подписаны на ежедневный выпуск «Картина дня»! Каждый день вас будут ждать картина и два вопроса-викторины: об авторе и названии.\n\nЧтобы получить сегодняшнюю картину прямо сейчас, отправьте /daily.\nОтписаться можно командой /stop.",
            logger,
            cancellationToken);
    }
}
