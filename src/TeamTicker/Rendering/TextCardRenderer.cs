using System.Text;
using TeamTicker.Models;

namespace TeamTicker.Rendering;

/// <summary>
/// Renders a "cool graphic" style SMS-friendly text card using box-drawing/Unicode.
/// Also kept compact enough to fit in a small number of SMS segments.
/// </summary>
public sealed class TextCardRenderer
{
    public string Render(string userName, List<TeamReport> reports, DateTimeOffset now)
    {
        return Render(userName, reports, now, compact: false);
    }

    public string Render(string userName, List<TeamReport> reports, DateTimeOffset now, bool compact)
    {
        var sb = new StringBuilder();
        var date = now.ToLocalTime().ToString("ddd MMM d, yyyy");
        if (compact)
        {
            sb.AppendLine("TEAM TICKER REPORT");
            sb.AppendLine($"Hey {userName}! {date}");
            sb.AppendLine();
        }
        else
        {
            sb.AppendLine("┏━━━━━━━━━━━━━━━━━━━━━━━━━━┓");
            sb.AppendLine("┃  🏆 TEAM TICKER REPORT  ┃");
            sb.AppendLine("┗━━━━━━━━━━━━━━━━━━━━━━━━━━┛");
            sb.AppendLine($"Hey {userName}! {date}");
            sb.AppendLine();
        }

        foreach (var r in reports)
        {
            if (compact) RenderTeamCompact(sb, r, now);
            else RenderTeam(sb, r, now);
            sb.AppendLine();
        }

        sb.AppendLine("Powered by TeamTicker");
        return sb.ToString().TrimEnd();
    }

    private static void RenderTeamCompact(StringBuilder sb, TeamReport r, DateTimeOffset now)
    {
        var sportIcon = r.League.ToLowerInvariant() switch
        {
            "nba" or "wnba" => "🏀",
            "nfl" => "🏈",
            "mlb" => "⚾",
            "nhl" => "🏒",
            _ => "🏟️"
        };
        sb.AppendLine($"{sportIcon} {r.TeamName.ToUpperInvariant()} ({r.Record})");
        if (!string.IsNullOrWhiteSpace(r.StandingSummary)) sb.AppendLine($"Standings: {r.StandingSummary}");
        if (!string.IsNullOrWhiteSpace(r.DivisionName) || !string.IsNullOrWhiteSpace(r.ConferenceName))
        {
            var parts = new List<string>();
            if (!string.IsNullOrWhiteSpace(r.DivisionName)) parts.Add(r.DivisionName!);
            if (!string.IsNullOrWhiteSpace(r.ConferenceName)) parts.Add(r.ConferenceName!);
            sb.AppendLine($"Breakdown: {string.Join(" / ", parts)}");
        }
        if (!string.IsNullOrWhiteSpace(r.DivisionName) && (r.DivisionRank.HasValue || !string.IsNullOrWhiteSpace(r.DivisionRecord)))
        {
            var bits = new List<string>();
            if (r.DivisionRank.HasValue) bits.Add($"#{r.DivisionRank} in {r.DivisionName}");
            if (!string.IsNullOrWhiteSpace(r.DivisionRecord)) bits.Add($"Div record {r.DivisionRecord}");
            sb.AppendLine($"Division: {string.Join(" | ", bits)}");
        }
        if (r.LastGame != null)
        {
            var g = r.LastGame;
            var localDate = g.Date.ToLocalTime();
            var when = localDate.Date == now.ToLocalTime().Date.AddDays(-1) ? "Last night" : localDate.ToString("MMM d");
            var wl = g.Won ? "W" : "L";
            var vs = g.Home ? "vs" : "@";
            sb.AppendLine($"{when}: {wl} {g.TeamScore}-{g.OpponentScore} {vs} {g.OpponentAbbrev}");
            if (g.TeamStats.Count > 0)
                sb.AppendLine($"Stats: {string.Join(", ", g.TeamStats.Take(4))}");
            if (g.Leaders.Count > 0)
                sb.AppendLine($"Leaders: {string.Join(" | ", g.Leaders.Take(2))}");
        }
        if (r.NextGame != null)
        {
            var ng = r.NextGame; var vs = ng.Home ? "vs" : "@";
            sb.AppendLine($"Next: {ng.Date.ToLocalTime():MMM d h:mm tt} {vs} {ng.OpponentAbbrev}");
        }
        if (r.PlayoffSeed.HasValue) sb.AppendLine($"Seed: #{r.PlayoffSeed}");
        if (r.MagicNumber != null)
        {
            var label = r.MagicNumber.Target == "elimination" ? "Elim#" : "Magic#";
            sb.AppendLine($"{label}: {r.MagicNumber.Number} (vs {r.MagicNumber.TrailingTeam})");
        }
        if (!string.IsNullOrWhiteSpace(r.RootFor)) sb.AppendLine(r.RootFor);
    }

