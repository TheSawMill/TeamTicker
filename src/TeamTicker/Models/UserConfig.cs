namespace TeamTicker.Models;

public sealed class UserConfig
{
    public string Name { get; set; } = "";
    public string Phone { get; set; } = ""; // E.164 preferred, e.g. +12165551234
    public string? Email { get; set; } // Optional: send full HTML/text report by email
    /// <summary>
    /// Wireless carrier for SMS gateway delivery. Supported: tmobile, att, verizon.
    /// Used when sms.provider is email-gateway and no explicit gateway mapping exists.
    /// </summary>
    public string? Carrier { get; set; }
    public bool Enabled { get; set; } = true;
    public List<TeamConfig> Teams { get; set; } = new();
}
