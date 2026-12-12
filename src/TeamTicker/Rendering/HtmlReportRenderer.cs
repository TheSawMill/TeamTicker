using System.Net;
using System.Text;
using TeamTicker.Models;

namespace TeamTicker.Rendering;

/// <summary>
/// Renders a self-contained HTML "graphic card" report. Nice for viewing on phone/browser,
/// and also useful as a fallback when SMS is not configured.
/// </summary>
public static class HtmlReportRenderer
{
    public static string Render(string userName, List<TeamReport> reports, DateTimeOffset now)
    {
        var sb = new StringBuilder();
        var date = now.ToLocalTime().ToString("dddd, MMMM d, yyyy");
        sb.AppendLine("<!doctype html>");
        sb.AppendLine("<html><head><meta charset='utf-8'><meta name='viewport' content='width=device-width,initial-scale=1'>");
        sb.AppendLine("<title>TeamTicker Report</title>");
        sb.AppendLine("<style>");
        sb.AppendLine(@"
:root{--bg:#0f172a;--card:#111827;--muted:#94a3b8;--text:#e5e7eb;--accent:#38bdf8;--win:#22c55e;--loss:#ef4444;--line:#1f2937;}
*{box-sizing:border-box} body{margin:0;font-family:-apple-system,BlinkMacSystemFont,'Segoe UI',Roboto,Helvetica,Arial,sans-serif;background:linear-gradient(180deg,#0b1020,#0f172a);color:var(--text);padding:24px;}
.wrap{max-width:900px;margin:0 auto;}
.header{padding:24px 8px 10px;}
.header h1{margin:0;font-size:32px;letter-spacing:.5px}
.header p{margin:6px 0 0;color:var(--muted)}
.grid{display:grid;grid-template-columns:repeat(auto-fit,minmax(280px,1fr));gap:18px;margin-top:18px;}
.card{background:rgba(17,24,39,.92);border:1px solid #223047;border-radius:16px;padding:18px;box-shadow:0 10px 30px rgba(0,0,0,.25);}
.card h2{margin:0 0 4px;font-size:22px}
.meta{color:var(--muted);font-size:13px;margin-bottom:14px}
.row{display:flex;justify-content:space-between;padding:6px 0;border-bottom:1px solid var(--line);gap:12px}
.row:last-child{border-bottom:none}
.label{color:var(--muted)}
.value{font-weight:600;text-align:right}
.badge{display:inline-block;padding:4px 10px;border-radius:999px;font-size:12px;font-weight:700;margin-top:8px}
.badge.in{background:rgba(34,197,94,.15);color:#86efac;border:1px solid rgba(34,197,94,.35)}
.badge.out{background:rgba(239,68,68,.12);color:#fca5a5;border:1px solid rgba(239,68,68,.3)}
.score{font-size:20px;font-weight:800;margin:10px 0 4px}
.win{color:var(--win)} .loss{color:var(--loss)}
.bar{height:10px;background:#243244;border-radius:999px;overflow:hidden;margin:10px 0 4px;display:flex}
.bar .us{background:#38bdf8} .bar .them{background:#64748b}
.small{color:var(--muted);font-size:12px}
table{width:100%;border-collapse:collapse;margin-top:10px;font-size:13px}
th,td{padding:6px 4px;border-bottom:1px solid var(--line);text-align:left}
th{color:var(--muted);font-weight:600}
tr.me{background:rgba(56,189,248,.10)}
tr.me td{font-weight:700}
.footer{color:var(--muted);font-size:12px;margin:24px 8px}
");
        sb.AppendLine("</style></head><body><div class='wrap'>");
        sb.AppendLine("<div class='header'>");
        sb.AppendLine("<h1>🏆 TeamTicker Report</h1>");
        sb.AppendLine($"<p>Hey {H(userName)} &mdash; {H(date)}</p>");
        sb.AppendLine("</div><div class='grid'>");

        foreach (var r in reports)
        {
            RenderCard(sb, r, now);
        }

        sb.AppendLine("</div>");
        sb.AppendLine("<div class='footer'>Powered by TeamTicker &bull; Generated locally &bull; Data from ESPN public APIs</div>");
        sb.AppendLine("</div></body></html>");
        return sb.ToString();
    }

    private static void RenderCard(StringBuilder sb, TeamReport r, DateTimeOffset now)
    {
        var icon = r.League.ToLowerInvariant() switch { "nba" => "🏀", "nfl" => "🏈", "mlb" => "⚾", "nhl" => "🏒", _ => "🏟️" };
        sb.AppendLine("<div class='card'>");
        sb.AppendLine($"<h2>{icon} {H(r.TeamName)}</h2>");
        sb.AppendLine($"<div class='meta'>{H(r.League.ToUpperInvariant())} &bull; {H(r.StandingSummary)}</div>");

        Row(sb, "Record", r.Record);
        if (!string.IsNullOrWhiteSpace(r.DivisionName)) Row(sb, "Division", r.DivisionName!);
        if (r.DivisionRank.HasValue && !string.IsNullOrWhiteSpace(r.DivisionName)) Row(sb, "Division Rank", $"#{r.DivisionRank} in {r.DivisionName}");
        if (!string.IsNullOrWhiteSpace(r.DivisionRecord)) Row(sb, "Division Record", r.DivisionRecord!);
        if (!string.IsNullOrWhiteSpace(r.ConferenceName)) Row(sb, "Conference", r.ConferenceName!);
        if (!string.IsNullOrWhiteSpace(r.GamesBehind)) Row(sb, "Games Behind", r.GamesBehind);
        if (r.PlayoffSeed.HasValue) Row(sb, "Seed", $"#{r.PlayoffSeed}");
        if (!string.IsNullOrWhiteSpace(r.Streak)) Row(sb, "Streak", r.Streak!);

        // last game
        sb.AppendLine("<div style='margin-top:14px;font-weight:700'>Last Game</div>");
        if (r.LastGame != null)
        {
            var g = r.LastGame;
            var local = g.Date.ToLocalTime();
            var when = local.Date == now.ToLocalTime().Date.AddDays(-1) ? "Last night" : local.ToString("MMM d");
            var wlClass = g.Won ? "win" : "loss";
            var wl = g.Won ? "W" : "L";
            var vs = g.Home ? "vs" : "@";
            sb.AppendLine($"<div class='score {wlClass}'>{wl} {g.TeamScore}-{g.OpponentScore} <span style='font-size:14px;color:#94a3b8;font-weight:500'>{vs} {H(g.OpponentAbbrev)} &bull; {H(when)}</span></div>");
            var total = Math.Max(g.TeamScore + g.OpponentScore, 1);
            var pct = (int)Math.Round((double)g.TeamScore / total * 100);
            sb.AppendLine($"<div class='bar'><div class='us' style='width:{pct}%'></div><div class='them' style='width:{100-pct}%'></div></div>");
            sb.AppendLine($"<div class='small'>{H(r.Abbreviation)} {g.TeamScore} &mdash; {H(g.OpponentAbbrev)} {g.OpponentScore}</div>");
            if (g.TeamStats.Count > 0)
                sb.AppendLine($"<div class='small' style='margin-top:8px'><strong>Team stats:</strong> {H(string.Join(" | ", g.TeamStats))}</div>");
            if (g.Leaders.Count > 0)
            {
                sb.AppendLine("<div class='small' style='margin-top:6px'><strong>Leaders:</strong></div><ul class='small'>");
                foreach (var l in g.Leaders.Take(4)) sb.AppendLine($"<li>{H(l)}</li>");
                sb.AppendLine("</ul>");
            }
        }
        else
        {
            sb.AppendLine("<div class='small'>No recent completed game found.</div>");
        }

        if (r.NextGame != null)
        {
            var ng = r.NextGame;
            var vs = ng.Home ? "vs" : "@";
            sb.AppendLine($"<div style='margin-top:10px' class='small'><span class='label'>Next:</span> <span class='value'>{H(ng.Date.ToLocalTime().ToString("MMM d, h:mm tt"))} {vs} {H(ng.OpponentAbbrev)}</span></div>");
        }

        // playoff
        sb.AppendLine("<div style='margin-top:14px;font-weight:700'>Playoff Picture</div>");
        var league = r.League.ToLowerInvariant();
        int spots = league switch { "nba" or "wnba" => 10, "nfl" => 7, "mlb" => 6, "nhl" => 8, _ => 8 };
        if (r.PlayoffSeed.HasValue)
        {
            var inPlayoffs = r.PlayoffSeed.Value <= spots;
            var cls = inPlayoffs ? "in" : "out";
            var txt = inPlayoffs ? $"IN  (#{r.PlayoffSeed} seed)" : $"OUT (#{r.PlayoffSeed}, {r.PlayoffSeed - spots} spot(s) out)";
            sb.AppendLine($"<span class='badge {cls}'>{H(txt)}</span>");
        }
        if (r.MagicNumber != null)
        {
            var label = r.MagicNumber.Target == "elimination" ? "Elimination #" : "Magic #";
            sb.AppendLine($"<div class='small' style='margin-top:8px'><strong>{H(label)} {r.MagicNumber.Number}</strong> vs {H(r.MagicNumber.TrailingTeam ?? "")}</div>");
            sb.AppendLine($"<div class='small'>{H(r.MagicNumber.Note)}</div>");
        }
        if (!string.IsNullOrWhiteSpace(r.RootFor))
            sb.AppendLine($"<div class='small' style='margin-top:6px'>👀 {H(r.RootFor)}</div>");

        // standings snapshot
        if (r.ConferenceStandings != null && r.ConferenceStandings.Count > 0)
        {
            sb.AppendLine("<table><thead><tr><th>#</th><th>Team</th><th>W-L</th><th>GB</th></tr></thead><tbody>");
            var standings = r.ConferenceStandings;
            var idx = standings.FindIndex(s => string.Equals(s.Abbreviation, r.Abbreviation, StringComparison.OrdinalIgnoreCase));
            int start = 0; int count = Math.Min(standings.Count, 8);
            if (idx >= 0) { start = Math.Max(0, idx - 3); if (start + count > standings.Count) start = Math.Max(0, standings.Count - count); }
            for (int i = start; i < Math.Min(standings.Count, start + count); i++)
            {
                var s = standings[i];
                var me = string.Equals(s.Abbreviation, r.Abbreviation, StringComparison.OrdinalIgnoreCase);
                var cls = me ? " class='me'" : "";
                var gb = s.GamesBehind == 0 ? "-" : s.GamesBehind.ToString("0.#");
                sb.AppendLine($"<tr{cls}><td>{s.PlayoffSeed}</td><td>{H(s.Abbreviation)}</td><td>{s.Wins}-{s.Losses}</td><td>{gb}</td></tr>");
            }
            sb.AppendLine("</tbody></table>");
        }

        sb.AppendLine("</div>");
    }

    private static void Row(StringBuilder sb, string label, string value)
    {
        sb.AppendLine($"<div class='row'><span class='label'>{H(label)}</span><span class='value'>{H(value)}</span></div>");
    }

    private static string H(string? s) => WebUtility.HtmlEncode(s ?? "");
}
