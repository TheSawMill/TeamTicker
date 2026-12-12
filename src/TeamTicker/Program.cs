using TeamTicker.Configuration;
using TeamTicker.Models;
using TeamTicker.Services;

namespace TeamTicker;

internal static class Program
{
    public static async Task<int> Main(string[] args)
    {
        // Simple arg parsing (no external deps)
        var opts = Args.Parse(args);

        if (opts.ShowHelp)
        {
            PrintHelp();
            return 0;
        }

        var configPath = opts.ConfigPath ?? Path.Combine(AppContext.BaseDirectory, "config", "config.json");
        // Also look relative to CWD
        if (!File.Exists(configPath))
        {
            var cwdPath = Path.Combine(Directory.GetCurrentDirectory(), "config", "config.json");
            if (File.Exists(cwdPath)) configPath = cwdPath;
        }

        if (opts.Command == "init")
        {
            var target = opts.ConfigPath ?? Path.Combine(Directory.GetCurrentDirectory(), "config", "config.json");
            ConfigStore.WriteSample(target);
            Console.WriteLine($"Sample config written to: {target}");
            Console.WriteLine("Edit it with your phone number, teams, and SMS provider, then run:");
            Console.WriteLine("  dotnet run -- --config config/config.json");
            return 0;
        }

        if (!File.Exists(configPath))
        {
            Console.Error.WriteLine($"Config not found: {configPath}");
            Console.Error.WriteLine("Run with `init` to create a sample config:");
            Console.Error.WriteLine("  dotnet run -- init");
            return 1;
        }

        var config = ConfigStore.Load(configPath);
        using var http = new HttpClient();
        http.DefaultRequestHeaders.UserAgent.ParseAdd("TeamTicker/1.0 (+https://github.com/millhouse/team-ticker)");
        http.Timeout = TimeSpan.FromSeconds(20);

        var espn = new EspnClient(http);
        var reporter = new ReportBuilder(espn);
        var renderer = new Rendering.TextCardRenderer();
        var sms = SmsSenderFactory.Create(config.Sms);

        async Task RunOnceAsync(bool forceSend)
        {
            var now = DateTimeOffset.Now;
            Console.WriteLine($"[{now:yyyy-MM-dd HH:mm:ss}] Building reports...");
            foreach (var user in config.Users.Where(u => u.Enabled))
            {
                if (user.Teams.Count == 0)
                {
                    Console.WriteLine($"  Skipping {user.Name}: no teams configured.");
                    continue;
                }

                var reports = new List<TeamReport>();
                foreach (var team in user.Teams)
                {
                    try
                    {
                        var report = await reporter.BuildAsync(team, now);
                        reports.Add(report);
                        Console.WriteLine($"  ✓ {report.TeamName} ({report.Record})");
                    }
                    catch (Exception ex)
                    {
                        Console.Error.WriteLine($"  ! Failed to fetch {team.League}/{team.TeamId}: {ex.Message}");
                        reports.Add(new TeamReport
                        {
                            TeamName = team.DisplayName ?? $"{team.League.ToUpperInvariant()} {team.TeamId}",
                            League = team.League,
                            Sport = team.Sport,
                            Record = "?",
                            PlayoffNotes = { $"Could not fetch data: {ex.Message}" }
                        });
                    }
                }

                // Filter out teams that are clearly out of season (e.g. MLB in winter) unless forced.
                var activeReports = reports.Where(r => !r.IsClearlyOutOfSeason(now)).ToList();
                var offseason = reports.Where(r => r.IsClearlyOutOfSeason(now)).Select(r => r.TeamName).ToList();
                if (offseason.Count > 0)
                    Console.WriteLine($"  Skipping offseason team(s) for {user.Name}: {string.Join(", ", offseason)}");

                if (activeReports.Count == 0)
                {
                    Console.WriteLine($"  No in-season teams to report for {user.Name}. Skipping send.");
                    continue;
                }

                // Only send around game days (yesterday/today or today/tomorrow) unless forced.
                var hasGameActivity = activeReports.Any(r => r.HasGameActivityAround(now, daysBack: 1, daysAhead: 1));
                if (!forceSend && !hasGameActivity)
                {
                    Console.WriteLine($"  No recent/upcoming games for {user.Name}'s in-season teams (outside game window). Skipping send.");
                    Console.WriteLine("  Tip: use --force to send anyway.");
                    continue;
                }

                var message = renderer.Render(user.Name, activeReports, now);
                var smsMessage = (config.Sms?.Provider ?? "").Equals("email-gateway", StringComparison.OrdinalIgnoreCase)
                    ? renderer.Render(user.Name, activeReports, now, compact: true)
                    : message;
                Console.WriteLine();
                Console.WriteLine("----- MESSAGE PREVIEW -----");
                Console.WriteLine(message);
                Console.WriteLine("----- END PREVIEW -----");
                Console.WriteLine($"Message length: {message.Length} chars");

                // Also write HTML report
                var reportsDir = Path.Combine(Directory.GetCurrentDirectory(), "reports");
                Directory.CreateDirectory(reportsDir);
                var htmlPath = Path.Combine(reportsDir, $"report-{Slug(user.Name)}-{now:yyyyMMdd-HHmmss}.html");
                var html = Rendering.HtmlReportRenderer.Render(user.Name, activeReports, now);
                await File.WriteAllTextAsync(htmlPath, html);
                Console.WriteLine($"HTML report: {htmlPath}");

                if (opts.DryRun || (config.Sms?.Provider ?? "").Equals("console", StringComparison.OrdinalIgnoreCase))
                {
                    Console.WriteLine($"[dry-run] Would send to {user.Name} ({MaskPhone(user.Phone)}) via {config.Sms?.Provider ?? "console"}");
                    if (!string.IsNullOrWhiteSpace(user.Email))
                        Console.WriteLine($"[dry-run] Would also email report to {user.Email}");
                }
                else
                {
                    try
                    {
                        await sms.SendReportAsync(config, user, smsMessage, html, CancellationToken.None);
                        Console.WriteLine($"Sent to {user.Name} ({MaskPhone(user.Phone)})");
                    }
                    catch (Exception ex)
                    {
                        Console.Error.WriteLine($"Failed to send to {user.Name}: {ex.Message}");
                    }
                }
            }
        }

        if (opts.Command == "run-once" || opts.Once)
        {
            await RunOnceAsync(forceSend: opts.Force);
            return 0;
        }

        if (opts.Command == "send" || opts.SendNow)
        {
            await RunOnceAsync(forceSend: opts.Force);
            return 0;
        }

        if (opts.Command == "daemon")
        {
            Console.WriteLine("TeamTicker daemon started.");
            Console.WriteLine($"Schedule: daily at {config.SendHourLocal:D2}:{config.SendMinuteLocal:D2} ({config.TimeZone})");
            Console.WriteLine("Mode: sends only on game days (before/after games) and skips offseason teams.");
            Console.WriteLine("Press Ctrl+C to stop.");
            var scheduler = new DailyScheduler(config);
            using var cts = new CancellationTokenSource();
            Console.CancelKeyPress += (_, e) => { e.Cancel = true; cts.Cancel(); };
            await scheduler.RunAsync(() => RunOnceAsync(forceSend: false), cts.Token);
            return 0;
        }

        if (opts.Command == "watch" || opts.Command == "postgame")
        {
            var minutes = opts.WatchMinutes ?? 15;
            var configDir = Path.GetDirectoryName(Path.GetFullPath(configPath)) ?? Directory.GetCurrentDirectory();
            var statePath = Path.Combine(configDir, ".postgame-state.json");
            var state = new GameStateStore(statePath);
            var watcher = new PostGameWatcher(config, reporter, renderer, sms, state);
            using var cts = new CancellationTokenSource();
            Console.CancelKeyPress += (_, e) => { e.Cancel = true; cts.Cancel(); };
            if (opts.Once)
                await watcher.CheckOnceAsync(DateTimeOffset.Now, opts.DryRun, cts.Token);
            else
                await watcher.RunLoopAsync(TimeSpan.FromMinutes(minutes), opts.DryRun, cts.Token);
            return 0;
        }

        if (opts.Command == "web" || opts.Command == "serve")
        {
            return await TeamTicker.Web.WebDashboard.RunAsync(args, configPath);
        }

        // Default: run once (respect game window unless --force)
        await RunOnceAsync(forceSend: opts.Force);
        return 0;
    }

