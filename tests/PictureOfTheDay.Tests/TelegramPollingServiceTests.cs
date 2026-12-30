using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using PictureOfTheDay.Bot.Services;
using Telegram.Bot;
using Telegram.Bot.Polling;
using Telegram.Bot.Types;

namespace PictureOfTheDay.Tests;

public sealed class TelegramPollingServiceTests
{
    [Fact]
    public async Task ExecuteAsync_RegistersExpectedCommandsInPrivateScopeAndStartsPolling()
    {
        var commandsRecorded = new List<(string Command, string Description)>();
        string? capturedScopeType = null;
        string[]? capturedAllowedUpdates = null;
        var pollingStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var handler = new StubHttpMessageHandler(async (req, ct) =>
        {
            var method = req.RequestUri?.AbsolutePath.Split('/').LastOrDefault();
            switch (method)
            {
                case "setMyCommands":
                {
                    var body = await req.Content!.ReadAsStringAsync(ct);
                    using var doc = JsonDocument.Parse(body);
                    foreach (var el in doc.RootElement.GetProperty("commands").EnumerateArray())
                    {
                        commandsRecorded.Add((
                            el.GetProperty("command").GetString() ?? string.Empty,
                            el.GetProperty("description").GetString() ?? string.Empty));
                    }

                    if (doc.RootElement.TryGetProperty("scope", out var scopeEl) &&
                        scopeEl.TryGetProperty("type", out var typeEl))
                    {
                        capturedScopeType = typeEl.GetString();
                    }

                    return JsonResponse(HttpStatusCode.OK, new { ok = true, result = true });
                }
                case "getUpdates":
                {
                    var body = req.Content is not null ? await req.Content.ReadAsStringAsync(ct) : "{}";
                    if (!string.IsNullOrWhiteSpace(body))
                    {
                        using var doc = JsonDocument.Parse(body);
                        if (doc.RootElement.TryGetProperty("allowed_updates", out var allowedEl))
                        {
                            capturedAllowedUpdates = allowedEl.EnumerateArray()
                                .Select(x => x.GetString() ?? string.Empty)
                                .ToArray();
                        }
                    }

                    pollingStarted.TrySetResult();
                    await Task.Delay(Timeout.InfiniteTimeSpan, ct);
                    return JsonResponse(HttpStatusCode.OK, new { ok = true, result = Array.Empty<object>() });
                }
                default:
                    return JsonResponse(HttpStatusCode.OK, new { ok = true, result = true });
            }
        });

        var updateHandler = new RecordingUpdateHandler();
        var service = CreateService(handler, updateHandler);

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        await service.StartAsync(cts.Token);
        await pollingStarted.Task.WaitAsync(cts.Token);
        await service.StopAsync(CancellationToken.None);

        Assert.Equal(
            ["start", "daily", "stats", "status", "stop", "help"],
            commandsRecorded.Select(c => c.Command).ToArray());
        Assert.All(commandsRecorded, c => Assert.False(string.IsNullOrWhiteSpace(c.Description)));
        Assert.Equal("all_private_chats", capturedScopeType);
        Assert.NotNull(capturedAllowedUpdates);
        Assert.Equal(["message", "poll_answer"], capturedAllowedUpdates);
    }

    [Fact]
    public async Task ExecuteAsync_WhenSetMyCommandsFails_StillStartsPolling()
    {
        var pollingStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var handler = new StubHttpMessageHandler(async (req, ct) =>
        {
            var method = req.RequestUri?.AbsolutePath.Split('/').LastOrDefault();
            if (method == "setMyCommands")
            {
                return JsonResponse(HttpStatusCode.InternalServerError, new
                {
                    ok = false,
                    error_code = 500,
                    description = "Temporary Telegram failure"
                });
            }

            if (method == "getUpdates")
            {
                pollingStarted.TrySetResult();
                await Task.Delay(Timeout.InfiniteTimeSpan, ct);
            }

            return JsonResponse(HttpStatusCode.OK, new { ok = true, result = true });
        });

        var service = CreateService(handler, new RecordingUpdateHandler());

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        await service.StartAsync(cts.Token);
        await pollingStarted.Task.WaitAsync(cts.Token);
        await service.StopAsync(CancellationToken.None);

        Assert.True(pollingStarted.Task.IsCompletedSuccessfully);
    }

