using System.Text.Json;
using PictureOfTheDay.Core.Content;
using PictureOfTheDay.IntegrationTests.Infrastructure;

namespace PictureOfTheDay.IntegrationTests;

[Collection(PostgresCollection.Name)]
public sealed class ThematicDailyScheduleTests(PostgresContainerFixture postgres)
{
    [Fact]
    public async Task Broadcast_ThematicDayWithPreMessage_SendsPreMessageBeforePhotoAndPersistsFlag()
    {
        await using var app = BotTestApp.WithThemes(postgres, themesDir =>
        {
            var periodDir = Path.Combine(themesDir, "2026_12_special");
            Directory.CreateDirectory(periodDir);
            File.WriteAllText(
                Path.Combine(periodDir, ContentValidator.ThematicPeriodFileName),
                JsonSerializer.Serialize(new
                {
                    id = "2026-12-special",
                    title = "Специальный выпуск",
                    startDate = "2026-12-02",
                    endDate = "2026-12-02",
                    days = new[]
                    {
                        new
                        {
                            date = "2026-12-02",
                            picture = new { dataset = "paintings", id = 4, title = "Рождение Венеры" },
                            preMessage = new { text = "<b>Тематический день!</b> Сегодня особая картина." }
                        }
                    }
                }));
        });

        await app.InitializeAsync();
        var subscriber = await app.Given.Subscriber().Active().CreateAsync();

        await app.AdvanceToPublishTimeAsync();
        await app.WaitUntilAsync(() => app.Telegram.ForChat(subscriber.ChatId).Polls.Count == 2);

        var sent = app.Telegram.ForChat(subscriber.ChatId);
        var preMessage = Assert.Single(sent.Messages);
        Assert.Equal("<b>Тематический день!</b> Сегодня особая картина.", preMessage.Text);
        Assert.Equal("HTML", preMessage.ParseMode, ignoreCase: true);

        var photo = Assert.Single(sent.Photos);
        Assert.Equal("04.jpg", photo.FileName);
        Assert.Equal(2, sent.Polls.Count);

        var history = await app.Db.FindSentHistoryAsync(subscriber.ChatId, app.Today);
        Assert.NotNull(history);
        Assert.Equal("4", history.ArtworkId);
        Assert.True(history.IsPreMessageSent);
        Assert.True(history.IsPhotoSent);
        Assert.True(history.IsAuthorQuizSent);
        Assert.True(history.IsTitleQuizSent);

        // Next broadcast tick on the same day must not resend pre-message, photo, or quizzes
        await app.AdvanceToNextBroadcastTickAsync();
        Assert.Single(app.Telegram.ForChat(subscriber.ChatId).Messages);
        Assert.Single(app.Telegram.ForChat(subscriber.ChatId).Photos);
        Assert.Equal(2, app.Telegram.ForChat(subscriber.ChatId).Polls.Count);
    }

    [Fact]
    public async Task DailyCommand_OnThematicDay_DeliversThematicArtworkAndPreMessage()
    {
        await using var app = BotTestApp.WithThemes(postgres, themesDir =>
        {
            var periodDir = Path.Combine(themesDir, "2026_12_vermeer");
            Directory.CreateDirectory(periodDir);
            File.WriteAllText(
                Path.Combine(periodDir, ContentValidator.ThematicPeriodFileName),
                JsonSerializer.Serialize(new
                {
                    id = "2026-12-vermeer",
                    title = "День Вермеера",
                    startDate = "2026-12-02",
                    endDate = "2026-12-02",
                    days = new[]
                    {
                        new
                        {
                            date = "2026-12-02",
                            picture = new { dataset = "paintings", id = 3, title = "Девушка с жемчужной серёжкой" },
                            preMessage = new { text = "<b>День Вермеера!</b>" }
                        }
                    }
                }));
        });

        await app.InitializeAsync();
        var chatId = app.NewChatId();

        await app.SendCommandAsync(chatId, "/daily");
        await app.WaitUntilAsync(() => app.Telegram.ForChat(chatId).Polls.Count == 2);

        var sent = app.Telegram.ForChat(chatId);
        var preMessage = Assert.Single(sent.Messages);
        Assert.Equal("<b>День Вермеера!</b>", preMessage.Text);
        Assert.Equal("HTML", preMessage.ParseMode, ignoreCase: true);

        var photo = Assert.Single(sent.Photos);
        Assert.Equal("03.jpg", photo.FileName);

        var history = await app.Db.FindSentHistoryAsync(chatId, app.Today);
        Assert.NotNull(history);
        Assert.Equal("3", history.ArtworkId);
        Assert.True(history.IsPreMessageSent);
    }
}
