using System.Net;
using System.Net.Mail;
using System.Text;
using System.Text.Json;
using TeamTicker.Models;

namespace TeamTicker.Services;

public interface ISmsSender
{
    Task SendAsync(string toPhone, string message, CancellationToken ct = default);
}

public static class SmsSenderFactory
{
    public static ISmsSender Create(SmsConfig config)
    {
        var provider = (config.Provider ?? "console").Trim().ToLowerInvariant();
        return provider switch
        {
            "twilio" => new TwilioSmsSender(config),
            "email" or "email-gateway" or "smtp" => new EmailGatewaySmsSender(config),
            "console" or "dryrun" or "dry-run" or "none" => new ConsoleSmsSender(),
            _ => new ConsoleSmsSender()
        };
    }
}

public sealed class ConsoleSmsSender : ISmsSender
{
    public Task SendAsync(string toPhone, string message, CancellationToken ct = default)
    {
        Console.WriteLine($"[console-sms] To: {toPhone}");
        Console.WriteLine("[console-sms] Message follows (not actually sent):");
        Console.WriteLine(message);
        return Task.CompletedTask;
    }
}

/// <summary>
/// Sends SMS via Twilio REST API using HttpClient (no extra NuGet dependency).
/// Requires a Twilio account and a Twilio phone number.
/// </summary>
public sealed class TwilioSmsSender : ISmsSender
{
    private readonly SmsConfig _config;
    private readonly HttpClient _http = new();

    public TwilioSmsSender(SmsConfig config)
    {
        _config = config;
    }

    public async Task SendAsync(string toPhone, string message, CancellationToken ct = default)
    {
        var sid = _config.TwilioAccountSid ?? throw new InvalidOperationException("TwilioAccountSid is not configured.");
        var token = _config.TwilioAuthToken ?? throw new InvalidOperationException("TwilioAuthToken is not configured.");
        var from = _config.TwilioFromNumber ?? throw new InvalidOperationException("TwilioFromNumber is not configured.");

        // Twilio has a 1600 char limit per message body (and will segment). Keep it reasonable.
        var body = message;
        if (body.Length > 1500) body = body[..1500] + "\n...(truncated)";

        var url = $"https://api.twilio.com/2010-04-01/Accounts/{sid}/Messages.json";
        using var req = new HttpRequestMessage(HttpMethod.Post, url);
        var auth = Convert.ToBase64String(Encoding.UTF8.GetBytes($"{sid}:{token}"));
        req.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Basic", auth);
        req.Content = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["To"] = toPhone,
            ["From"] = from,
            ["Body"] = body
        });

        using var resp = await _http.SendAsync(req, ct);
        var respBody = await resp.Content.ReadAsStringAsync(ct);
        if (!resp.IsSuccessStatusCode)
        {
            throw new InvalidOperationException($"Twilio send failed ({(int)resp.StatusCode}): {respBody}");
        }
    }
}

/// <summary>
/// Sends SMS via carrier email-to-SMS gateways using SMTP.
/// This can be "free" if you already have an SMTP account (e.g. Gmail with an app password).
/// Note: carriers/gateways can be unreliable and sometimes filter messages.
/// </summary>
public sealed class EmailGatewaySmsSender : ISmsSender
{
    private readonly SmsConfig _config;

    public EmailGatewaySmsSender(SmsConfig config)
    {
        _config = config;
    }

    public async Task SendAsync(string toPhone, string message, CancellationToken ct = default)
    {
        var gw = _config.EmailGateway ?? throw new InvalidOperationException("EmailGateway config is missing.");
        if (string.IsNullOrWhiteSpace(gw.SmtpHost)) throw new InvalidOperationException("EmailGateway.SmtpHost is not configured.");
        if (string.IsNullOrWhiteSpace(gw.FromAddress)) throw new InvalidOperationException("EmailGateway.FromAddress is not configured.");

        var digits = new string(toPhone.Where(char.IsDigit).ToArray());
        // normalize US 11-digit
        if (digits.Length == 11 && digits.StartsWith("1")) { /* ok */ }
        else if (digits.Length == 10) { digits = "1" + digits; }

        if (!gw.Gateways.TryGetValue(digits, out var toAddress) &&
            !gw.Gateways.TryGetValue(digits.TrimStart('1'), out toAddress))
        {
            throw new InvalidOperationException(
                $"No email gateway mapping found for {toPhone}. Add an entry to sms.emailGateway.gateways, e.g. \"{digits}\": \"{digits}@vtext.com\".");
        }

        using var client = new SmtpClient(gw.SmtpHost, gw.SmtpPort)
        {
            EnableSsl = gw.UseSsl,
            DeliveryMethod = SmtpDeliveryMethod.Network
        };
        if (!string.IsNullOrEmpty(gw.Username))
        {
            client.Credentials = new NetworkCredential(gw.Username, gw.Password ?? "");
        }

        // SMS gateways often prefer plain text and short subjects
        var mail = new MailMessage
        {
            From = new MailAddress(gw.FromAddress, "TeamTicker"),
            Subject = "TeamTicker",
            Body = message,
            IsBodyHtml = false
        };
        mail.To.Add(toAddress);

        // SmtpClient doesn't support CancellationToken; run on threadpool
        await Task.Run(() => client.Send(mail), ct);
    }
}
