using PictureOfTheDay.IntegrationTests.Infrastructure;

namespace PictureOfTheDay.IntegrationTests;

[Collection(PostgresCollection.Name)]
public sealed class BotMenuTests(PostgresContainerFixture postgres) : IAsyncLifetime
{
    private readonly BotTestApp _app = new(postgres);

    public Task InitializeAsync() => _app.InitializeAsync();
    public Task DisposeAsync() => _app.DisposeAsync();

    [Fact]
    public void BotMenu_RegistersExactExpectedCommands()
    {
        var actualCommands = _app.Telegram.RegisteredCommands.Select(c => c.Command).ToArray();

        Assert.Equal(["start", "daily", "stats", "status", "stop", "help"], actualCommands);
    }
}
