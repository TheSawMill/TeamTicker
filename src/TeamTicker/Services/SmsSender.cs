using System.Net;
using System.Net.Mail;
using System.Text;
using TeamTicker.Models;

namespace TeamTicker.Services;

public interface ISmsSender
{
    Task SendAsync(UserConfig user, string message, CancellationToken ct = default);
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
    public Task SendAsync(UserConfig user, string message, CancellationToken ct = default)
    {
        Console.WriteLine($"[console-sms] To: {user.Name} <{user.Phone}> carrier={user.Carrier ?? "(none)"}");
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

    public async Task SendAsync(UserConfig user, string message, CancellationToken ct = default)
    {
        var toPhone = user.Phone;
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
/// Also can send a full HTML email report when the user has an Email address.
/// </summary>
public sealed class EmailGatewaySmsSender : ISmsSender
{
    private readonly SmsConfig _config;

    public EmailGatewaySmsSender(SmsConfig config)
    {
        _config = config;
    }

    public async Task SendAsync(UserConfig user, string message, CancellationToken ct = default)
    {
        var gw = _config.EmailGateway ?? throw new InvalidOperationException("EmailGateway config is missing.");
        if (string.IsNullOrWhiteSpace(gw.SmtpHost)) throw new InvalidOperationException("EmailGateway.SmtpHost is not configured.");
        if (string.IsNullOrWhiteSpace(gw.FromAddress)) throw new InvalidOperationException("EmailGateway.FromAddress is not configured.");

        var toAddresses = ResolveGatewayAddresses(user, gw);

        using var client = new SmtpClient(gw.SmtpHost, gw.SmtpPort)
        {
            EnableSsl = gw.UseSsl,
            DeliveryMethod = SmtpDeliveryMethod.Network
        };
        if (!string.IsNullOrEmpty(gw.Username))
        {
            client.Credentials = new NetworkCredential(gw.Username, gw.Password ?? "");
        }

        // Carrier gateways can mangle/truncate long Unicode messages.
        // Send a short, plain ASCII summary for the text and rely on email/web for full details.
        var smsBody = BuildSmsFriendlyBody(message);
        Exception? lastError = null;
        var sent = 0;
        foreach (var toAddress in toAddresses)
        {
            try
            {
                var mail = new MailMessage
                {
                    From = new MailAddress(gw.FromAddress),
                    Subject = "",
                    Body = smsBody,
                    IsBodyHtml = false
                };
                mail.BodyEncoding = Encoding.UTF8;
                mail.SubjectEncoding = Encoding.UTF8;
                mail.HeadersEncoding = Encoding.UTF8;
                mail.To.Add(toAddress);

                Console.WriteLine($"[sms] Email gateway target: {MaskEmailAddress(toAddress)} (carrier={user.Carrier ?? "auto"}, chars={smsBody.Length})");
                await Task.Run(() => client.Send(mail), ct);
                sent++;
            }
            catch (Exception ex)
            {
                lastError = ex;
                Console.Error.WriteLine($"[sms] Gateway send failed for {MaskEmailAddress(toAddress)}: {ex.Message}");
            }
        }

        if (sent == 0)
            throw new InvalidOperationException($"SMS gateway send failed for all targets. Last error: {lastError?.Message}");
    }

    public async Task SendEmailReportAsync(UserConfig user, string subject, string plainText, string html, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(user.Email)) return;
        var gw = _config.EmailGateway ?? throw new InvalidOperationException("EmailGateway config is missing.");
        if (string.IsNullOrWhiteSpace(gw.SmtpHost)) throw new InvalidOperationException("EmailGateway.SmtpHost is not configured.");
        if (string.IsNullOrWhiteSpace(gw.FromAddress)) throw new InvalidOperationException("EmailGateway.FromAddress is not configured.");

        using var client = new SmtpClient(gw.SmtpHost, gw.SmtpPort)
        {
            EnableSsl = gw.UseSsl,
            DeliveryMethod = SmtpDeliveryMethod.Network
        };
        if (!string.IsNullOrEmpty(gw.Username))
        {
            client.Credentials = new NetworkCredential(gw.Username, gw.Password ?? "");
        }

        var mail = new MailMessage
        {
            From = new MailAddress(gw.FromAddress, "TeamTicker"),
            Subject = subject,
            Body = plainText,
            IsBodyHtml = false
        };
        mail.To.Add(user.Email);

        // Add HTML alternate view
        var htmlView = AlternateView.CreateAlternateViewFromString(html, Encoding.UTF8, "text/html");
        mail.AlternateViews.Add(htmlView);

        await Task.Run(() => client.Send(mail), ct);
    }

    private static string MaskEmailAddress(string addr)
    {
        if (string.IsNullOrWhiteSpace(addr)) return "(none)";
        var at = addr.IndexOf('@');
        if (at <= 1) return "***" + (at >= 0 ? addr[at..] : "");
        return addr[0] + "***" + addr[(at - 1)..];
    }

    private static string MaskPhone(string phone)
    {
        var digits = NormalizeDigits(phone);
        if (digits.Length <= 4) return "****";
        return new string('*', Math.Max(0, digits.Length - 4)) + digits[^4..];
    }

    public static string ResolveGatewayAddress(UserConfig user, EmailGatewayConfig gw)
        => ResolveGatewayAddresses(user, gw).First();

    public static List<string> ResolveGatewayAddresses(UserConfig user, EmailGatewayConfig gw)
    {
        var digits = NormalizeDigits(user.Phone);
        if (string.IsNullOrEmpty(digits))
            throw new InvalidOperationException($"User '{user.Name}' has no valid phone number.");

        // Explicit mapping wins
        if (gw.Gateways.TryGetValue(digits, out var mapped) && !string.IsNullOrWhiteSpace(mapped))
            return new List<string> { mapped };
        var digits10 = digits.Length == 11 && digits.StartsWith("1") ? digits[1..] : digits;
        if (gw.Gateways.TryGetValue(digits10, out mapped) && !string.IsNullOrWhiteSpace(mapped))
            return new List<string> { mapped };

        // Fall back to carrier
        var carrier = (user.Carrier ?? "").Trim().ToLowerInvariant();
        var domains = carrier switch
        {
            "tmobile" or "t-mobile" => new[] { "tmomail.net", "tmms.net" }, // try both; T-Mobile gateway delivery can be inconsistent
            "tmobile-mms" or "tmms" => new[] { "tmms.net" },
            "tmobile-sms" => new[] { "tmomail.net" },
            "att" or "at&t" or "att-mms" => new[] { "mms.att.net", "txt.att.net" },
            "att-sms" => new[] { "txt.att.net" },
            "verizon" or "vz" or "verizon-mms" => new[] { "vzwpix.com", "vtext.com" },
            "verizon-sms" or "vtext" => new[] { "vtext.com" },
            "googlefi" or "google-fi" or "fi" => new[] { "msg.fi.google.com" },
            "" => Array.Empty<string>(),
            _ => Array.Empty<string>()
        };

        if (domains.Length == 0)
        {
            throw new InvalidOperationException(
                $"No email gateway mapping found for {user.Phone} and no supported carrier set. " +
                "Set user.carrier to tmobile/att/verizon or add sms.emailGateway.gateways mapping.");
        }

        // Use 10-digit for US gateways when possible
        var gatewayNumber = digits10.Length == 10 ? digits10 : digits;
        return domains.Select(d => $"{gatewayNumber}@{d}").Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static string NormalizeDigits(string phone)
    {
        var digits = new string((phone ?? "").Where(char.IsDigit).ToArray());
        if (digits.Length == 10) digits = "1" + digits;
        return digits;
    }

    private static string BuildSmsFriendlyBody(string message)
    {
        if (string.IsNullOrWhiteSpace(message)) return "TeamTicker: no report content.";

        var sb = new StringBuilder(message.Length);
        foreach (var ch in message.Replace("\r\n", "\n").Replace('\r', '\n'))
        {
            if (ch == '\n') { sb.Append('\n'); continue; }
            // Keep basic ASCII printable chars; drop box-drawing/emoji that often break gateway SMS.
            if (ch >= 32 && ch <= 126) sb.Append(ch);
            else if (ch == '\t') sb.Append(' ');
            // common replacements
            else if (ch == '•' || ch == '·') sb.Append('-');
            else if (ch == '—' || ch == '–') sb.Append('-');
            // skip other unicode
        }

        var cleaned = sb.ToString();
        // collapse excessive blank lines / spaces
        while (cleaned.Contains("\n\n\n")) cleaned = cleaned.Replace("\n\n\n", "\n\n");
        var lines = cleaned.Split('\n').Select(l => l.TrimEnd()).ToList();

        // Keep it short for gateway reliability (many carriers truncate aggressively)
        const int maxLines = 40;
        const int maxChars = 900;
        var result = new StringBuilder();
        int lineCount = 0;
        foreach (var line in lines)
        {
            if (lineCount >= maxLines) break;
            if (result.Length + line.Length + 1 > maxChars) break;
            if (result.Length > 0) result.Append('\n');
            result.Append(line);
            lineCount++;
        }

        var finalText = result.ToString().Trim();
        if (finalText.Length < cleaned.Trim().Length)
            finalText += "\n\n(Full report sent to email/web.)";
        return string.IsNullOrWhiteSpace(finalText) ? "TeamTicker report ready. Open web/email for full details." : finalText;
    }
}

public static class SmsSenderExtensions
{
    public static async Task SendReportAsync(this ISmsSender sender, AppConfig config, UserConfig user, string message, string htmlReport, CancellationToken ct = default)
    {
        var smsMessage = message;
        // For carrier gateways, send a compact version for better deliverability.
        if (sender is EmailGatewaySmsSender)
        {
            // message may already be long/pretty; compact it by stripping non-ascii-ish formatting via renderer if possible is not here.
            // The gateway sender also sanitizes, but we keep this as the source of truth.
            smsMessage = message;
        }

        await sender.SendAsync(user, smsMessage, ct);

        // If email gateway is configured and user has an email, also send the full HTML report via email.
        if (!string.IsNullOrWhiteSpace(user.Email)
            && sender is EmailGatewaySmsSender emailSender)
        {
            var subject = $"TeamTicker Report - {DateTime.Now:MMM d}";
            var plain = "Your TeamTicker report is below.\n\n" + message;
            await emailSender.SendEmailReportAsync(user, subject, plain, htmlReport, ct);
            Console.WriteLine($"  Also emailed report to {user.Email}");
        }
    }
}
