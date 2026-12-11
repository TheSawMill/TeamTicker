namespace TeamTicker.Models;

public sealed class TeamConfig
{
    public string Sport { get; set; } = "";      // nfl, nba, mlb, nhl, etc.
    public string League { get; set; } = "";     // nfl, nba, mlb, nhl
    public string TeamId { get; set; } = "";     // ESPN team id or slug (e.g. "cle", "5")
    public string? DisplayName { get; set; }     // Optional override
}
