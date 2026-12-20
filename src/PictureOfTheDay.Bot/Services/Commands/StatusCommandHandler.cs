namespace PictureOfTheDay.Bot.Services.Commands;

public sealed class StatusCommandHandler(
    ISubscriberService subscriberService,
    ITelegramSender sender,
    ILogger<StatusCommandHandler> logger) : IBotCommandHandler
{
    public string Command => "/status";

    public async Task HandleAsync(long chatId, CancellationToken cancellationToken)
    {
        var isActive = await subscriberService.IsActiveAsync(chatId, cancellationToken);

        var statusText = isActive
            ? "Подписка активна. Чтобы отписаться, отправьте /stop."
            : "Вы не подписаны. Чтобы подписаться, отправьте /start.";

        await sender.TrySendTextAsync(chatId, statusText, logger, cancellationToken);
    }
}