    [Fact]
    public async Task ExecuteAsync_WhenCancelledDuringSetMyCommands_DoesNotStartPolling()
    {
        var setCommandsEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var getUpdatesCalled = false;

        var handler = new StubHttpMessageHandler(async (req, ct) =>
        {
            var method = req.RequestUri?.AbsolutePath.Split('/').LastOrDefault();
            if (method == "setMyCommands")
            {
                setCommandsEntered.TrySetResult();
                await Task.Delay(Timeout.InfiniteTimeSpan, ct);
            }

            if (method == "getUpdates")
            {
                getUpdatesCalled = true;
            }

            return JsonResponse(HttpStatusCode.OK, new { ok = true, result = true });
        });

        var service = CreateService(handler, new RecordingUpdateHandler());

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        await service.StartAsync(cts.Token);
        await setCommandsEntered.Task.WaitAsync(cts.Token);
        await service.StopAsync(CancellationToken.None);

        Assert.False(getUpdatesCalled);
    }

    [Fact]
    public async Task ExecuteAsync_DispatchesReceivedUpdateToUpdateHandler()
    {
        var updateHandled = new TaskCompletionSource<Update>(TaskCreationOptions.RunContinuationsAsynchronously);
        var getUpdatesCalls = 0;

        var handler = new StubHttpMessageHandler(async (req, ct) =>
        {
            var method = req.RequestUri?.AbsolutePath.Split('/').LastOrDefault();
            if (method == "setMyCommands")
            {
                return JsonResponse(HttpStatusCode.OK, new { ok = true, result = true });
            }

            if (method == "getUpdates")
            {
                if (Interlocked.Increment(ref getUpdatesCalls) == 1)
                {
                    return JsonResponse(HttpStatusCode.OK, new
                    {
                        ok = true,
                        result = new[]
                        {
                            new
                            {
                                update_id = 101,
                                message = new
                                {
                                    message_id = 12,
                                    date = 1700000000,
                                    chat = new { id = 500L, type = "private" },
                                    text = "/status"
                                }
                            }
                        }
                    });
                }

                await Task.Delay(Timeout.InfiniteTimeSpan, ct);
            }

            return JsonResponse(HttpStatusCode.OK, new { ok = true, result = true });
        });

        var updateHandler = new RecordingUpdateHandler(u => updateHandled.TrySetResult(u));
        var service = CreateService(handler, updateHandler);

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        await service.StartAsync(cts.Token);
        var received = await updateHandled.Task.WaitAsync(cts.Token);
        await service.StopAsync(CancellationToken.None);

        Assert.Equal(101, received.Id);
        Assert.Equal("/status", received.Message?.Text);
        Assert.Equal(500L, received.Message?.Chat.Id);
    }

    private static TelegramPollingService CreateService(
        HttpMessageHandler httpHandler,
        IUpdateHandler updateHandler)
    {
        var httpClient = new HttpClient(httpHandler);
        var botClient = new TelegramBotClient(new TelegramBotClientOptions("123456:TEST_TOKEN"), httpClient);
        return new TelegramPollingService(botClient, updateHandler, NullLogger<TelegramPollingService>.Instance);
    }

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

    private sealed class RecordingUpdateHandler(Action<Update>? onUpdate = null) : IUpdateHandler
    {
        public Task HandleUpdateAsync(ITelegramBotClient botClient, Update update, CancellationToken cancellationToken)
        {
            onUpdate?.Invoke(update);
            return Task.CompletedTask;
        }

        public Task HandleErrorAsync(
            ITelegramBotClient botClient,
            Exception exception,
            HandleErrorSource source,
            CancellationToken cancellationToken) =>
            Task.CompletedTask;
    }
}
