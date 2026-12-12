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
    public string? DivisionRecord { get; set; }
    public int? DivisionRank { get; set; }
    public string? Streak { get; set; }

    public GameResult? LastGame { get; set; }
    public GameInfo? NextGame { get; set; }

    // Playoff/magic number context
    public MagicNumberInfo? MagicNumber { get; set; }
    public List<string> PlayoffNotes { get; set; } = new();
    public string? RootFor { get; set; }

    // Internal: conference standings snapshot (populated by EspnClient)
    public List<StandingEntry>? ConferenceStandings { get; set; }

    /// <summary>
    /// True when the team appears to be out of season (no recent game and no upcoming game soon).
    /// Used to suppress offseason teams from reports.
    /// </summary>
    public bool IsClearlyOutOfSeason(DateTimeOffset now)
    {
        var today = now.ToLocalTime().Date;
        var lastGameDaysAgo = LastGame == null ? (int?)null : (int)(today - LastGame.Date.ToLocalTime().Date).TotalDays;
        var nextGameDaysAhead = NextGame == null ? (int?)null : (int)(NextGame.Date.ToLocalTime().Date - today).TotalDays;

        // Played recently or playing soon => in season.
        if (lastGameDaysAgo.HasValue && lastGameDaysAgo.Value >= 0 && lastGameDaysAgo.Value <= 14) return false;
        if (nextGameDaysAhead.HasValue && nextGameDaysAhead.Value >= 0 && nextGameDaysAhead.Value <= 14) return false;

        // No recent game and no upcoming game in a reasonable window => offseason.
        if ((nextGameDaysAhead == null || nextGameDaysAhead.Value > 21) &&
            (lastGameDaysAgo == null || lastGameDaysAgo.Value > 21))
        {
            return true;
        }

        // Missing/unknown record with nothing close usually means offseason or bad data.
        if (string.IsNullOrWhiteSpace(Record) || Record == "-")
        {
            var hasRecent = lastGameDaysAgo.HasValue && lastGameDaysAgo.Value >= 0 && lastGameDaysAgo.Value <= 21;
            var hasSoon = nextGameDaysAhead.HasValue && nextGameDaysAhead.Value >= 0 && nextGameDaysAhead.Value <= 21;
            if (!hasRecent && !hasSoon) return true;
        }

        return false;
    }

    /// <summary>
    /// True when the team has game activity around "now" (played yesterday/today or plays today/tomorrow).
    /// This is used to send reports only before/after games.
    /// </summary>
    public bool HasGameActivityAround(DateTimeOffset now, int daysBack = 1, int daysAhead = 1)
    {
        var today = now.ToLocalTime().Date;

        if (LastGame != null)
        {
            var daysAgo = (int)(today - LastGame.Date.ToLocalTime().Date).TotalDays;
            if (daysAgo >= 0 && daysAgo <= daysBack) return true;
        }

        if (NextGame != null)
        {
            var daysUntil = (int)(NextGame.Date.ToLocalTime().Date - today).TotalDays;
            if (daysUntil >= 0 && daysUntil <= daysAhead) return true;
        }

        return false;
    }
}

public sealed class GameResult
{
    public string? EventId { get; set; }
    public DateTimeOffset Date { get; set; }
    public string Opponent { get; set; } = "";
    public string OpponentAbbrev { get; set; } = "";
    public bool Home { get; set; }
    public int TeamScore { get; set; }
    public int OpponentScore { get; set; }
    public bool Won { get; set; }
    public bool Final { get; set; }
    public string Status { get; set; } = "";
    public List<string> TeamStats { get; set; } = new();
    public List<string> OpponentStats { get; set; } = new();
    public List<string> Leaders { get; set; } = new();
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
    public string? DivisionName { get; set; }
    public string? ConferenceName { get; set; }
}
