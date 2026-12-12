using System.Net;
using System.Text.Json;
using TeamTicker.Models;

namespace TeamTicker.Services;

public sealed class EspnTeamCatalog
{
    private readonly HttpClient _http;
    private readonly object _lock = new();
    private List<TeamOption> _teams = new();
    private DateTimeOffset _loadedAt;

    public EspnTeamCatalog(HttpClient http)
    {
        _http = http;
    }

    public IReadOnlyList<TeamOption> Teams
    {
        get { lock (_lock) return _teams.ToList(); }
    }

    public DateTimeOffset LoadedAt
    {
        get { lock (_lock) return _loadedAt; }
    }

    public async Task<IReadOnlyList<TeamOption>> RefreshAsync(CancellationToken ct = default)
    {
        var leagues = new (string Sport, string League)[]
        {
            ("basketball", "nba"),
            ("football", "nfl"),
            ("baseball", "mlb"),
            ("hockey", "nhl"),
        };

        var list = new List<TeamOption>();
        foreach (var (sport, league) in leagues)
        {
            try
            {
                var url = $"https://site.api.espn.com/apis/site/v2/sports/{sport}/{league}/teams?limit=500";
                using var req = new HttpRequestMessage(HttpMethod.Get, url);
                using var resp = await _http.SendAsync(req, ct);
                if (!resp.IsSuccessStatusCode) continue;
                using var stream = await resp.Content.ReadAsStreamAsync(ct);
                using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
                if (!doc.RootElement.TryGetProperty("sports", out var sports)) continue;
                foreach (var sp in sports.EnumerateArray())
                {
                    if (!sp.TryGetProperty("leagues", out var leaguesEl)) continue;
                    foreach (var lg in leaguesEl.EnumerateArray())
                    {
                        if (!lg.TryGetProperty("teams", out var teamsEl)) continue;
                        foreach (var t in teamsEl.EnumerateArray())
                        {
                            if (!t.TryGetProperty("team", out var team)) continue;
                            var id = team.TryGetProperty("id", out var idEl) ? idEl.GetString() ?? "" : "";
                            var abbr = team.TryGetProperty("abbreviation", out var aEl) ? aEl.GetString() ?? "" : "";
                            var name = team.TryGetProperty("displayName", out var nEl) ? nEl.GetString() ?? "" : "";
                            if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(name)) continue;
                            list.Add(new TeamOption
                            {
                                Sport = sport,
                                League = league,
                                TeamId = id,
                                Abbreviation = abbr,
                                DisplayName = name
                            });
                        }
                    }
                }
            }
            catch
            {
                // best-effort cache; keep any existing entries
            }
        }

        if (list.Count > 0)
        {
            lock (_lock)
            {
                _teams = list
                    .GroupBy(t => $"{t.League}:{t.TeamId}")
                    .Select(g => g.First())
                    .OrderBy(t => t.League).ThenBy(t => t.DisplayName)
                    .ToList();
                _loadedAt = DateTimeOffset.Now;
            }
        }

        return Teams;
    }
}

public sealed class TeamOption
{
    public string Sport { get; set; } = "";
    public string League { get; set; } = "";
    public string TeamId { get; set; } = "";
    public string Abbreviation { get; set; } = "";
    public string DisplayName { get; set; } = "";
}