    private static void RenderTeam(StringBuilder sb, TeamReport r, DateTimeOffset now)
    {
        var sportIcon = r.League.ToLowerInvariant() switch
        {
            "nba" or "wnba" => "🏀",
            "nfl" => "🏈",
            "mlb" => "⚾",
            "nhl" => "🏒",
            _ => "🏟️"
        };

        sb.AppendLine($"╔══════════════════════════╗");
        sb.AppendLine($"  {sportIcon} {r.TeamName.ToUpperInvariant()}");
        sb.AppendLine($"╚══════════════════════════╝");

        // Record / standing
        var recordLine = $"  Record: {r.Record}";
        if (!string.IsNullOrWhiteSpace(r.Streak)) recordLine += $"  |  Streak: {r.Streak}";
        sb.AppendLine(recordLine);

        var standing = r.StandingSummary;
        if (string.IsNullOrWhiteSpace(standing) && r.PlayoffSeed.HasValue && !string.IsNullOrWhiteSpace(r.ConferenceName))
            standing = $"#{r.PlayoffSeed} in {r.ConferenceName}";
        if (!string.IsNullOrWhiteSpace(standing))
            sb.AppendLine($"  Standing: {standing}");
        if (!string.IsNullOrWhiteSpace(r.DivisionName) || !string.IsNullOrWhiteSpace(r.ConferenceName))
        {
            var parts = new List<string>();
            if (!string.IsNullOrWhiteSpace(r.DivisionName)) parts.Add($"Div: {r.DivisionName}");
            if (!string.IsNullOrWhiteSpace(r.ConferenceName)) parts.Add($"Conf: {r.ConferenceName}");
            sb.AppendLine($"  {string.Join("  |  ", parts)}");
        }
        if (!string.IsNullOrWhiteSpace(r.DivisionName) && (r.DivisionRank.HasValue || !string.IsNullOrWhiteSpace(r.DivisionRecord)))
        {
            var bits = new List<string>();
            if (r.DivisionRank.HasValue) bits.Add($"Div Rank: #{r.DivisionRank} in {r.DivisionName}");
            if (!string.IsNullOrWhiteSpace(r.DivisionRecord)) bits.Add($"Div Rec: {r.DivisionRecord}");
            sb.AppendLine($"  {string.Join("  |  ", bits)}");
        }

        if (!string.IsNullOrWhiteSpace(r.GamesBehind) || r.ConferenceRank.HasValue)
        {
            var bits = new List<string>();
            if (!string.IsNullOrWhiteSpace(r.GamesBehind)) bits.Add($"GB: {r.GamesBehind}");
            if (r.ConferenceRank.HasValue) bits.Add($"Seed: #{r.ConferenceRank}");
            sb.AppendLine($"  {string.Join("  |  ", bits)}");
        }

        // Last game
        sb.AppendLine("  ── Last Game ──");
        if (r.LastGame != null)
        {
            var g = r.LastGame;
            var localDate = g.Date.ToLocalTime();
            var isLastNight = localDate.Date == now.ToLocalTime().Date.AddDays(-1);
            var isToday = localDate.Date == now.ToLocalTime().Date;
            var when = isLastNight ? "Last night" : (isToday ? "Today" : localDate.ToString("MMM d"));
            var wl = g.Won ? "W" : "L";
            var vs = g.Home ? "vs" : "@";
            var score = $"{g.TeamScore}-{g.OpponentScore}";
            sb.AppendLine($"  {when}: {wl} {score} {vs} {g.OpponentAbbrev} ({g.Status})");
            sb.AppendLine($"  {ScoreBar(g.TeamScore, g.OpponentScore, r.Abbreviation, g.OpponentAbbrev)}");
            if (g.TeamStats.Count > 0)
                sb.AppendLine($"  Stats: {string.Join(" | ", g.TeamStats.Take(5))}");
            if (g.Leaders.Count > 0)
            {
                sb.AppendLine("  Leaders:");
                foreach (var l in g.Leaders.Take(3))
                    sb.AppendLine($"   - {Truncate(l, 48)}");
            }
        }
        else
        {
            sb.AppendLine("  No recent game found.");
        }

        // Next game
        if (r.NextGame != null)
        {
            var ng = r.NextGame;
            var vs = ng.Home ? "vs" : "@";
            sb.AppendLine($"  Next: {ng.Date.ToLocalTime():MMM d h:mm tt} {vs} {ng.OpponentAbbrev}");
        }

        // Playoff picture
        sb.AppendLine("  ── Playoff Picture ──");
        if (r.PlayoffSeed.HasValue)
        {
            var marker = PlayoffMarker(r);
            sb.AppendLine($"  Seed: #{r.PlayoffSeed} {marker}");
        }

        if (r.MagicNumber != null)
        {
            var label = r.MagicNumber.Target == "elimination" ? "Elim #" : "Magic #";
            sb.AppendLine($"  {label}: {r.MagicNumber.Number} (vs {r.MagicNumber.TrailingTeam})");
        }

        if (!string.IsNullOrWhiteSpace(r.RootFor))
            sb.AppendLine($"  {r.RootFor}");

        // A compact note (first non-duplicate useful one)
        var note = r.PlayoffNotes.FirstOrDefault(n =>
            !n.StartsWith(r.StandingSummary ?? "___", StringComparison.OrdinalIgnoreCase)
            && !n.Contains("games remaining", StringComparison.OrdinalIgnoreCase));
        if (!string.IsNullOrWhiteSpace(note))
            sb.AppendLine($"  Note: {Truncate(note, 120)}");

        // Mini standings snapshot (top of conference around team) - "graphic" touch
        var standings = r.ConferenceStandings;
        if (standings != null && standings.Count > 0)
        {
            sb.AppendLine("  ── Snapshot ──");
            RenderStandingsSnapshot(sb, standings, r.Abbreviation);
        }
    }

