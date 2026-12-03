using Telegram.Bot;
using Telegram.Bot.Polling;
using Telegram.Bot.Types;
using Telegram.Bot.Types.Enums;

namespace PictureOfTheDay.Bot.Services;

public sealed class TelegramPollingService(
    ITelegramBotClient botClient,
    IUpdateHandler updateHandler,
    ILogger<TelegramPollingService> logger) : BackgroundService
{
    private static readonly BotCommand[] Commands =
    [
        new() { Command = "start", Description = "Подписаться на ежедневную рассылку" },
        new() { Command = "daily", Description = "Получить сегодняшнюю картину прямо сейчас" },
        new() { Command = "stats", Description = "Посмотреть статистику ответов на опросы" },
        new() { Command = "status", Description = "Проверить статус подписки" },
        new() { Command = "stop", Description = "Отписаться от рассылки" },
        new() { Command = "help", Description = "Показать список команд" }
    ];

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await RegisterCommandsAsync(stoppingToken);

        var receiverOptions = new ReceiverOptions
        {
            AllowedUpdates = [UpdateType.Message, UpdateType.PollAnswer],
            DropPendingUpdates = false
        };

        logger.LogInformation("Starting Telegram long-polling...");

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await botClient.ReceiveAsync(
                    updateHandler: updateHandler,
                    receiverOptions: receiverOptions,
                    cancellationToken: stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Polling loop crashed, restarting in 5 seconds...");
                await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);
            }
        }
    }

    private async Task RegisterCommandsAsync(CancellationToken cancellationToken)
    {
        try
        {
            await botClient.SetMyCommands(
                commands: Commands,
                scope: BotCommandScope.AllPrivateChats(),
                cancellationToken: cancellationToken);
            logger.LogInformation("Registered {Count} bot commands with Telegram.", Commands.Length);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Failed to register bot commands with Telegram on startup.");
        }
    }
}
