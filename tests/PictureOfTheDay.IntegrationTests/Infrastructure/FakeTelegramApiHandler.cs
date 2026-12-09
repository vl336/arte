using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using Telegram.Bot.Types;

namespace PictureOfTheDay.IntegrationTests.Infrastructure;

public sealed class FakeTelegramApiHandler : HttpMessageHandler
{
    private static readonly JsonSerializerOptions SnakeCaseJson = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower
    };

    private readonly Channel<Update> _incomingUpdates = Channel.CreateUnbounded<Update>();
    private readonly ConcurrentDictionary<int, TaskCompletionSource> _processedWaiters = new();
    private readonly ConcurrentDictionary<long, bool> _blockedChats = new();
    private readonly ConcurrentDictionary<string, ConcurrentQueue<HttpStatusCode>> _forcedFailures = new(StringComparer.OrdinalIgnoreCase);
    private readonly TaskCompletionSource _commandsRegisteredTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);

    private readonly Lock _recordsLock = new();
    private readonly List<RecordedBotCommand> _registeredCommands = [];
    private readonly List<RecordedTextMessage> _sentMessages = [];
    private readonly List<RecordedPhoto> _sentPhotos = [];
    private readonly List<RecordedPoll> _sentPolls = [];

    private int _nextUpdateId;
    private int _nextMessageId;
    private int _nextPollId;
    private int _failedCallsCount;

    public int FailedCallsCount => Volatile.Read(ref _failedCallsCount);

    public IReadOnlyList<RecordedBotCommand> RegisteredCommands
    {
        get
        {
            lock (_recordsLock)
            {
                return _registeredCommands.ToArray();
            }
        }
    }

    public ChatTelegramLog ForChat(long chatId) => new(this, chatId);

    public IReadOnlyList<RecordedTextMessage> GetMessages(long chatId)
    {
        lock (_recordsLock)
        {
            return _sentMessages.Where(m => m.ChatId == chatId).ToArray();
        }
    }

    public IReadOnlyList<RecordedPhoto> GetPhotos(long chatId)
    {
        lock (_recordsLock)
        {
            return _sentPhotos.Where(p => p.ChatId == chatId).ToArray();
        }
    }

    public IReadOnlyList<RecordedPoll> GetPolls(long chatId)
    {
        lock (_recordsLock)
        {
            return _sentPolls.Where(p => p.ChatId == chatId).ToArray();
        }
    }

    public void SimulateBlockedForChat(long chatId) => _blockedChats[chatId] = true;

    public void UnblockForChat(long chatId) => _blockedChats.TryRemove(chatId, out _);

    public void FailNextCall(string method, HttpStatusCode statusCode = HttpStatusCode.InternalServerError)
    {
        var queue = _forcedFailures.GetOrAdd(method, static _ => new ConcurrentQueue<HttpStatusCode>());
        queue.Enqueue(statusCode);
    }

    public async Task WaitForCommandsRegisteredAsync(TimeSpan timeout)
    {
        using var cts = new CancellationTokenSource(timeout);
        await _commandsRegisteredTcs.Task.WaitAsync(cts.Token);
    }

    public async Task EnqueueUpdateAndWaitProcessedAsync(Update update, TimeSpan timeout)
    {
        var updateId = Interlocked.Increment(ref _nextUpdateId);
        update.Id = updateId;

        var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _processedWaiters[updateId] = tcs;

        try
        {
            await _incomingUpdates.Writer.WriteAsync(update);

            using var cts = new CancellationTokenSource(timeout);
            await tcs.Task.WaitAsync(cts.Token);
        }
        finally
        {
            _processedWaiters.TryRemove(updateId, out _);
        }
    }

    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        var method = request.RequestUri?.AbsolutePath.Split('/').LastOrDefault() ?? string.Empty;

        if (_forcedFailures.TryGetValue(method, out var queue) && queue.TryDequeue(out var forcedStatus))
        {
            Interlocked.Increment(ref _failedCallsCount);
            return JsonResponse(forcedStatus, new
            {
                ok = false,
                error_code = (int)forcedStatus,
                description = $"Simulated {forcedStatus} error"
            });
        }

        return method switch
        {
            "getMe" => JsonResponse(HttpStatusCode.OK, new
            {
                ok = true,
                result = new { id = 999999L, is_bot = true, first_name = "PictureOfTheDayBot", username = "potd_test_bot" }
            }),
            "setMyCommands" => await HandleSetMyCommandsAsync(request, cancellationToken),
            "getUpdates" => await HandleGetUpdatesAsync(request, cancellationToken),
            "sendMessage" => await HandleSendMessageAsync(request, cancellationToken),
            "sendPhoto" => await HandleSendPhotoAsync(request, cancellationToken),
            "sendPoll" => await HandleSendPollAsync(request, cancellationToken),
            _ => JsonResponse(HttpStatusCode.OK, new { ok = true, result = true })
        };
    }

    private async Task<HttpResponseMessage> HandleSetMyCommandsAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        var body = await request.Content!.ReadAsStringAsync(cancellationToken);
        using var doc = JsonDocument.Parse(body);

        if (doc.RootElement.TryGetProperty("commands", out var commandsEl))
        {
            lock (_recordsLock)
            {
                _registeredCommands.Clear();
                foreach (var cmd in commandsEl.EnumerateArray())
                {
                    _registeredCommands.Add(new RecordedBotCommand(
                        cmd.GetProperty("command").GetString() ?? string.Empty,
                        cmd.GetProperty("description").GetString() ?? string.Empty));
                }
            }
        }

        _commandsRegisteredTcs.TrySetResult();
        return JsonResponse(HttpStatusCode.OK, new { ok = true, result = true });
    }

    private async Task<HttpResponseMessage> HandleGetUpdatesAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        var body = request.Content is not null
            ? await request.Content.ReadAsStringAsync(cancellationToken)
            : "{}";

        long offset = 0;
        if (!string.IsNullOrWhiteSpace(body))
        {
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.TryGetProperty("offset", out var offsetEl) && offsetEl.TryGetInt64(out var parsedOffset))
            {
                offset = parsedOffset;
            }
        }

        // Resolve waiters for updates whose offset has been acknowledged by the polling loop.
        foreach (var kvp in _processedWaiters)
        {
            if (offset > kvp.Key && _processedWaiters.TryRemove(kvp.Key, out var tcs))
            {
                tcs.TrySetResult();
            }
        }

        if (!_incomingUpdates.Reader.TryRead(out var update))
        {
            await _incomingUpdates.Reader.WaitToReadAsync(cancellationToken);
            if (!_incomingUpdates.Reader.TryRead(out update))
            {
                return JsonResponse(HttpStatusCode.OK, new { ok = true, result = Array.Empty<object>() });
            }
        }

        var updates = new List<Update> { update };
        while (_incomingUpdates.Reader.TryRead(out var extra))
        {
            updates.Add(extra);
        }

        return JsonResponse(HttpStatusCode.OK, new { ok = true, result = updates });
    }

    private async Task<HttpResponseMessage> HandleSendMessageAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        var body = await request.Content!.ReadAsStringAsync(cancellationToken);
        using var doc = JsonDocument.Parse(body);
        var chatId = doc.RootElement.GetProperty("chat_id").GetInt64();
        var text = doc.RootElement.GetProperty("text").GetString() ?? string.Empty;
        var parseMode = doc.RootElement.TryGetProperty("parse_mode", out var parseModeProp)
            ? parseModeProp.GetString()
            : null;

        if (_blockedChats.ContainsKey(chatId))
        {
            return BlockedResponse();
        }

        lock (_recordsLock)
        {
            _sentMessages.Add(new RecordedTextMessage(chatId, text, parseMode));
        }

        var messageId = Interlocked.Increment(ref _nextMessageId);
        return JsonResponse(HttpStatusCode.OK, new
        {
            ok = true,
            result = new
            {
                message_id = messageId,
                date = 1700000000,
                chat = new { id = chatId, type = "private" },
                text
            }
        });
    }

    private async Task<HttpResponseMessage> HandleSendPhotoAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        long chatId = 0;
        string fileName = string.Empty;
        byte[] photoBytes = [];

        if (request.Content is MultipartFormDataContent multipart)
        {
            foreach (var part in multipart)
            {
                var cd = part.Headers.ContentDisposition;
                var name = cd?.Name?.Trim('"');
                if (name == "chat_id")
                {
                    var val = await part.ReadAsStringAsync(cancellationToken);
                    chatId = long.Parse(val);
                }
                else if (name == "photo" || cd?.FileName is not null || cd?.FileNameStar is not null)
                {
                    fileName = cd?.FileName?.Trim('"') ?? cd?.FileNameStar ?? name ?? string.Empty;
                    photoBytes = await part.ReadAsByteArrayAsync(cancellationToken);
                }
            }
        }

        if (_blockedChats.ContainsKey(chatId))
        {
            return BlockedResponse();
        }

        lock (_recordsLock)
        {
            _sentPhotos.Add(new RecordedPhoto(chatId, fileName, photoBytes.Length));
        }

        var messageId = Interlocked.Increment(ref _nextMessageId);
        return JsonResponse(HttpStatusCode.OK, new
        {
            ok = true,
            result = new
            {
                message_id = messageId,
                date = 1700000000,
                chat = new { id = chatId, type = "private" }
            }
        });
    }

    private async Task<HttpResponseMessage> HandleSendPollAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        var body = await request.Content!.ReadAsStringAsync(cancellationToken);
        using var doc = JsonDocument.Parse(body);
        var root = doc.RootElement;

        var chatId = root.GetProperty("chat_id").GetInt64();
        var question = root.GetProperty("question").GetString() ?? string.Empty;
        var explanation = root.TryGetProperty("explanation", out var expEl) ? expEl.GetString() : null;

        var options = new List<string>();
        if (root.TryGetProperty("options", out var optionsEl))
        {
            foreach (var opt in optionsEl.EnumerateArray())
            {
                var optText = opt.ValueKind == JsonValueKind.Object && opt.TryGetProperty("text", out var textEl)
                    ? textEl.GetString() ?? string.Empty
                    : opt.GetString() ?? string.Empty;
                options.Add(optText);
            }
        }

        int correctOptionId = 0;
        if (root.TryGetProperty("correct_option_id", out var correctEl))
        {
            correctOptionId = correctEl.GetInt32();
        }
        else if (root.TryGetProperty("correct_option_ids", out var correctIdsEl) &&
                 correctIdsEl.ValueKind == JsonValueKind.Array &&
                 correctIdsEl.GetArrayLength() > 0)
        {
            correctOptionId = correctIdsEl[0].GetInt32();
        }

        if (_blockedChats.ContainsKey(chatId))
        {
            return BlockedResponse();
        }

        var pollId = $"poll-{Interlocked.Increment(ref _nextPollId)}";
        lock (_recordsLock)
        {
            _sentPolls.Add(new RecordedPoll(chatId, pollId, question, options, correctOptionId, explanation));
        }

        var messageId = Interlocked.Increment(ref _nextMessageId);
        return JsonResponse(HttpStatusCode.OK, new
        {
            ok = true,
            result = new
            {
                message_id = messageId,
                date = 1700000000,
                chat = new { id = chatId, type = "private" },
                poll = new
                {
                    id = pollId,
                    question,
                    options = options.Select(o => new { text = o, voter_count = 0 }).ToArray(),
                    total_voter_count = 0,
                    is_closed = false,
                    is_anonymous = false,
                    type = "quiz",
                    allows_multiple_answers = false,
                    correct_option_id = correctOptionId,
                    explanation
                }
            }
        });
    }

    private static HttpResponseMessage BlockedResponse() =>
        JsonResponse(HttpStatusCode.Forbidden, new
        {
            ok = false,
            error_code = 403,
            description = "Forbidden: bot was blocked by the user"
        });

    private static HttpResponseMessage JsonResponse(HttpStatusCode statusCode, object payload)
    {
        var json = JsonSerializer.Serialize(payload, SnakeCaseJson);
        return new HttpResponseMessage(statusCode)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json")
        };
    }
}

public sealed record RecordedBotCommand(string Command, string Description);
public sealed record RecordedTextMessage(long ChatId, string Text, string? ParseMode = null);
public sealed record RecordedPhoto(long ChatId, string FileName, int ByteLength);
public sealed record RecordedPoll(
    long ChatId,
    string PollId,
    string Question,
    IReadOnlyList<string> Options,
    int CorrectOptionId,
    string? Explanation);

public sealed class ChatTelegramLog(FakeTelegramApiHandler handler, long chatId)
{
    public IReadOnlyList<RecordedTextMessage> Messages => handler.GetMessages(chatId);
    public IReadOnlyList<RecordedPhoto> Photos => handler.GetPhotos(chatId);
    public IReadOnlyList<RecordedPoll> Polls => handler.GetPolls(chatId);
    public string? LastMessageText => Messages.LastOrDefault()?.Text;
}
