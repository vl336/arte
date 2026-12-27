using PictureOfTheDay.IntegrationTests.Infrastructure;

namespace PictureOfTheDay.IntegrationTests;

[Collection(PostgresCollection.Name)]
public sealed class QuizAndStatsTests(PostgresContainerFixture postgres) : IAsyncLifetime
{
    private readonly BotTestApp _app = new(postgres);

    public Task InitializeAsync() => _app.InitializeAsync();
    public Task DisposeAsync() => _app.DisposeAsync();

    [Fact]
    public async Task StatsCommand_WithNoAnswers_ReportsEmptyStats()
    {
        var chatId = _app.NewChatId();

        await _app.SendCommandAsync(chatId, "/stats");

        Assert.Contains("Вы ещё не ответили ни на один опрос", _app.Telegram.ForChat(chatId).LastMessageText);
    }

    [Fact]
    public async Task PollAnswer_ForAuthorQuiz_IsRecordedAndShownInStats()
    {
        var chatId = _app.NewChatId();
        await _app.Given.SentHistory(chatId, _app.Today)
            .WithAuthorQuiz("poll-author-1", correctOptionId: 1)
            .CreateAsync();

        await _app.AnswerPollAsync(chatId, "poll-author-1", optionId: 1);
        await _app.SendCommandAsync(chatId, "/stats");

        var text = _app.Telegram.ForChat(chatId).LastMessageText;
        Assert.Contains("Ответов: 1", text);
        Assert.Contains("Правильных: 1 (100%)", text);
    }

    [Fact]
    public async Task PollAnswer_ForTitleQuiz_IsRecordedAndShownInStats()
    {
        var chatId = _app.NewChatId();
        await _app.Given.SentHistory(chatId, _app.Today)
            .WithTitleQuiz("poll-title-1", correctOptionId: 2)
            .CreateAsync();

        await _app.AnswerPollAsync(chatId, "poll-title-1", optionId: 0);
        await _app.SendCommandAsync(chatId, "/stats");

        var text = _app.Telegram.ForChat(chatId).LastMessageText;
        Assert.Contains("Ответов: 1", text);
        Assert.Contains("Правильных: 0 (0%)", text);
    }

    [Fact]
    public async Task StatsCommand_MixedAnswers_CalculatesAccuracyPercent()
    {
        var chatId = _app.NewChatId();
        await _app.Given.SentHistory(chatId, _app.Today)
            .WithAuthorQuiz("poll-author-2", correctOptionId: 0)
            .WithTitleQuiz("poll-title-2", correctOptionId: 3)
            .CreateAsync();

        await _app.AnswerPollAsync(chatId, "poll-author-2", optionId: 0);
        await _app.AnswerPollAsync(chatId, "poll-title-2", optionId: 1);
        await _app.SendCommandAsync(chatId, "/stats");

        var text = _app.Telegram.ForChat(chatId).LastMessageText;
        Assert.Contains("Ответов: 2", text);
        Assert.Contains("Правильных: 1 (50%)", text);
    }

    [Fact]
    public async Task PollAnswer_DuplicateForSamePoll_DoesNotOverwriteFirstAnswer()
    {
        var chatId = _app.NewChatId();
        await _app.Given.SentHistory(chatId, _app.Today)
            .WithAuthorQuiz("poll-author-3", correctOptionId: 2)
            .CreateAsync();

        await _app.AnswerPollAsync(chatId, "poll-author-3", optionId: 0);
        await _app.AnswerPollAsync(chatId, "poll-author-3", optionId: 2);
        await _app.SendCommandAsync(chatId, "/stats");

        var text = _app.Telegram.ForChat(chatId).LastMessageText;
        Assert.Contains("Ответов: 1", text);
        Assert.Contains("Правильных: 0 (0%)", text);
    }

    [Fact]
    public async Task PollAnswer_ForUnknownPollId_IsIgnoredWithoutError()
    {
        var chatId = _app.NewChatId();

        await _app.AnswerPollAsync(chatId, "non-existent-poll", optionId: 0);
        await _app.SendCommandAsync(chatId, "/stats");

        Assert.Contains("Вы ещё не ответили ни на один опрос", _app.Telegram.ForChat(chatId).LastMessageText);
    }

    [Fact]
    public async Task DailyPolls_AreSentWithoutExplanation_AndDescriptionIsSentOnlyAfterBothAnswers()
    {
        var chatId = _app.NewChatId();

        await _app.SendCommandAsync(chatId, "/daily");

        var polls = _app.Telegram.ForChat(chatId).Polls;
        Assert.Equal(2, polls.Count);
        Assert.All(polls, poll => Assert.Null(poll.Explanation));
        Assert.Empty(_app.Telegram.ForChat(chatId).Messages);

        // Answer only the first poll -> no description message yet
        await _app.AnswerPollAsync(chatId, polls[0].PollId, optionId: 0);
        Assert.Empty(_app.Telegram.ForChat(chatId).Messages);

        // Answer the second poll -> description message is sent once
        await _app.AnswerPollAsync(chatId, polls[1].PollId, optionId: 0);
        var messages = _app.Telegram.ForChat(chatId).Messages;
        Assert.Single(messages);
        var history = await _app.Db.FindSentHistoryAsync(chatId, _app.Today);
        Assert.NotNull(history);
        var expectedDescription = history.ArtworkId switch
        {
            "1" => "Манифест импрессионизма.",
            "2" => "Ночной пейзаж Сен-Реми.",
            "3" => "Жемчужина голландской живописи.",
            "4" => "Шедевр Возрождения.",
            _ => throw new InvalidOperationException($"Unexpected test artwork id '{history.ArtworkId}'.")
        };
        Assert.Contains("Автор:", messages[0].Text);
        Assert.Contains(expectedDescription, messages[0].Text);
        Assert.Equal("Html", messages[0].ParseMode);

        // Duplicate answer -> description is not sent again
        await _app.AnswerPollAsync(chatId, polls[1].PollId, optionId: 1);
        Assert.Single(_app.Telegram.ForChat(chatId).Messages);
    }
}
