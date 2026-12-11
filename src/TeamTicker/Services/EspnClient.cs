using System.Net;
using System.Text.Json;
using TeamTicker.Models;

namespace TeamTicker.Services;

/// <summary>
/// Lightweight ESPN public scoreboard/standings client. No API key required.
/// </summary>
public sealed class EspnClient
{
    private readonly HttpClient _http;
    private static readonly JsonSerializerOptions JsonOpts = new() { PropertyNameCaseInsensitive = true };

    public EspnClient(HttpClient http)
    {
        _http = http;
    }

    public async Task<TeamReport> GetTeamReportAsync(TeamConfig team, DateTimeOffset now, CancellationToken ct = default)
    {
        var sport = team.Sport.ToLowerInvariant();
        var league = team.League.ToLowerInvariant();
        var teamId = team.TeamId;

        var report = new TeamReport
        {
            Sport = sport,
            League = league,
            TeamName = team.DisplayName ?? teamId
        };

        // 1) Team core info (record, standing summary, next event)
        var teamUrl = $"https://site.api.espn.com/apis/site/v2/sports/{sport}/{league}/teams/{WebUtility.UrlEncode(teamId)}";
        using (var teamDoc = await GetJsonAsync(teamUrl, ct))
        {
            if (teamDoc != null) ParseTeamDoc(teamDoc.RootElement, report);
        }

        // 2) Schedule (for last night's / most recent completed game)
        var scheduleUrl = $"https://site.api.espn.com/apis/site/v2/sports/{sport}/{league}/teams/{WebUtility.UrlEncode(teamId)}/schedule";
        using (var schedDoc = await GetJsonAsync(scheduleUrl, ct))
        {
            if (schedDoc != null) ParseSchedule(schedDoc.RootElement, report, now);
        }

        // 3) Standings (for GB, seed, magic number context)
        var standingsUrl = $"https://site.api.espn.com/apis/v2/sports/{sport}/{league}/standings";
        using (var standDoc = await GetJsonAsync(standingsUrl, ct))
        {
            if (standDoc != null) ParseStandings(standDoc.RootElement, report);
        }

        // 4) Derive magic number / root-for / playoff notes
        EnrichPlayoffContext(report);

        return report;
    }

    private async Task<JsonDocument?> GetJsonAsync(string url, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        using var resp = await _http.SendAsync(req, ct);
        if (!resp.IsSuccessStatusCode) return null;
        var stream = await resp.Content.ReadAsStreamAsync(ct);
        return await JsonDocument.ParseAsync(stream, cancellationToken: ct);
    }

    private static void ParseTeamDoc(JsonElement root, TeamReport report)
    {
        if (!root.TryGetProperty("team", out var team)) return;

        report.TeamName = team.GetString("displayName") ?? report.TeamName;
        report.Abbreviation = team.GetString("abbreviation") ?? report.Abbreviation;
        report.StandingSummary = team.GetString("standingSummary") ?? report.StandingSummary;

        // record
        if (team.TryGetProperty("record", out var record) && record.TryGetProperty("items", out var items))
        {
            foreach (var item in items.EnumerateArray())
            {
                var type = item.GetString("type");
                var summary = item.GetString("summary");
                if (type == "total" && !string.IsNullOrEmpty(summary))
                {
                    report.Record = summary;
                    ParseRecordSummary(summary, report);
                }
                // stats can carry streak / playoffSeed / gamesBehind
                if (item.TryGetProperty("stats", out var stats))
                {
                    foreach (var s in stats.EnumerateArray())
                    {
                        var name = s.GetString("name");
                        if (name == "playoffSeed") report.PlayoffSeed = s.GetInt("value");
                        if (name == "gamesBehind")
                        {
                            report.GamesBehind = s.GetString("displayValue");
                            report.GamesBehindTenths = (int)Math.Round(s.GetDouble("value") * 10);
                        }
                        if (name == "streak") report.Streak = s.GetString("displayValue") ?? s.GetInt("value").ToString();
                    }
                }
            }
        }

        // next event
        if (team.TryGetProperty("nextEvent", out var nextEvents) && nextEvents.ValueKind == JsonValueKind.Array)
        {
            foreach (var ev in nextEvents.EnumerateArray())
            {
                var comp = ev.GetFirst("competitions");
                if (comp == null) continue;
                var info = ParseCompetition(comp.Value, report.Abbreviation, ev);
                if (info != null)
                {
                    report.NextGame = new GameInfo
                    {
                        Date = info.Date,
                        Opponent = info.Opponent,
                        OpponentAbbrev = info.OpponentAbbrev,
                        Home = info.Home
                    };
                    break;
                }
            }
        }
    }

