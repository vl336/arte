using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace PictureOfTheDay.Bot.Data;

/// <summary>
/// Design-time factory for EF Core tooling (dotnet ef migrations).
/// </summary>
public sealed class AppDbContextFactory : IDesignTimeDbContextFactory<AppDbContext>
{
    public AppDbContext CreateDbContext(string[] args)
    {
        var optionsBuilder = new DbContextOptionsBuilder<AppDbContext>();
        optionsBuilder.UseSqlite("Data Source=data/bot.db");
        return new AppDbContext(optionsBuilder.Options);
    }
}
