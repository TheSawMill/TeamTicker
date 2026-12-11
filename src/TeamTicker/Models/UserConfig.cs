namespace TeamTicker.Models;

public sealed class UserConfig
{
    public string Name { get; set; } = "";
    public string Phone { get; set; } = ""; // E.164 preferred, e.g. +12165551234
    public bool Enabled { get; set; } = true;
    public List<TeamConfig> Teams { get; set; } = new();
}