    private static void PrintHelp()
    {
        Console.WriteLine(@"TeamTicker - pro sports SMS reports

Usage:
  team-ticker [command] [options]

Commands:
  init                 Write a sample config to ./config/config.json
  run-once             Build and send (or print) reports once (default)
  send                 Same as run-once
  daemon               Run forever and check daily at the configured time
  watch                Poll for final scores and send post-game win/loss updates
  web                  Start local web dashboard (LAN)

Options:
  --config <path>      Path to config.json (default: ./config/config.json)
  --dry-run            Don't send SMS, just print the report
  --once               Run once and exit (same as run-once)
  --force              Send even if no team is in the game-day window
  --port <number>      Web UI port (default: 8787)
  --interval <min>     Watch poll interval in minutes (default: 15)
  --help, -h           Show this help

Behavior:
  - Teams that are clearly out of season are skipped automatically.
  - Reports are sent only around game days (yesterday/today game or today/tomorrow game).
  - Use --force to override the game-day window.

Examples:
  dotnet run -- init
  dotnet run -- --config config/config.json --dry-run --force
  dotnet run -- --config config/config.json run-once
  dotnet run -- --config config/config.json daemon
  dotnet run -- --config config/config.json watch --interval 15
  dotnet run -- --config config/config.json web --port 8787

Environment overrides (optional):
  TEAMTICKER_TWILIO_SID        Twilio Account SID
  TEAMTICKER_TWILIO_TOKEN      Twilio Auth Token
  TEAMTICKER_TWILIO_FROM       Twilio From number (+1...)
");
    }

    private static string MaskPhone(string phone)
    {
        if (string.IsNullOrWhiteSpace(phone)) return "(none)";
        var digits = new string(phone.Where(char.IsDigit).ToArray());
        if (digits.Length <= 4) return "****";
        return new string('*', digits.Length - 4) + digits[^4..];
    }

    private static string Slug(string name)
    {
        var chars = name.ToLowerInvariant().Select(c => char.IsLetterOrDigit(c) ? c : '-').ToArray();
        var s = new string(chars).Trim('-');
        while (s.Contains("--")) s = s.Replace("--", "-");
        return string.IsNullOrEmpty(s) ? "user" : s;
    }
}

internal sealed class Args
{
    public string? Command { get; set; }
    public string? ConfigPath { get; set; }
    public bool DryRun { get; set; }
    public bool Once { get; set; }
    public bool SendNow { get; set; }
    public bool Force { get; set; }
    public bool ShowHelp { get; set; }
    public int? WatchMinutes { get; set; }

    public static Args Parse(string[] args)
    {
        var a = new Args();
        for (int i = 0; i < args.Length; i++)
        {
            var arg = args[i];
            switch (arg)
            {
                case "--help":
                case "-h":
                    a.ShowHelp = true;
                    break;
                case "--dry-run":
                    a.DryRun = true;
                    break;
                case "--once":
                    a.Once = true;
                    break;
                case "--force":
                    a.Force = true;
                    break;
                case "--config":
                    if (i + 1 < args.Length) a.ConfigPath = args[++i];
                    break;
                case "--interval":
                    if (i + 1 < args.Length && int.TryParse(args[++i], out var mins)) a.WatchMinutes = mins;
                    break;
                case "init":
                case "run-once":
                case "send":
                case "daemon":
                case "watch":
                case "postgame":
                case "web":
                case "serve":
                    a.Command = arg;
                    if (arg == "run-once") a.Once = true;
                    if (arg == "send") a.SendNow = true;
                    break;
                default:
                    // allow positional config path for convenience
                    if (arg.EndsWith(".json", StringComparison.OrdinalIgnoreCase) && a.ConfigPath == null)
                        a.ConfigPath = arg;
                    break;
            }
        }
        return a;
    }
}