    private static void ParseSchedule(JsonElement root, TeamReport report, DateTimeOffset now)
    {
        if (!root.TryGetProperty("events", out var events) || events.ValueKind != JsonValueKind.Array) return;

        // Also get team abbrev/name from schedule if missing
        if (string.IsNullOrEmpty(report.Abbreviation) && root.TryGetProperty("team", out var team))
        {
            report.Abbreviation = team.GetString("abbreviation") ?? report.Abbreviation;
            report.TeamName = team.GetString("displayName") ?? report.TeamName;
        }

        var localNow = now;
        var yesterday = localNow.Date.AddDays(-1);
        var today = localNow.Date;

        GameResult? lastNight = null;
        GameResult? mostRecent = null;

        foreach (var ev in events.EnumerateArray())
        {
            var comp = ev.GetFirst("competitions");
            if (comp == null) continue;

            var status = comp.Value.GetPath("status", "type");
            var completed = status?.GetBool("completed") ?? false;
            if (!completed) continue;

            var gr = ParseGameResult(comp.Value, report.Abbreviation, ev);
            if (gr == null) continue;

            mostRecent = gr;
            var gameLocalDate = gr.Date.ToLocalTime().Date;
            if (gameLocalDate == yesterday || gameLocalDate == today)
            {
                lastNight = gr; // keep latest that falls on last night/today
            }
        }

        // Prefer "last night" (yesterday local) else most recent completed
        report.LastGame = lastNight ?? mostRecent;
    }

    private static GameResult? ParseGameResult(JsonElement comp, string teamAbbrev, JsonElement ev)
    {
        if (!comp.TryGetProperty("competitors", out var competitors)) return null;

        JsonElement? us = null;
        JsonElement? them = null;
        foreach (var c in competitors.EnumerateArray())
        {
            var abbr = c.GetPath("team", "abbreviation")?.GetString();
            var id = c.GetPath("team", "id")?.GetString();
            if ((!string.IsNullOrEmpty(teamAbbrev) && string.Equals(abbr, teamAbbrev, StringComparison.OrdinalIgnoreCase))
                || (string.IsNullOrEmpty(teamAbbrev) && us == null))
            {
                // might be us; but also match by id is not passed here. use abbrev.
            }
        }

        // find by matching abbrev; fallback: first with homeAway
        foreach (var c in competitors.EnumerateArray())
        {
            var abbr = c.GetPath("team", "abbreviation")?.GetString() ?? "";
            if (string.Equals(abbr, teamAbbrev, StringComparison.OrdinalIgnoreCase)) us = c;
            else them = c;
        }
        // if couldn't match (abbrev unknown), just assign
        if (us == null)
        {
            var arr = competitors.EnumerateArray().ToList();
            if (arr.Count < 2) return null;
            us = arr[0];
            them = arr[1];
        }
        if (them == null)
        {
            foreach (var c in competitors.EnumerateArray())
            {
                if (c.GetPath("team", "abbreviation")?.GetString() != us.Value.GetPath("team", "abbreviation")?.GetString())
                { them = c; break; }
            }
        }
        if (us == null || them == null) return null;

        var dateStr = ev.GetString("date") ?? comp.GetString("date");
        DateTimeOffset.TryParse(dateStr, out var date);

        var usScore = ParseScore(us.Value);
        var themScore = ParseScore(them.Value);
        var winner = us.Value.TryGetProperty("winner", out var w) && w.ValueKind == JsonValueKind.True;
        // determine winner by score if winner flag missing
        if (us.Value.TryGetProperty("winner", out var w2) && (w2.ValueKind == JsonValueKind.Undefined || w2.ValueKind == JsonValueKind.Null))
            winner = usScore > themScore;
        else if (!us.Value.TryGetProperty("winner", out _))
            winner = usScore > themScore;

        var status = comp.GetPath("status", "type", "shortDetail")?.GetString() ?? "Final";

        return new GameResult
        {
            Date = date,
            Opponent = them.Value.GetPath("team", "displayName")?.GetString() ?? them.Value.GetPath("team", "name")?.GetString() ?? "Opponent",
            OpponentAbbrev = them.Value.GetPath("team", "abbreviation")?.GetString() ?? "",
            Home = us.Value.GetString("homeAway") == "home",
            TeamScore = usScore,
            OpponentScore = themScore,
            Won = winner,
            Final = true,
            Status = status
        };
    }

