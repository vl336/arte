using PictureOfTheDay.Bot;

var host = BotHostBuilder.BuildHost(args);
await BotHostBuilder.InitializeDatabaseAsync(host.Services);
await host.RunAsync();
