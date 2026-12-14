using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace PictureOfTheDay.Bot.Data;

/// <summary>
/// Design-time factory for EF Core tooling (dotnet ef migrations).
/// </summary>
internal sealed class AppDbContextFactory : IDesignTimeDbContextFactory<AppDbContext>
{
    public AppDbContext CreateDbContext(string[] args)
    {
        var optionsBuilder = new DbContextOptionsBuilder<AppDbContext>();
        optionsBuilder.UseNpgsql("Host=localhost;Database=picture_of_the_day;Username=postgres;Password=postgres");
        return new AppDbContext(optionsBuilder.Options);
    }
}