    private static GameInfo? ParseCompetition(JsonElement comp, string teamAbbrev, JsonElement ev)
    {
        if (!comp.TryGetProperty("competitors", out var competitors)) return null;
        JsonElement? us = null; JsonElement? them = null;
        foreach (var c in competitors.EnumerateArray())
        {
            var abbr = c.GetPath("team", "abbreviation")?.GetString() ?? "";
            if (string.Equals(abbr, teamAbbrev, StringComparison.OrdinalIgnoreCase)) us = c;
            else them = c;
        }
        if (us == null || them == null)
        {
            var arr = competitors.EnumerateArray().ToList();
            if (arr.Count < 2) return null;
            us = arr[0]; them = arr[1];
        }
        var dateStr = ev.GetString("date") ?? comp.GetString("date");
        DateTimeOffset.TryParse(dateStr, out var date);
        return new GameInfo
        {
            Date = date,
            Opponent = them.Value.GetPath("team", "displayName")?.GetString() ?? "TBD",
            OpponentAbbrev = them.Value.GetPath("team", "abbreviation")?.GetString() ?? "",
            Home = us.Value.GetString("homeAway") == "home"
        };
    }

    private static int ParseScore(JsonElement competitor)
    {
        if (!competitor.TryGetProperty("score", out var score)) return 0;
        if (score.ValueKind == JsonValueKind.Number) return score.GetInt32();
        if (score.ValueKind == JsonValueKind.String && int.TryParse(score.GetString(), out var i)) return i;
        if (score.ValueKind == JsonValueKind.Object)
        {
            if (score.TryGetProperty("value", out var v) && v.ValueKind == JsonValueKind.Number)
                return (int)v.GetDouble();
            if (score.TryGetProperty("displayValue", out var dv) && int.TryParse(dv.GetString(), out var i2)) return i2;
        }
        return 0;
    }

    private static void ParseRecordSummary(string summary, TeamReport report)
    {
        // "10-14" or "7-5-1"
        var parts = summary.Split('-');
        if (parts.Length >= 2)
        {
            if (int.TryParse(parts[0], out var w)) report.Wins = w;
            if (int.TryParse(parts[1], out var l)) report.Losses = l;
            if (parts.Length >= 3 && int.TryParse(parts[2], out var t)) report.Ties = t;
        }
    }

    private static void ParseStandings(JsonElement root, TeamReport report)
    {
        // ESPN standings structure: children = conferences -> groups? or standings.entries
        if (!root.TryGetProperty("children", out var children) || children.ValueKind != JsonValueKind.Array) return;

        var allEntries = new List<(string conf, StandingEntry entry)>();

        foreach (var conf in children.EnumerateArray())
        {
            var confName = conf.GetString("name") ?? conf.GetString("abbreviation") ?? "";
            ExtractEntries(conf, confName, allEntries);
        }

        if (allEntries.Count == 0) return;

        // Find our team
        var match = allEntries.FirstOrDefault(e =>
            (!string.IsNullOrEmpty(report.Abbreviation) && string.Equals(e.entry.Abbreviation, report.Abbreviation, StringComparison.OrdinalIgnoreCase))
            || string.Equals(e.entry.DisplayName, report.TeamName, StringComparison.OrdinalIgnoreCase));

        if (match.entry == null) return;

        report.ConferenceName = match.conf;
        report.PlayoffSeed ??= match.entry.PlayoffSeed > 0 ? match.entry.PlayoffSeed : null;
        report.ConferenceRank = match.entry.PlayoffSeed > 0 ? match.entry.PlayoffSeed : null;
        report.GamesBehind ??= match.entry.GamesBehind == 0 ? "-" : match.entry.GamesBehind.ToString("0.#");
        report.GamesBehindTenths ??= (int)Math.Round(match.entry.GamesBehind * 10);

        // Attach the full conference list for magic-number computation
        report.ConferenceStandings = allEntries
            .Where(e => e.conf == match.conf)
            .Select(e => e.entry)
            .OrderBy(e => e.PlayoffSeed > 0 ? e.PlayoffSeed : 999)
            .ThenByDescending(e => e.WinPercent)
            .ToList();
    }

