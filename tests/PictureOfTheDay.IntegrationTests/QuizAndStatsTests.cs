using PictureOfTheDay.IntegrationTests.Infrastructure;

namespace PictureOfTheDay.IntegrationTests;

public sealed class QuizAndStatsTests : IAsyncLifetime
{
    private readonly BotTestApp _app = new();

    public Task InitializeAsync() => _app.InitializeAsync();
    public Task DisposeAsync() => _app.DisposeAsync();

    [Fact]
    public async Task StatsCommand_WithNoAnswers_ReportsEmptyStats()
    {
        await _app.SendCommandAsync(6001, "/stats");

        Assert.Contains("Вы ещё не ответили ни на один опрос", _app.Telegram.ForChat(6001).LastMessageText);
    }

    [Fact]
    public async Task PollAnswer_ForAuthorQuiz_IsRecordedAndShownInStats()
    {
        await _app.Given.SentHistory(6002, _app.Today)
            .WithAuthorQuiz("poll-author-1", correctOptionId: 1)
            .CreateAsync();

        await _app.AnswerPollAsync(6002, "poll-author-1", optionId: 1);
        await _app.SendCommandAsync(6002, "/stats");

        var text = _app.Telegram.ForChat(6002).LastMessageText;
        Assert.Contains("Ответов: 1", text);
        Assert.Contains("Правильных: 1 (100%)", text);
    }

    [Fact]
    public async Task PollAnswer_ForTitleQuiz_IsRecordedAndShownInStats()
    {
        await _app.Given.SentHistory(6003, _app.Today)
            .WithTitleQuiz("poll-title-1", correctOptionId: 2)
            .CreateAsync();

        await _app.AnswerPollAsync(6003, "poll-title-1", optionId: 0);
        await _app.SendCommandAsync(6003, "/stats");

        var text = _app.Telegram.ForChat(6003).LastMessageText;
        Assert.Contains("Ответов: 1", text);
        Assert.Contains("Правильных: 0 (0%)", text);
    }

    [Fact]
    public async Task StatsCommand_MixedAnswers_CalculatesAccuracyPercent()
    {
        await _app.Given.SentHistory(6004, _app.Today)
            .WithAuthorQuiz("poll-author-2", correctOptionId: 0)
            .WithTitleQuiz("poll-title-2", correctOptionId: 3)
            .CreateAsync();

        await _app.AnswerPollAsync(6004, "poll-author-2", optionId: 0);
        await _app.AnswerPollAsync(6004, "poll-title-2", optionId: 1);
        await _app.SendCommandAsync(6004, "/stats");

        var text = _app.Telegram.ForChat(6004).LastMessageText;
        Assert.Contains("Ответов: 2", text);
        Assert.Contains("Правильных: 1 (50%)", text);
    }

    [Fact]
    public async Task PollAnswer_DuplicateForSamePoll_DoesNotOverwriteFirstAnswer()
    {
        await _app.Given.SentHistory(6005, _app.Today)
            .WithAuthorQuiz("poll-author-3", correctOptionId: 2)
            .CreateAsync();

        await _app.AnswerPollAsync(6005, "poll-author-3", optionId: 0);
        await _app.AnswerPollAsync(6005, "poll-author-3", optionId: 2);
        await _app.SendCommandAsync(6005, "/stats");

        var text = _app.Telegram.ForChat(6005).LastMessageText;
        Assert.Contains("Ответов: 1", text);
        Assert.Contains("Правильных: 0 (0%)", text);
    }

    [Fact]
    public async Task PollAnswer_ForUnknownPollId_IsIgnoredWithoutError()
    {
        await _app.AnswerPollAsync(6006, "non-existent-poll", optionId: 0);
        await _app.SendCommandAsync(6006, "/stats");

        Assert.Contains("Вы ещё не ответили ни на один опрос", _app.Telegram.ForChat(6006).LastMessageText);
    }
}