    private static string PlayoffMarker(TeamReport r)
    {
        var league = r.League.ToLowerInvariant();
        int spots = league switch { "nba" or "wnba" => 10, "nfl" => 7, "mlb" => 6, "nhl" => 8, _ => 8 };
        if (!r.PlayoffSeed.HasValue) return "";
        if (r.PlayoffSeed.Value <= spots) return "✅ IN";
        var diff = r.PlayoffSeed.Value - spots;
        return $"❌ OUT (+{diff})";
    }

    private static void RenderStandingsSnapshot(StringBuilder sb, List<StandingEntry> standings, string abbrev)
    {
        // Show a window around the team: 2 above, the team, 2 below (max 7 lines)
        var idx = standings.FindIndex(s => string.Equals(s.Abbreviation, abbrev, StringComparison.OrdinalIgnoreCase));
        int start = 0;
        int count = Math.Min(standings.Count, 6);
        if (idx >= 0)
        {
            start = Math.Max(0, idx - 2);
            if (start + count > standings.Count) start = Math.Max(0, standings.Count - count);
        }

        for (int i = start; i < Math.Min(standings.Count, start + count); i++)
        {
            var s = standings[i];
            var marker = string.Equals(s.Abbreviation, abbrev, StringComparison.OrdinalIgnoreCase) ? ">" : " ";
            var seed = s.PlayoffSeed > 0 ? s.PlayoffSeed.ToString().PadLeft(2) : " -";
            var gb = s.GamesBehind == 0 ? "  -" : s.GamesBehind.ToString("0.#").PadLeft(3);
            var rec = $"{s.Wins}-{s.Losses}";
            sb.AppendLine($"  {marker}{seed}. {s.Abbreviation.PadRight(4)} {rec.PadRight(7)} GB:{gb}");
        }
    }

    private static string ScoreBar(int teamScore, int oppScore, string teamAbbrev, string oppAbbrev)
    {
        var total = Math.Max(teamScore + oppScore, 1);
        var width = 10;
        var teamBlocks = (int)Math.Round((double)teamScore / total * width);
        teamBlocks = Math.Clamp(teamBlocks, 0, width);
        var oppBlocks = width - teamBlocks;
        var bar = new string('█', teamBlocks) + new string('░', oppBlocks);
        var labelUs = string.IsNullOrEmpty(teamAbbrev) ? "US" : teamAbbrev;
        var labelThem = string.IsNullOrEmpty(oppAbbrev) ? "OPP" : oppAbbrev;
        return $"{labelUs} [{bar}] {labelThem}";
    }