    private static void ExtractEntries(JsonElement node, string confName, List<(string conf, StandingEntry entry)> output)
    {
        // standings.entries
        if (node.TryGetProperty("standings", out var standings) &&
            standings.TryGetProperty("entries", out var entries) &&
            entries.ValueKind == JsonValueKind.Array)
        {
            foreach (var e in entries.EnumerateArray())
            {
                var entry = ParseStandingEntry(e);
                if (entry != null) output.Add((confName, entry));
            }
        }

        // children (divisions)
        if (node.TryGetProperty("children", out var children) && children.ValueKind == JsonValueKind.Array)
        {
            foreach (var child in children.EnumerateArray())
            {
                var childName = child.GetString("name") ?? confName;
                // Some structures nest conference->division->standings
                ExtractEntries(child, confName, output);
            }
        }
    }

    private static StandingEntry? ParseStandingEntry(JsonElement e)
    {
        if (!e.TryGetProperty("team", out var team)) return null;
        var entry = new StandingEntry
        {
            TeamId = team.GetString("id") ?? "",
            Abbreviation = team.GetString("abbreviation") ?? "",
            DisplayName = team.GetString("displayName") ?? ""
        };

        if (e.TryGetProperty("stats", out var stats) && stats.ValueKind == JsonValueKind.Array)
        {
            foreach (var s in stats.EnumerateArray())
            {
                var name = s.GetString("name");
                var val = s.GetDouble("value");
                switch (name)
                {
                    case "wins": entry.Wins = (int)val; break;
                    case "losses": entry.Losses = (int)val; break;
                    case "ties": entry.Ties = (int)val; break;
                    case "winPercent": entry.WinPercent = val; break;
                    case "gamesBehind": entry.GamesBehind = val; break;
                    case "playoffSeed": entry.PlayoffSeed = (int)val; break;
                }
            }
        }

        if (e.TryGetProperty("note", out var note) && note.ValueKind == JsonValueKind.Object)
        {
            entry.Clincher = note.GetString("description") ?? note.GetString("rank");
        }

        return entry;
    }

