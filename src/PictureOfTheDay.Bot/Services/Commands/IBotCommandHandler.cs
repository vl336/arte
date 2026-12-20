namespace PictureOfTheDay.Bot.Services.Commands;

public interface IBotCommandHandler
{
    string Command { get; }

    Task HandleAsync(long chatId, CancellationToken cancellationToken);
}
