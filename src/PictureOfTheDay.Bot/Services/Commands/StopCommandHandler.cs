namespace PictureOfTheDay.Bot.Services.Commands;

public sealed class StopCommandHandler(
    ISubscriberService subscriberService,
    ITelegramSender sender,
    ILogger<StopCommandHandler> logger) : IBotCommandHandler
{
    public string Command => "/stop";

    public async Task HandleAsync(long chatId, CancellationToken cancellationToken)
    {
        await subscriberService.UnsubscribeAsync(chatId, cancellationToken);

        await sender.TrySendTextAsync(
            chatId,
            "Вы отписались от рассылки. Чтобы вернуться, отправьте /start.",
            logger,
            cancellationToken);
    }
}