    public string RenderPostGame(string userName, TeamReport r, DateTimeOffset now, bool compact = false)
    {
        var sb = new StringBuilder();
        var date = now.ToLocalTime().ToString("ddd MMM d, yyyy");
        var g = r.LastGame;
        var wl = g?.Won == true ? "WIN" : "LOSS";
        var icon = r.League.ToLowerInvariant() switch { "nba" or "wnba" => "🏀", "nfl" => "🏈", "mlb" => "⚾", "nhl" => "🏒", _ => "🏟️" };

        if (compact)
        {
            sb.AppendLine($"TEAM TICKER FINAL: {r.TeamName} {wl}");
            sb.AppendLine($"Hey {userName}! {date}");
            if (g != null)
            {
                var vs = g.Home ? "vs" : "@";
                sb.AppendLine($"{icon} {r.TeamName}: {(g.Won ? "W" : "L")} {g.TeamScore}-{g.OpponentScore} {vs} {g.OpponentAbbrev}");
                if (!string.IsNullOrWhiteSpace(r.Record)) sb.AppendLine($"Record: {r.Record}");
                if (!string.IsNullOrWhiteSpace(r.StandingSummary)) sb.AppendLine($"Standings: {r.StandingSummary}");
                if (!string.IsNullOrWhiteSpace(r.DivisionName) || !string.IsNullOrWhiteSpace(r.ConferenceName))
                    sb.AppendLine($"Breakdown: {string.Join(" / ", new[] { r.DivisionName, r.ConferenceName }.Where(x => !string.IsNullOrWhiteSpace(x)))}");
                if (g.TeamStats.Count > 0) sb.AppendLine($"Stats: {string.Join(", ", g.TeamStats.Take(4))}");
                if (g.Leaders.Count > 0) sb.AppendLine($"Leaders: {string.Join(" | ", g.Leaders.Take(2))}");
            }
            sb.AppendLine("Powered by TeamTicker");
            return sb.ToString().TrimEnd();
        }

        sb.AppendLine("┏━━━━━━━━━━━━━━━━━━━━━━━━━━┓");
        sb.AppendLine($"┃  {icon} FINAL: {wl,-15}┃");
        sb.AppendLine("┗━━━━━━━━━━━━━━━━━━━━━━━━━━┛");
        sb.AppendLine($"Hey {userName}! {date}");
        sb.AppendLine();
        sb.AppendLine($"  {r.TeamName.ToUpperInvariant()} ({r.Record})");
        if (!string.IsNullOrWhiteSpace(r.StandingSummary)) sb.AppendLine($"  Standing: {r.StandingSummary}");
        if (!string.IsNullOrWhiteSpace(r.DivisionName) || !string.IsNullOrWhiteSpace(r.ConferenceName))
        {
            var parts = new List<string>();
            if (!string.IsNullOrWhiteSpace(r.DivisionName)) parts.Add($"Div: {r.DivisionName}");
            if (!string.IsNullOrWhiteSpace(r.ConferenceName)) parts.Add($"Conf: {r.ConferenceName}");
            sb.AppendLine($"  {string.Join("  |  ", parts)}");
        }
        if (!string.IsNullOrWhiteSpace(r.DivisionName) && (r.DivisionRank.HasValue || !string.IsNullOrWhiteSpace(r.DivisionRecord)))
        {
            var bits = new List<string>();
            if (r.DivisionRank.HasValue) bits.Add($"Div Rank: #{r.DivisionRank} in {r.DivisionName}");
            if (!string.IsNullOrWhiteSpace(r.DivisionRecord)) bits.Add($"Div Rec: {r.DivisionRecord}");
            sb.AppendLine($"  {string.Join("  |  ", bits)}");
        }
        if (!string.IsNullOrWhiteSpace(r.DivisionName) && (r.DivisionRank.HasValue || !string.IsNullOrWhiteSpace(r.DivisionRecord)))
        {
            var bits = new List<string>();
            if (r.DivisionRank.HasValue) bits.Add($"Div Rank: #{r.DivisionRank} in {r.DivisionName}");
            if (!string.IsNullOrWhiteSpace(r.DivisionRecord)) bits.Add($"Div Rec: {r.DivisionRecord}");
            sb.AppendLine($"  {string.Join("  |  ", bits)}");
        }
        sb.AppendLine();
        if (g != null)
        {
            var vs = g.Home ? "vs" : "@";
            sb.AppendLine($"  Final: {(g.Won ? "W" : "L")} {g.TeamScore}-{g.OpponentScore} {vs} {g.Opponent} ({g.OpponentAbbrev})");
            sb.AppendLine($"  {ScoreBar(g.TeamScore, g.OpponentScore, r.Abbreviation, g.OpponentAbbrev)}");
            if (g.TeamStats.Count > 0) sb.AppendLine($"  Team stats: {string.Join(" | ", g.TeamStats.Take(5))}");
            if (g.Leaders.Count > 0)
            {
                sb.AppendLine("  Game leaders:");
                foreach (var l in g.Leaders.Take(4)) sb.AppendLine($"   - {Truncate(l, 52)}");
            }
        }
        if (r.NextGame != null)
        {
            var ng = r.NextGame;
            var vs = ng.Home ? "vs" : "@";
            sb.AppendLine();
            sb.AppendLine($"  Next: {ng.Date.ToLocalTime():MMM d h:mm tt} {vs} {ng.OpponentAbbrev}");
        }
        sb.AppendLine();
        sb.AppendLine("Powered by TeamTicker");
        return sb.ToString().TrimEnd();
    }

    private static string Truncate(string s, int max)
        => s.Length <= max ? s : s[..(max - 1)] + "…";
}
