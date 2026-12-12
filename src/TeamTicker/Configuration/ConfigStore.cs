using System.Text.Json;
using System.Text.Json.Serialization;
using TeamTicker.Models;

namespace TeamTicker.Configuration;

public static class ConfigStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true
    };

    public static AppConfig Load(string path)
    {
        var json = File.ReadAllText(path);
        var config = JsonSerializer.Deserialize<AppConfig>(json, JsonOptions)
                     ?? throw new InvalidOperationException("Config file was empty or invalid.");

        ApplyEnvOverrides(config);
        Validate(config);
        return config;
    }

    public static void Save(string path, AppConfig config)
    {
        Validate(config);
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        var json = JsonSerializer.Serialize(config, JsonOptions);
        File.WriteAllText(path, json);
    }

    public static void WriteSample(string path)
    {
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

        var sample = new AppConfig
        {
            SendHourLocal = 8,
            SendMinuteLocal = 0,
            TimeZone = "America/New_York",
            Sms = new SmsConfig
            {
                Provider = "console", // change to "twilio" or "email-gateway"
                TwilioAccountSid = "ACxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxx",
                TwilioAuthToken = "your_auth_token",
                TwilioFromNumber = "+15551234567",
                EmailGateway = new EmailGatewayConfig
                {
                    SmtpHost = "smtp.gmail.com",
                    SmtpPort = 587,
                    UseSsl = true,
                    Username = "you@gmail.com",
                    Password = "app-password-here",
                    FromAddress = "you@gmail.com",
                    Gateways = new Dictionary<string, string>
                    {
                        // Optional explicit map. If omitted, TeamTicker uses user.carrier.
                        //   Verizon:  <number>@vzwpix.com (MMS) or @vtext.com (SMS)
                        //   AT&T:     <number>@mms.att.net (MMS) or @txt.att.net (SMS)
                        //   T-Mobile: <number>@tmomail.net
                        //   Google Fi:<number>@msg.fi.google.com
                        ["12165551234"] = "12165551234@vzwpix.com"
                    }
                }
            },
            Users = new List<UserConfig>
            {
                new()
                {
                    Name = "Me",
                    Phone = "+12165551234",
                    Carrier = "verizon", // tmobile | att | verizon
                    Email = "you@example.com",
                    Enabled = true,
                    Teams = new List<TeamConfig>
                    {
                        new() { Sport = "basketball", League = "nba", TeamId = "5", DisplayName = "Cleveland Cavaliers" },
                        new() { Sport = "baseball",   League = "mlb", TeamId = "5", DisplayName = "Cleveland Guardians" },
                        new() { Sport = "football",   League = "nfl", TeamId = "5", DisplayName = "Cleveland Browns" }
                    }
                }
            }
        };

        var json = JsonSerializer.Serialize(sample, JsonOptions);
        File.WriteAllText(path, json);
    }

    private static void ApplyEnvOverrides(AppConfig config)
    {
        config.Sms.TwilioAccountSid = Environment.GetEnvironmentVariable("TEAMTICKER_TWILIO_SID") ?? config.Sms.TwilioAccountSid;
        config.Sms.TwilioAuthToken  = Environment.GetEnvironmentVariable("TEAMTICKER_TWILIO_TOKEN") ?? config.Sms.TwilioAuthToken;
        config.Sms.TwilioFromNumber = Environment.GetEnvironmentVariable("TEAMTICKER_TWILIO_FROM") ?? config.Sms.TwilioFromNumber;
    }

    private static void Validate(AppConfig config)
    {
        if (config.Users == null) config.Users = new List<UserConfig>();
        foreach (var u in config.Users)
        {
            u.Carrier = NormalizeCarrier(u.Carrier);
            u.Teams ??= new List<TeamConfig>();
            foreach (var t in u.Teams)
            {
                t.League = (t.League ?? "").Trim().ToLowerInvariant();
                t.TeamId = NormalizeTeamId(t.TeamId);
                t.Sport = (t.Sport ?? "").Trim().ToLowerInvariant();
                t.DisplayName = string.IsNullOrWhiteSpace(t.DisplayName) ? null : t.DisplayName.Trim();

                if (string.IsNullOrWhiteSpace(t.League))
                    throw new InvalidOperationException($"User '{u.Name}' has a team with missing league.");
                if (string.IsNullOrWhiteSpace(t.TeamId))
                    throw new InvalidOperationException($"User '{u.Name}' has a team with missing teamId.");
                // Infer sport from league if missing
                if (string.IsNullOrWhiteSpace(t.Sport))
                {
                    t.Sport = t.League.ToLowerInvariant() switch
                    {
                        "nba" or "wnba" => "basketball",
                        "nfl" => "football",
                        "mlb" => "baseball",
                        "nhl" => "hockey",
                        _ => t.League.ToLowerInvariant()
                    };
                }
            }
        }
    }

    public static string? NormalizeCarrier(string? carrier)
    {
        if (string.IsNullOrWhiteSpace(carrier)) return null;
        var c = carrier.Trim().ToLowerInvariant().Replace(" ", "").Replace("-", "").Replace("&", "");
        return c switch
        {
            "tmobile" => "tmobile",
            "att" => "att",
            "verizon" or "vz" or "vzw" => "verizon",
            "googlefi" or "fi" => "googlefi",
            _ => carrier.Trim().ToLowerInvariant()
        };
    }

    public static string NormalizeTeamId(string? teamId)
    {
        var id = (teamId ?? "").Trim();
        // Some UI/config values may accidentally be saved as "nba/5" etc.
        if (id.Contains('/'))
            id = id.Split('/', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).LastOrDefault() ?? id;
        return id;
    }
}
