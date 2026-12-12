using TeamTicker.Configuration;
using TeamTicker.Models;

namespace TeamTicker.Services;

public sealed class PostGameWatcher
{
    private readonly AppConfig _config;
    private readonly ReportBuilder _reporter;
    private readonly Rendering.TextCardRenderer _renderer;
    private readonly ISmsSender _sms;
    private readonly GameStateStore _state;

    public PostGameWatcher(AppConfig config, ReportBuilder reporter, Rendering.TextCardRenderer renderer, ISmsSender sms, GameStateStore state)
    {
        _config = config;
        _reporter = reporter;
        _renderer = renderer;
        _sms = sms;
        _state = state;
    }

    public async Task<int> CheckOnceAsync(DateTimeOffset now, bool dryRun, CancellationToken ct)
    {
        int sent = 0;
        foreach (var user in _config.Users.Where(u => u.Enabled))
        {
            foreach (var team in user.Teams)
            {
                TeamReport report;
                try { report = await _reporter.BuildAsync(team, now, ct); }
                catch (Exception ex)
                {
                    Console.Error.WriteLine($"  ! postgame check failed {user.Name} {team.League}/{team.TeamId}: {ex.Message}");
                    continue;
                }

                if (report.IsClearlyOutOfSeason(now)) continue;
                var g = report.LastGame;
                if (g == null || !g.Final || string.IsNullOrWhiteSpace(g.EventId)) continue;

                // Only notify for games completed recently (last 2 days)
                var ageDays = (now.ToLocalTime().Date - g.Date.ToLocalTime().Date).TotalDays;
                if (ageDays < 0 || ageDays > 2) continue;

                if (_state.WasSent(user.Name, team.League, team.TeamId, g.EventId))
                    continue;

                var message = _renderer.RenderPostGame(user.Name, report, now, compact: (_config.Sms.Provider ?? "").Equals("email-gateway", StringComparison.OrdinalIgnoreCase));
                var full = _renderer.RenderPostGame(user.Name, report, now, compact: false);
                var html = Rendering.HtmlReportRenderer.Render(user.Name, new List<TeamReport> { report }, now);

                Console.WriteLine();
                Console.WriteLine("----- POSTGAME UPDATE -----");
                Console.WriteLine(full);
                Console.WriteLine("----- END -----");

                if (dryRun || (_config.Sms.Provider ?? "").Equals("console", StringComparison.OrdinalIgnoreCase))
                {
                    Console.WriteLine($"[dry-run] Would send postgame update to {user.Name} for {report.TeamName} ({g.EventId})");
                    if (!string.IsNullOrWhiteSpace(user.Email))
                        Console.WriteLine($"[dry-run] Would also email postgame report to {user.Email}");
                }
                else
                {
                    await _sms.SendReportAsync(_config, user, message, html, ct);
                    Console.WriteLine($"Sent postgame update to {user.Name} for {report.TeamName}.");
                }

                _state.MarkSent(user.Name, team.League, team.TeamId, g.EventId);
                _state.Save();
                sent++;
            }
        }
        return sent;
    }

    public async Task RunLoopAsync(TimeSpan interval, bool dryRun, CancellationToken ct)
    {
        Console.WriteLine($"Post-game watcher started. Poll interval: {interval.TotalMinutes:0} minutes.");
        while (!ct.IsCancellationRequested)
        {
            try
            {
                var now = DateTimeOffset.Now;
                Console.WriteLine($"[{now:yyyy-MM-dd HH:mm:ss}] Checking for completed games...");
                var sent = await CheckOnceAsync(now, dryRun, ct);
                if (sent == 0) Console.WriteLine("  No new post-game updates.");
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"[watch] Error: {ex.Message}");
            }

            try { await Task.Delay(interval, ct); }
            catch (OperationCanceledException) { break; }
        }
        Console.WriteLine("Post-game watcher stopped.");
    }
}
