using TeamTicker.Models;

namespace TeamTicker.Services;

/// <summary>
/// Simple in-process scheduler that runs a job once per day at a configured local time.
/// Intended to be run under systemd or as a long-lived process.
/// </summary>
public sealed class DailyScheduler
{
    private readonly AppConfig _config;

    public DailyScheduler(AppConfig config)
    {
        _config = config;
    }

    public async Task RunAsync(Func<Task> job, CancellationToken ct)
    {
        // Run once on start? No - be predictable. Wait for next scheduled time.
        // But if the user wants an immediate run they can use run-once.
        while (!ct.IsCancellationRequested)
        {
            var now = DateTimeOffset.Now;
            var next = NextRun(now);
            var delay = next - now;
            if (delay < TimeSpan.Zero) delay = TimeSpan.Zero;
            Console.WriteLine($"Next run scheduled at {next:yyyy-MM-dd HH:mm:ss zzz} (in {FormatDelay(delay)}).");
            try
            {
                await Task.Delay(delay, ct);
            }
            catch (OperationCanceledException)
            {
                break;
            }

            if (ct.IsCancellationRequested) break;

            try
            {
                await job();
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"[scheduler] Job failed: {ex}");
            }

            // small guard to avoid tight loop
            await Task.Delay(TimeSpan.FromSeconds(30), ct).ContinueWith(_ => { });
        }
        Console.WriteLine("Scheduler stopped.");
    }

    private DateTimeOffset NextRun(DateTimeOffset now)
    {
        var tz = ResolveTimeZone(_config.TimeZone);
        var localNow = TimeZoneInfo.ConvertTime(now, tz);
        var targetLocal = new DateTime(localNow.Year, localNow.Month, localNow.Day,
            _config.SendHourLocal, _config.SendMinuteLocal, 0, DateTimeKind.Unspecified);

        if (localNow.DateTime >= targetLocal)
        {
            targetLocal = targetLocal.AddDays(1);
        }

        var offset = tz.GetUtcOffset(targetLocal);
        var target = new DateTimeOffset(targetLocal, offset);
        // convert back to local system offset for the delay calculation display consistency
        return target.ToLocalTime();
    }

    private static TimeZoneInfo ResolveTimeZone(string? id)
    {
        if (string.IsNullOrWhiteSpace(id)) return TimeZoneInfo.Local;
        try
        {
            return TimeZoneInfo.FindSystemTimeZoneById(id);
        }
        catch
        {
            // Try common Windows->IANA fallbacks
            return id switch
            {
                "Eastern Standard Time" => TryFind("America/New_York"),
                "Central Standard Time" => TryFind("America/Chicago"),
                "Pacific Standard Time" => TryFind("America/Los_Angeles"),
                _ => TimeZoneInfo.Local
            };
        }

        static TimeZoneInfo TryFind(string iana)
        {
            try { return TimeZoneInfo.FindSystemTimeZoneById(iana); }
            catch { return TimeZoneInfo.Local; }
        }
    }

    private static string FormatDelay(TimeSpan ts)
    {
        if (ts.TotalHours >= 1) return $"{(int)ts.TotalHours}h {ts.Minutes}m";
        if (ts.TotalMinutes >= 1) return $"{(int)ts.TotalMinutes}m {ts.Seconds}s";
        return $"{(int)ts.TotalSeconds}s";
    }
}
