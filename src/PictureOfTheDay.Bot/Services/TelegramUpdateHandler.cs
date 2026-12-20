using PictureOfTheDay.Bot.Services.Commands;
using Telegram.Bot;
using Telegram.Bot.Polling;
using Telegram.Bot.Types;
using Telegram.Bot.Types.Enums;

namespace PictureOfTheDay.Bot.Services;

public sealed class TelegramUpdateHandler(
    IEnumerable<IBotCommandHandler> commandHandlers,
    IPollAnswerHandler pollAnswerHandler,
    IMessageLogService messageLogService,
    ILogger<TelegramUpdateHandler> logger) : IUpdateHandler
{
    private readonly Dictionary<string, IBotCommandHandler> _commands =
        commandHandlers.ToDictionary(h => h.Command, StringComparer.OrdinalIgnoreCase);

    public async Task HandleUpdateAsync(
        ITelegramBotClient botClient,
        Update update,
        CancellationToken cancellationToken)
    {
        if (update.PollAnswer is not null)
        {
            await pollAnswerHandler.HandleAsync(update.PollAnswer, cancellationToken);
            return;
        }

        var message = update.Message;
        if (message is null)
        {
            return;
        }

        // ADR-001: Bot works in private messages.
        if (message.Chat.Type != ChatType.Private)
        {
            return;
        }

        await messageLogService.LogIncomingMessageAsync(update.Id, message, cancellationToken);

        var command = MessageLogService.ExtractCommand(message.Text);
        if (command is null)
        {
            return;
        }

        if (_commands.TryGetValue(command, out var handler))
        {
            await handler.HandleAsync(message.Chat.Id, cancellationToken);
        }
    }

    public Task HandleErrorAsync(
        ITelegramBotClient botClient,
        Exception exception,
        HandleErrorSource source,
        CancellationToken cancellationToken)
    {
        logger.LogError(exception, "Telegram polling error from {Source}", source);
        return Task.CompletedTask;
    }
}
