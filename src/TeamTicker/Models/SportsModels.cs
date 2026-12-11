namespace TeamTicker.Models;

public sealed class TeamReport
{
    public string TeamName { get; set; } = "";
    public string Abbreviation { get; set; } = "";
    public string Sport { get; set; } = "";
    public string League { get; set; } = "";
    public string Record { get; set; } = "-";
    public string StandingSummary { get; set; } = "";
    public int? Wins { get; set; }
    public int? Losses { get; set; }
    public int? Ties { get; set; }
    public int? GamesBehindTenths { get; set; } // e.g. 35 = 3.5 games behind
    public string? GamesBehind { get; set; }
    public int? PlayoffSeed { get; set; }
    public int? ConferenceRank { get; set; }
    public string? DivisionName { get; set; }
    public string? ConferenceName { get; set; }
    public string? Streak { get; set; }

    public GameResult? LastGame { get; set; }
    public GameInfo? NextGame { get; set; }

    // Playoff/magic number context
    public MagicNumberInfo? MagicNumber { get; set; }
    public List<string> PlayoffNotes { get; set; } = new();
    public string? RootFor { get; set; }

    // Internal: conference standings snapshot (populated by EspnClient)
    public List<StandingEntry>? ConferenceStandings { get; set; }
}

public sealed class GameResult
{
    public DateTimeOffset Date { get; set; }
    public string Opponent { get; set; } = "";
    public string OpponentAbbrev { get; set; } = "";
    public bool Home { get; set; }
    public int TeamScore { get; set; }
    public int OpponentScore { get; set; }
    public bool Won { get; set; }
    public bool Final { get; set; }
    public string Status { get; set; } = "";
}

public sealed class GameInfo
{
    public DateTimeOffset Date { get; set; }
    public string Opponent { get; set; } = "";
    public string OpponentAbbrev { get; set; } = "";
    public bool Home { get; set; }
}

public sealed class MagicNumberInfo
{
    /// <summary>Wins+opponent losses needed to clinch a playoff spot (or division if specified).</summary>
    public int? Number { get; set; }
    public string Target { get; set; } = "playoffs"; // "playoffs", "division", "1-seed"
    public string? TrailingTeam { get; set; } // team being chased
    public string Note { get; set; } = "";
}

public sealed class StandingEntry
{
    public string TeamId { get; set; } = "";
    public string Abbreviation { get; set; } = "";
    public string DisplayName { get; set; } = "";
    public int Wins { get; set; }
    public int Losses { get; set; }
    public int Ties { get; set; }
    public double WinPercent { get; set; }
    public double GamesBehind { get; set; }
    public int PlayoffSeed { get; set; }
    public int? ConferenceRank { get; set; }
    public string? Clincher { get; set; }
}
