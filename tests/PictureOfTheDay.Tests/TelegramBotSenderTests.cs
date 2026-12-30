using System.Net;
using System.Text;
using System.Text.Json;
using PictureOfTheDay.Bot.Services;
using PictureOfTheDay.Core.Models;
using Telegram.Bot;
using Telegram.Bot.Exceptions;
using Telegram.Bot.Types;
using Telegram.Bot.Types.Enums;

namespace PictureOfTheDay.Tests;

public sealed class TelegramBotSenderTests : IDisposable
{
    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), $"potd-sender-tests-{Guid.NewGuid():N}");

    public TelegramBotSenderTests()
    {
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }

    [Fact]
    public async Task SendTextAsync_Success_SendsMessageAndLogsWithCancellationTokenNone()
    {
        string? capturedMethod = null;
        string? capturedBody = null;
        var handler = new StubHttpMessageHandler(async (req, ct) =>
        {
            capturedMethod = req.RequestUri?.AbsolutePath.Split('/').LastOrDefault();
            capturedBody = await req.Content!.ReadAsStringAsync(ct);
            return JsonResponse(HttpStatusCode.OK, new
            {
                ok = true,
                result = new
                {
                    message_id = 42,
                    date = 1700000000,
                    chat = new { id = 1001L, type = "private" },
                    text = "Привет!"
                }
            });
        });

        var logService = new RecordingMessageLogService();
        var sender = CreateSender(handler, logService);
        using var cts = new CancellationTokenSource();

        await sender.SendTextAsync(1001, "Привет!", cts.Token);

        Assert.Equal("sendMessage", capturedMethod);
        Assert.NotNull(capturedBody);
        using var doc = JsonDocument.Parse(capturedBody);
        Assert.Equal(1001L, doc.RootElement.GetProperty("chat_id").GetInt64());
        Assert.Equal("Привет!", doc.RootElement.GetProperty("text").GetString());
        Assert.False(doc.RootElement.TryGetProperty("parse_mode", out _));

        var log = Assert.Single(logService.TextLogs);
        Assert.Equal(1001L, log.ChatId);
        Assert.Equal("Привет!", log.Text);
        Assert.NotNull(log.SentMessage);
        Assert.Equal(42, log.SentMessage.MessageId);
        Assert.Null(log.Error);
        Assert.Equal(CancellationToken.None, log.CancellationToken);
    }

    [Fact]
    public async Task SendTextAsync_WithHtmlParseMode_IncludesParseModeInRequest()
    {
        string? capturedBody = null;
        var handler = new StubHttpMessageHandler(async (req, ct) =>
        {
            capturedBody = await req.Content!.ReadAsStringAsync(ct);
            return JsonResponse(HttpStatusCode.OK, new
            {
                ok = true,
                result = new
                {
                    message_id = 43,
                    date = 1700000000,
                    chat = new { id = 1002L, type = "private" },
                    text = "<b>Hi</b>"
                }
            });
        });

        var logService = new RecordingMessageLogService();
        var sender = CreateSender(handler, logService);

        await sender.SendTextAsync(1002, "<b>Hi</b>", CancellationToken.None, ParseMode.Html);

        Assert.NotNull(capturedBody);
        using var doc = JsonDocument.Parse(capturedBody);
        Assert.Equal("Html", doc.RootElement.GetProperty("parse_mode").GetString(), StringComparer.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task SendTextAsync_WhenApiReturns403_LogsFailureAndThrowsBotBlockedByUserException()
    {
        var handler = new StubHttpMessageHandler((_, _) => Task.FromResult(ForbiddenResponse()));
        var logService = new RecordingMessageLogService();
        var sender = CreateSender(handler, logService);

        var ex = await Assert.ThrowsAsync<BotBlockedByUserException>(() =>
            sender.SendTextAsync(1003, "hello", CancellationToken.None));

        var inner = Assert.IsType<ApiRequestException>(ex.InnerException);
        Assert.Equal(403, inner.ErrorCode);

        var log = Assert.Single(logService.TextLogs);
        Assert.Equal(1003L, log.ChatId);
        Assert.Equal("hello", log.Text);
        Assert.Null(log.SentMessage);
        Assert.Same(inner, log.Error);
        Assert.Equal(CancellationToken.None, log.CancellationToken);
    }

    [Fact]
    public async Task SendTextAsync_WhenApiReturnsNon403Error_LogsFailureAndRethrowsApiRequestException()
    {
        var handler = new StubHttpMessageHandler((_, _) => Task.FromResult(JsonResponse(HttpStatusCode.TooManyRequests, new
        {
            ok = false,
            error_code = 429,
            description = "Too Many Requests: retry later"
        })));
        var logService = new RecordingMessageLogService();
        var sender = CreateSender(handler, logService);

        var ex = await Assert.ThrowsAsync<ApiRequestException>(() =>
            sender.SendTextAsync(1004, "hello", CancellationToken.None));

        Assert.Equal(429, ex.ErrorCode);
        var log = Assert.Single(logService.TextLogs);
        Assert.Null(log.SentMessage);
        Assert.Same(ex, log.Error);
    }

    [Fact]
    public async Task SendTextAsync_WhenCancelledByCaller_RethrowsWithoutLogging()
    {
        var handler = new StubHttpMessageHandler((_, ct) =>
        {
            ct.ThrowIfCancellationRequested();
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
        });
        var logService = new RecordingMessageLogService();
        var sender = CreateSender(handler, logService);

        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            sender.SendTextAsync(1005, "hello", cts.Token));

        Assert.Empty(logService.TextLogs);
    }

    [Fact]
    public async Task SendTextAsync_WhenTimeoutOccursWithoutCallerCancellation_LogsFailureAndRethrows()
    {
        var handler = new StubHttpMessageHandler((_, _) =>
            throw new TaskCanceledException("Simulated HTTP client timeout"));
        var logService = new RecordingMessageLogService();
        var sender = CreateSender(handler, logService);

        await Assert.ThrowsAnyAsync<Exception>(() =>
            sender.SendTextAsync(1006, "hello", CancellationToken.None));

        var log = Assert.Single(logService.TextLogs);
        Assert.Null(log.SentMessage);
        Assert.NotNull(log.Error);
    }

    [Fact]
    public async Task SendPhotoAsync_Success_UploadsFileAndLogsOutgoingPhoto()
    {
        var imagePath = Path.Combine(_tempDir, "starry_night.jpg");
        var expectedBytes = new byte[] { 0xFF, 0xD8, 0xFF, 0xE0, 0x01, 0x02 };
        await File.WriteAllBytesAsync(imagePath, expectedBytes);

        string? capturedMethod = null;
        string? capturedChatId = null;
        string? capturedFileName = null;
        byte[]? capturedBytes = null;

        var handler = new StubHttpMessageHandler(async (req, ct) =>
        {
            capturedMethod = req.RequestUri?.AbsolutePath.Split('/').LastOrDefault();
            var multipart = Assert.IsType<MultipartFormDataContent>(req.Content);
            foreach (var part in multipart)
            {
                var cd = part.Headers.ContentDisposition;
                var name = cd?.Name?.Trim('"');
                if (name == "chat_id")
                {
                    capturedChatId = await part.ReadAsStringAsync(ct);
                }
                else if (name == "photo" || cd?.FileName is not null || cd?.FileNameStar is not null)
                {
                    capturedFileName = cd?.FileName?.Trim('"') ?? cd?.FileNameStar;
                    capturedBytes = await part.ReadAsByteArrayAsync(ct);
                }
            }

            return JsonResponse(HttpStatusCode.OK, new
            {
                ok = true,
                result = new
                {
                    message_id = 77,
                    date = 1700000000,
                    chat = new { id = 2001L, type = "private" }
                }
            });
        });

        var logService = new RecordingMessageLogService();
        var sender = CreateSender(handler, logService);
        using var cts = new CancellationTokenSource();

        await sender.SendPhotoAsync(2001, imagePath, cts.Token);

        Assert.Equal("sendPhoto", capturedMethod);
        Assert.Equal("2001", capturedChatId);
        Assert.Equal("starry_night.jpg", capturedFileName);
        Assert.Equal(expectedBytes, capturedBytes);

        var log = Assert.Single(logService.PhotoLogs);
        Assert.Equal(2001L, log.ChatId);
        Assert.Equal(imagePath, log.ImagePath);
        Assert.NotNull(log.SentMessage);
        Assert.Equal(77, log.SentMessage.MessageId);
        Assert.Null(log.Error);
        Assert.Equal(CancellationToken.None, log.CancellationToken);
    }

    [Fact]
    public async Task SendPhotoAsync_WhenImageFileMissing_LogsFailureAndThrowsFileNotFoundException()
    {
        var handler = new StubHttpMessageHandler((_, _) =>
            throw new InvalidOperationException("HTTP should not be called when file is missing"));
        var logService = new RecordingMessageLogService();
        var sender = CreateSender(handler, logService);
        var missingPath = Path.Combine(_tempDir, "missing.jpg");

        var ex = await Assert.ThrowsAsync<FileNotFoundException>(() =>
            sender.SendPhotoAsync(2002, missingPath, CancellationToken.None));

        var log = Assert.Single(logService.PhotoLogs);
        Assert.Equal(2002L, log.ChatId);
        Assert.Equal(missingPath, log.ImagePath);
        Assert.Null(log.SentMessage);
        Assert.Same(ex, log.Error);
    }

    [Fact]
    public async Task SendPhotoAsync_WhenApiReturns403_LogsFailureAndThrowsBotBlockedByUserException()
    {
        var imagePath = Path.Combine(_tempDir, "blocked.jpg");
        await File.WriteAllBytesAsync(imagePath, [1, 2, 3]);

        var handler = new StubHttpMessageHandler((_, _) => Task.FromResult(ForbiddenResponse()));
        var logService = new RecordingMessageLogService();
        var sender = CreateSender(handler, logService);

        var ex = await Assert.ThrowsAsync<BotBlockedByUserException>(() =>
            sender.SendPhotoAsync(2003, imagePath, CancellationToken.None));

        Assert.IsType<ApiRequestException>(ex.InnerException);
        var log = Assert.Single(logService.PhotoLogs);
        Assert.Null(log.SentMessage);
        Assert.Same(ex.InnerException, log.Error);
    }

    [Fact]
    public async Task SendPhotoAsync_WhenCancelledByCaller_RethrowsWithoutLogging()
    {
        var imagePath = Path.Combine(_tempDir, "cancel.jpg");
        await File.WriteAllBytesAsync(imagePath, [1, 2, 3]);

        var handler = new StubHttpMessageHandler((_, ct) =>
        {
            ct.ThrowIfCancellationRequested();
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
        });
        var logService = new RecordingMessageLogService();
        var sender = CreateSender(handler, logService);

        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            sender.SendPhotoAsync(2004, imagePath, cts.Token));

        Assert.Empty(logService.PhotoLogs);
    }

    [Fact]
    public async Task SendQuizPollAsync_Success_SendsQuizPollReturnsPollIdAndLogs()
    {
        string? capturedMethod = null;
        string? capturedBody = null;
        var handler = new StubHttpMessageHandler(async (req, ct) =>
        {
            capturedMethod = req.RequestUri?.AbsolutePath.Split('/').LastOrDefault();
            capturedBody = await req.Content!.ReadAsStringAsync(ct);
            return JsonResponse(HttpStatusCode.OK, new
            {
                ok = true,
                result = new
                {
                    message_id = 91,
                    date = 1700000000,
                    chat = new { id = 3001L, type = "private" },
                    poll = new
                    {
                        id = "poll-xyz-123",
                        question = "Кто автор?",
                        options = new[]
                        {
                            new { text = "Моне", voter_count = 0 },
                            new { text = "Ван Гог", voter_count = 0 }
                        },
                        total_voter_count = 0,
                        is_closed = false,
                        is_anonymous = false,
                        type = "quiz",
                        allows_multiple_answers = false
                    }
                }
            });
        });

        var logService = new RecordingMessageLogService();
        var sender = CreateSender(handler, logService);
        var quiz = new QuizQuestion
        {
            Question = "Кто автор?",
            Options = ["Моне", "Ван Гог"],
            CorrectOptionId = 1
        };

        using var cts = new CancellationTokenSource();
        var pollId = await sender.SendQuizPollAsync(3001, quiz, cts.Token);

        Assert.Equal("poll-xyz-123", pollId);
        Assert.Equal("sendPoll", capturedMethod);
        Assert.NotNull(capturedBody);

        using var doc = JsonDocument.Parse(capturedBody);
        var root = doc.RootElement;
        Assert.Equal(3001L, root.GetProperty("chat_id").GetInt64());
        Assert.Equal("Кто автор?", root.GetProperty("question").GetString());
        Assert.False(root.GetProperty("is_anonymous").GetBoolean());
        Assert.Equal("quiz", root.GetProperty("type").GetString());

        var sentOptions = root.GetProperty("options")
            .EnumerateArray()
            .Select(o => o.GetProperty("text").GetString() ?? string.Empty)
            .ToArray();
        Assert.Equal(["Моне", "Ван Гог"], sentOptions);

        var correctId = root.TryGetProperty("correct_option_id", out var single)
            ? single.GetInt32()
            : root.GetProperty("correct_option_ids")[0].GetInt32();
        Assert.Equal(1, correctId);

        var log = Assert.Single(logService.QuizPollLogs);
        Assert.Equal(3001L, log.ChatId);
        Assert.Same(quiz, log.Quiz);
        Assert.NotNull(log.SentMessage);
        Assert.Equal("poll-xyz-123", log.SentMessage.Poll?.Id);
        Assert.Null(log.Error);
        Assert.Equal(CancellationToken.None, log.CancellationToken);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SendQuizPollAsync_WhenTelegramOmitsOrReturnsEmptyPollId_LogsFailureAndThrowsInvalidOperationException(
        bool includeEmptyPollObject)
    {
        var handler = new StubHttpMessageHandler((_, _) =>
        {
            object result = includeEmptyPollObject
                ? new
                {
                    message_id = 92,
                    date = 1700000000,
                    chat = new { id = 3002L, type = "private" },
                    poll = new
                    {
                        id = "",
                        question = "q?",
                        options = new[] { new { text = "A", voter_count = 0 } },
                        total_voter_count = 0,
                        is_closed = false,
                        is_anonymous = false,
                        type = "quiz",
                        allows_multiple_answers = false
                    }
                }
                : new
                {
                    message_id = 92,
                    date = 1700000000,
                    chat = new { id = 3002L, type = "private" }
                };

            return Task.FromResult(JsonResponse(HttpStatusCode.OK, new { ok = true, result }));
        });

        var logService = new RecordingMessageLogService();
        var sender = CreateSender(handler, logService);
        var quiz = new QuizQuestion { Question = "q?", Options = ["A", "B"], CorrectOptionId = 0 };

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            sender.SendQuizPollAsync(3002, quiz, CancellationToken.None));

        Assert.Contains("Poll.Id", ex.Message);
        var log = Assert.Single(logService.QuizPollLogs);
        Assert.Null(log.SentMessage);
        Assert.Same(ex, log.Error);
    }

    [Fact]
    public async Task SendQuizPollAsync_WhenApiReturns403_LogsFailureAndThrowsBotBlockedByUserException()
    {
        var handler = new StubHttpMessageHandler((_, _) => Task.FromResult(ForbiddenResponse()));
        var logService = new RecordingMessageLogService();
        var sender = CreateSender(handler, logService);
        var quiz = new QuizQuestion { Question = "q?", Options = ["A", "B"], CorrectOptionId = 0 };

        var ex = await Assert.ThrowsAsync<BotBlockedByUserException>(() =>
            sender.SendQuizPollAsync(3003, quiz, CancellationToken.None));

        Assert.IsType<ApiRequestException>(ex.InnerException);
        var log = Assert.Single(logService.QuizPollLogs);
        Assert.Null(log.SentMessage);
        Assert.Same(ex.InnerException, log.Error);
    }

    [Fact]
    public async Task SendQuizPollAsync_WhenCancelledByCaller_RethrowsWithoutLogging()
    {
        var handler = new StubHttpMessageHandler((_, ct) =>
        {
            ct.ThrowIfCancellationRequested();
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
        });
        var logService = new RecordingMessageLogService();
        var sender = CreateSender(handler, logService);
        var quiz = new QuizQuestion { Question = "q?", Options = ["A", "B"], CorrectOptionId = 0 };

        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            sender.SendQuizPollAsync(3004, quiz, cts.Token));

        Assert.Empty(logService.QuizPollLogs);
    }

    private static TelegramBotSender CreateSender(
        HttpMessageHandler handler,
        IMessageLogService messageLogService)
    {
        var httpClient = new HttpClient(handler);
        var botClient = new TelegramBotClient(new TelegramBotClientOptions("123456:TEST_TOKEN"), httpClient);
        return new TelegramBotSender(botClient, messageLogService);
    }

    private static HttpResponseMessage ForbiddenResponse() =>
        JsonResponse(HttpStatusCode.Forbidden, new
        {
            ok = false,
            error_code = 403,
            description = "Forbidden: bot was blocked by the user"
        });

    private static HttpResponseMessage JsonResponse(HttpStatusCode statusCode, object payload) =>
        new(statusCode)
        {
            Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json")
        };

    private sealed class StubHttpMessageHandler(
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> handler) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken) =>
            handler(request, cancellationToken);
    }

    private sealed class RecordingMessageLogService : IMessageLogService
    {
        public List<(long ChatId, string Text, Message? SentMessage, Exception? Error, CancellationToken CancellationToken)> TextLogs { get; } = [];
        public List<(long ChatId, string ImagePath, Message? SentMessage, Exception? Error, CancellationToken CancellationToken)> PhotoLogs { get; } = [];
        public List<(long ChatId, QuizQuestion Quiz, Message? SentMessage, Exception? Error, CancellationToken CancellationToken)> QuizPollLogs { get; } = [];

        public Task LogIncomingMessageAsync(int updateId, Message message, CancellationToken cancellationToken) =>
            Task.CompletedTask;

        public Task LogOutgoingTextAsync(
            long chatId,
            string text,
            Message? sentMessage,
            Exception? error,
            CancellationToken cancellationToken)
        {
            TextLogs.Add((chatId, text, sentMessage, error, cancellationToken));
            return Task.CompletedTask;
        }

        public Task LogOutgoingPhotoAsync(
            long chatId,
            string imagePath,
            Message? sentMessage,
            Exception? error,
            CancellationToken cancellationToken)
        {
            PhotoLogs.Add((chatId, imagePath, sentMessage, error, cancellationToken));
            return Task.CompletedTask;
        }

        public Task LogOutgoingQuizPollAsync(
            long chatId,
            QuizQuestion quiz,
            Message? sentMessage,
            Exception? error,
            CancellationToken cancellationToken)
        {
            QuizPollLogs.Add((chatId, quiz, sentMessage, error, cancellationToken));
            return Task.CompletedTask;
        }
    }
}
