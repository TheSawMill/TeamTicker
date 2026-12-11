using TeamTicker.Models;

namespace TeamTicker.Services;

public sealed class ReportBuilder
{
    private readonly EspnClient _espn;

    public ReportBuilder(EspnClient espn)
    {
        _espn = espn;
    }

    public async Task<TeamReport> BuildAsync(TeamConfig team, DateTimeOffset now, CancellationToken ct = default)
    {
        var report = await _espn.GetTeamReportAsync(team, now, ct);

        // Apply display name override
        if (!string.IsNullOrWhiteSpace(team.DisplayName))
        {
            // keep ESPN name but we can prefer override for header; store override in TeamName if ESPN missing
            if (string.IsNullOrWhiteSpace(report.TeamName) || report.TeamName == team.TeamId)
                report.TeamName = team.DisplayName;
        }

        return report;
    }
}
