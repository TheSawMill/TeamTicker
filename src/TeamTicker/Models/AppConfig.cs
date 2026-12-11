namespace TeamTicker.Models;

public sealed class AppConfig
{
    /// <summary>Hour of day (local) to send the daily report. Default 8.</summary>
    public int SendHourLocal { get; set; } = 8;

    /// <summary>Minute of hour to send. Default 0.</summary>
    public int SendMinuteLocal { get; set; } = 0;

    /// <summary>IANA/local timezone id. Example: America/New_York. Empty = system local.</summary>
    public string TimeZone { get; set; } = "America/New_York";

    /// <summary>SMS provider settings.</summary>
    public SmsConfig Sms { get; set; } = new();

    /// <summary>Users to notify.</summary>
    public List<UserConfig> Users { get; set; } = new();
}

public sealed class SmsConfig
{
    /// <summary>Provider: "twilio", "email-gateway", or "console" (dry-run).</summary>
    public string Provider { get; set; } = "console";

    // Twilio settings
    public string? TwilioAccountSid { get; set; }
    public string? TwilioAuthToken { get; set; }
    public string? TwilioFromNumber { get; set; }

    // Email-to-SMS gateway settings (free-ish option via your carrier gateway)
    public EmailGatewayConfig? EmailGateway { get; set; }
}

public sealed class EmailGatewayConfig
{
    public string SmtpHost { get; set; } = "";
    public int SmtpPort { get; set; } = 587;
    public bool UseSsl { get; set; } = true;
    public string? Username { get; set; }
    public string? Password { get; set; }
    public string FromAddress { get; set; } = "";
    /// <summary>
    /// Map of phone number (digits only) to carrier gateway address.
    /// Example: "12165551234": "12165551234@vtext.com"
    /// If a number is not listed, we try to send to the number directly as an email (won't work) -
    /// so prefer listing gateways explicitly.
    /// </summary>
    public Dictionary<string, string> Gateways { get; set; } = new();
}
