using Microsoft.Extensions.Options;
using PictureOfTheDay.Bot.Options;

namespace PictureOfTheDay.Bot.Services;

public interface IScheduleClock
{
    (DateOnly Today, TimeOnly CurrentTime) GetLocalNow();
}

/// <summary>
/// Provides current date and time in the configured <see cref="ScheduleOptions.TimeZoneId"/>.
/// </summary>
public sealed class ScheduleClock : IScheduleClock
{
    private readonly TimeProvider _timeProvider;
    private readonly TimeZoneInfo _timeZone;

    public ScheduleClock(TimeProvider timeProvider, IOptions<ScheduleOptions> options)
    {
        _timeProvider = timeProvider;
        _timeZone = TimeZoneInfo.FindSystemTimeZoneById(options.Value.TimeZoneId);
    }

    public (DateOnly Today, TimeOnly CurrentTime) GetLocalNow()
    {
        var localNow = TimeZoneInfo.ConvertTime(_timeProvider.GetUtcNow(), _timeZone);
        return (DateOnly.FromDateTime(localNow.DateTime), TimeOnly.FromDateTime(localNow.DateTime));
    }
}
