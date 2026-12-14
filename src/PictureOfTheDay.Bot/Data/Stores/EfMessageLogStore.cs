using PictureOfTheDay.Bot.Data.Entities;

namespace PictureOfTheDay.Bot.Data.Stores;

public sealed class EfMessageLogStore(IServiceScopeFactory scopeFactory) : IMessageLogStore
{
    public async Task AddAsync(MessageLog entry, CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        db.MessageLogs.Add(entry);
        await db.SaveChangesAsync(cancellationToken);
    }
}