    private static void EnrichPlayoffContext(TeamReport report)
    {
        var standings = report.ConferenceStandings;
        var league = report.League.ToLowerInvariant();
        int playoffSpots = league switch
        {
            "nba" or "wnba" => 10, // includes play-in
            "nfl" => 7,
            "mlb" => 6,
            "nhl" => 8,
            _ => 8
        };
        int divisionWinners = league switch { "nfl" => 4, "mlb" => 3, "nba" => 0, _ => 0 };

        if (standings == null || standings.Count == 0)
        {
            // Still give a basic note from standing summary
            if (!string.IsNullOrWhiteSpace(report.StandingSummary))
                report.PlayoffNotes.Add(report.StandingSummary);
            return;
        }

        var us = standings.FirstOrDefault(s => string.Equals(s.Abbreviation, report.Abbreviation, StringComparison.OrdinalIgnoreCase));
        if (us == null) return;

        var seed = us.PlayoffSeed > 0 ? us.PlayoffSeed : (standings.IndexOf(us) + 1);
        report.PlayoffSeed ??= seed;

        int totalGames = league switch
        {
            "nba" or "wnba" => 82,
            "mlb" => 162,
            "nfl" => 17,
            "nhl" => 82,
            _ => Math.Max(us.Wins + us.Losses + us.Ties, 1)
        };

        var gamesLeft = totalGames - (us.Wins + us.Losses + us.Ties);
        var inPlayoffs = seed <= playoffSpots;
        var seasonComplete = gamesLeft <= 0;

        if (inPlayoffs)
        {
            report.PlayoffNotes.Add($"In playoff position: #{seed} in {report.ConferenceName} (top {playoffSpots} make it).");
            if (seasonComplete)
            {
                report.PlayoffNotes.Add("Regular season complete (standings are final).");
            }
            else if (standings.Count > playoffSpots)
            {
                var chaser = standings[playoffSpots]; // first team out (0-based, so index == playoffSpots)
                // M = G + 1 - W_us - L_chaser
                var magicNumber = totalGames + 1 - us.Wins - chaser.Losses;
                if (magicNumber <= 0)
                {
                    report.MagicNumber = new MagicNumberInfo { Number = 0, Target = "playoffs", TrailingTeam = chaser.Abbreviation, Note = "Clinched playoff spot (by record)." };
                    report.PlayoffNotes.Add("Clinched playoff position on record.");
                }
                else
                {
                    report.MagicNumber = new MagicNumberInfo
                    {
                        Number = magicNumber,
                        Target = "playoffs",
                        TrailingTeam = chaser.Abbreviation,
                        Note = $"Magic # {magicNumber} to clinch playoffs over {chaser.Abbreviation} (any combo of {report.Abbreviation} wins + {chaser.Abbreviation} losses)."
                    };
                }
            }
        }
        else
        {
            report.PlayoffNotes.Add($"Outside playoff position: #{seed} in {report.ConferenceName} (top {playoffSpots} make it).");
            if (seasonComplete)
            {
                report.PlayoffNotes.Add("Regular season complete.");
            }
            else if (standings.Count >= playoffSpots)
            {
                var holder = standings[playoffSpots - 1]; // last team in
                // "tragic number" / elimination number for us: E = G + 1 - W_holder - L_us
                var elim = totalGames + 1 - holder.Wins - us.Losses;
                if (elim <= 0)
                {
                    report.PlayoffNotes.Add($"Eliminated from playoff contention (mathematically behind {holder.Abbreviation}).");
                }
                else
                {
                    report.PlayoffNotes.Add($"Elimination number: {elim} (any combo of {holder.Abbreviation} wins + {us.Abbreviation} losses).");
                    report.MagicNumber = new MagicNumberInfo
                    {
                        Number = elim,
                        Target = "elimination",
                        TrailingTeam = holder.Abbreviation,
                        Note = $"Elimination # {elim} vs {holder.Abbreviation} for the #{playoffSpots} spot."
                    };
                }

                // Root-for: teams playing the holder / teams just above us
                var rootForTargets = standings
                    .Where(s => s.PlayoffSeed > 0 && s.PlayoffSeed <= playoffSpots && s.PlayoffSeed >= seed - 2)
                    .Where(s => !string.Equals(s.Abbreviation, us.Abbreviation, StringComparison.OrdinalIgnoreCase))
                    .Select(s => s.Abbreviation)
                    .Take(3)
                    .ToList();
                if (rootForTargets.Count > 0)
                    report.RootFor = $"Root against: {string.Join(", ", rootForTargets)} (teams ahead for a spot).";
            }
        }

        // Add a simple "games left" note
        if (gamesLeft >= 0)
            report.PlayoffNotes.Add($"{gamesLeft} games remaining.");

        // Division note from standingSummary
        if (!string.IsNullOrWhiteSpace(report.StandingSummary) && !report.PlayoffNotes.Any(n => n.Contains(report.StandingSummary)))
            report.PlayoffNotes.Insert(0, report.StandingSummary);
    }
}

internal static class JsonExt
{
    public static string? GetString(this JsonElement el, string name)
        => el.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    public static int GetInt(this JsonElement el, string name)
    {
        if (!el.TryGetProperty(name, out var v)) return 0;
        if (v.ValueKind == JsonValueKind.Number) return (int)v.GetDouble();
        if (v.ValueKind == JsonValueKind.String && int.TryParse(v.GetString(), out var i)) return i;
        return 0;
    }

    public static double GetDouble(this JsonElement el, string name)
    {
        if (!el.TryGetProperty(name, out var v)) return 0;
        if (v.ValueKind == JsonValueKind.Number) return v.GetDouble();
        if (v.ValueKind == JsonValueKind.String && double.TryParse(v.GetString(), out var d)) return d;
        return 0;
    }

    public static bool GetBool(this JsonElement el, string name)
        => el.TryGetProperty(name, out var v) && (v.ValueKind == JsonValueKind.True || (v.ValueKind == JsonValueKind.String && bool.TryParse(v.GetString(), out var b) && b));

    public static JsonElement? GetPath(this JsonElement el, params string[] names)
    {
        JsonElement cur = el;
        foreach (var n in names)
        {
            if (cur.ValueKind != JsonValueKind.Object || !cur.TryGetProperty(n, out var next))
                return null;
            cur = next;
        }
        return cur;
    }

    public static JsonElement? GetFirst(this JsonElement el, string name)
    {
        if (!el.TryGetProperty(name, out var v) || v.ValueKind != JsonValueKind.Array) return null;
        foreach (var item in v.EnumerateArray()) return item;
        return null;
    }
}
