using System.Net;
using System.Text.Json;
using TeamTicker.Configuration;
using TeamTicker.Models;
using TeamTicker.Services;

namespace TeamTicker.Web;

public static class WebDashboard
{
    public static async Task<int> RunAsync(string[] args, string configPath)
    {
        var port = GetPort(args, 8787);
        var builder = WebApplication.CreateBuilder(args);
        builder.WebHost.UseUrls($"http://0.0.0.0:{port}");
        var app = builder.Build();

        app.MapGet("/", () => Results.Content(RenderIndex(configPath, port), "text/html; charset=utf-8"));

        app.MapGet("/api/health", () => Results.Json(new { ok = true, app = "TeamTicker", port, configPath }));

        app.MapGet("/api/config", () =>
        {
            var cfg = SafeLoad(configPath);
            return Results.Json(new
            {
                configPath,
                cfg.SendHourLocal,
                cfg.SendMinuteLocal,
                cfg.TimeZone,
                smsProvider = cfg.Sms.Provider,
                users = cfg.Users.Select(u => new { u.Name, u.Phone, u.Carrier, u.Email, u.Enabled, teams = u.Teams.Select(t => new { t.Sport, t.League, t.TeamId, t.DisplayName }) })
            });
        });

        app.MapGet("/api/report", async (string? user) =>
        {
            var cfg = SafeLoad(configPath);
            var target = cfg.Users.FirstOrDefault(u => u.Enabled && (string.IsNullOrWhiteSpace(user) || string.Equals(u.Name, user, StringComparison.OrdinalIgnoreCase)))
                         ?? cfg.Users.FirstOrDefault(u => u.Enabled);
            if (target == null) return Results.BadRequest(new { error = "No enabled users in config." });

            using var http = new HttpClient();
            http.DefaultRequestHeaders.UserAgent.ParseAdd("TeamTicker/1.0 (+https://github.com/millhouse/team-ticker)");
            http.Timeout = TimeSpan.FromSeconds(20);
            var espn = new EspnClient(http);
            var reporter = new ReportBuilder(espn);
            var now = DateTimeOffset.Now;
            var reports = new List<TeamReport>();
            foreach (var team in target.Teams)
            {
                try { reports.Add(await reporter.BuildAsync(team, now)); }
                catch (Exception ex) { reports.Add(new TeamReport { TeamName = team.DisplayName ?? team.TeamId, League = team.League, Sport = team.Sport, Record = "?", PlayoffNotes = { ex.Message } }); }
            }
            var active = reports.Where(r => !r.IsClearlyOutOfSeason(now)).ToList();
            var used = active.Count > 0 ? active : reports;
            var text = new Rendering.TextCardRenderer().Render(target.Name, used, now); // full preview
            var html = Rendering.HtmlReportRenderer.Render(target.Name, used, now);
            return Results.Json(new { user = target.Name, text, html, generatedAt = now });
        });

        app.MapPost("/api/send-test", async (HttpContext ctx) =>
        {
            var cfg = SafeLoad(configPath);
            var body = await JsonSerializer.DeserializeAsync<SendTestRequest>(ctx.Request.Body, new JsonSerializerOptions { PropertyNameCaseInsensitive = true }) ?? new SendTestRequest();
            var target = cfg.Users.FirstOrDefault(u => u.Enabled && (string.IsNullOrWhiteSpace(body.User) || string.Equals(u.Name, body.User, StringComparison.OrdinalIgnoreCase)))
                         ?? cfg.Users.FirstOrDefault(u => u.Enabled);
            if (target == null) return Results.BadRequest(new { ok = false, error = "No enabled users in config." });

            try
            {
                var now = DateTimeOffset.Now;
                using var http = new HttpClient();
                http.DefaultRequestHeaders.UserAgent.ParseAdd("TeamTicker/1.0 (+https://github.com/millhouse/team-ticker)");
                http.Timeout = TimeSpan.FromSeconds(20);
                var espn = new EspnClient(http);
                var reporter = new ReportBuilder(espn);
                var reports = new List<TeamReport>();
                foreach (var team in target.Teams)
                {
                    try { reports.Add(await reporter.BuildAsync(team, now)); }
                    catch (Exception ex) { reports.Add(new TeamReport { TeamName = team.DisplayName ?? team.TeamId, League = team.League, Sport = team.Sport, Record = "?", PlayoffNotes = { ex.Message } }); }
                }
                var active = reports.Where(r => !r.IsClearlyOutOfSeason(now)).ToList();
                var used = active.Count > 0 ? active : reports;
                var text = cfg.Sms.Provider.Equals("email-gateway", StringComparison.OrdinalIgnoreCase)
                    ? new Rendering.TextCardRenderer().Render(target.Name, used, now, compact: true)
                    : new Rendering.TextCardRenderer().Render(target.Name, used, now);
                var html = Rendering.HtmlReportRenderer.Render(target.Name, used, now);
                var sms = SmsSenderFactory.Create(cfg.Sms);
                await sms.SendReportAsync(cfg, target, text, html, CancellationToken.None);
                return Results.Json(new { ok = true, message = $"Sent report to {target.Name} ({MaskPhone(target.Phone)})", length = text.Length });
            }
            catch (Exception ex)
            {
                return Results.Json(new { ok = false, error = ex.Message });
            }
        });

        Console.WriteLine($"TeamTicker web UI: http://localhost:{port}/");
        Console.WriteLine($"Config: {configPath}");
        Console.WriteLine("Listening on 0.0.0.0 (LAN accessible). Press Ctrl+C to stop.");
        await app.RunAsync();
        return 0;
    }

    private static AppConfig SafeLoad(string configPath)
    {
        try { return ConfigStore.Load(configPath); }
        catch { return new AppConfig { Users = new List<UserConfig>() }; }
    }

    private static int GetPort(string[] args, int fallback)
    {
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] == "--port" && i + 1 < args.Length && int.TryParse(args[i + 1], out var p)) return p;
            if (args[i].StartsWith("--port=") && int.TryParse(args[i].Split('=', 2)[1], out p)) return p;
        }
        var env = Environment.GetEnvironmentVariable("TEAMTICKER_PORT");
        if (int.TryParse(env, out var ep)) return ep;
        return fallback;
    }

    private static string MaskPhone(string phone)
    {
        if (string.IsNullOrWhiteSpace(phone)) return "(none)";
        var digits = new string(phone.Where(char.IsDigit).ToArray());
        if (digits.Length <= 4) return "****";
        return new string('*', Math.Max(0, digits.Length - 4)) + digits[^4..];
    }

    private static string RenderIndex(string configPath, int port)
    {
        var cfg = SafeLoad(configPath);
        var usersJson = JsonSerializer.Serialize(cfg.Users.Select(u => new { u.Name, u.Phone, u.Carrier, u.Email, u.Enabled }));
        var sb = new System.Text.StringBuilder();
        sb.Append("<!doctype html><html><head><meta charset='utf-8'/><meta name='viewport' content='width=device-width,initial-scale=1'/>");
        sb.Append("<title>TeamTicker</title><style>");
        sb.Append("body{font-family:system-ui,-apple-system,Segoe UI,Roboto,Arial,sans-serif;margin:0;background:#0b1020;color:#e5e7eb}");
        sb.Append(".wrap{max-width:1100px;margin:0 auto;padding:24px}.card{background:#121a2e;border:1px solid #26324d;border-radius:14px;padding:16px;margin:12px 0}");
        sb.Append("h1{margin:0 0 6px;font-size:28px}.muted{color:#9fb0cc}.row{display:flex;gap:12px;flex-wrap:wrap;align-items:end}");
        sb.Append("label{display:block;font-size:12px;color:#9fb0cc;margin-bottom:4px}select,button{background:#0f172a;color:#e5e7eb;border:1px solid #334155;border-radius:8px;padding:10px 12px}");
        sb.Append("button{cursor:pointer;background:#1d4ed8;border-color:#1d4ed8;font-weight:600}button.secondary{background:#0f172a;border-color:#334155}");
        sb.Append("pre{white-space:pre-wrap;background:#0a0f1e;border:1px solid #223047;border-radius:10px;padding:12px;overflow:auto}");
        sb.Append(".grid{display:grid;grid-template-columns:1fr 1fr;gap:16px}@media(max-width:900px){.grid{grid-template-columns:1fr}}");
        sb.Append(".pill{display:inline-block;padding:2px 8px;border-radius:999px;background:#1e293b;color:#cbd5e1;font-size:12px;margin-left:8px}");
        sb.Append(".ok{color:#86efac}.err{color:#fca5a5}table{width:100%;border-collapse:collapse}th,td{padding:8px;border-bottom:1px solid #223047;text-align:left;font-size:14px}code{background:#0a0f1e;padding:2px 6px;border-radius:6px}");
        sb.Append("</style></head><body><div class='wrap'>");
        sb.Append("<div class='card'><h1>TeamTicker <span class='pill'>local web UI</span></h1>");
        sb.Append("<div class='muted'>Served on your local network. Port: <code>").Append(port).Append("</code> &bull; Config: <code>")
          .Append(WebUtility.HtmlEncode(configPath)).Append("</code></div></div>");

        sb.Append("<div class='card'><div class='row'><div><label>User</label><select id='userSelect'></select></div>");
        sb.Append("<div><button id='previewBtn' class='secondary'>Preview report</button></div>");
        sb.Append("<div><button id='sendBtn'>Send test/report now</button></div><div id='status' class='muted'></div></div>");
        sb.Append("<div class='muted' style='margin-top:10px'>Normal scheduled runs only send around game days and skip offseason teams. This button forces a real send now.</div></div>");

        sb.Append("<div class='grid'><div class='card'><h3 style='margin-top:0'>Configured users</h3><div id='users'></div>");
        sb.Append("<p class='muted' style='margin-top:10px'>Edit users in <code>config/config.json</code>. Carrier options for gateway mode: <code>tmobile</code>, <code>att</code>, <code>verizon</code>.</p></div>");
        sb.Append("<div class='card'><h3 style='margin-top:0'>Preview (text)</h3><pre id='preview'>Click \"Preview report\" to load...</pre></div></div>");

        sb.Append("<div class='card'><h3 style='margin-top:0'>Preview (HTML report card)</h3><iframe id='htmlFrame' style='width:100%;min-height:520px;border:1px solid #223047;border-radius:10px;background:white'></iframe></div>");
        sb.Append("</div><script>");
        sb.Append("const users = ").Append(usersJson).Append(";");
        sb.Append("\nconst userSelect=document.getElementById('userSelect');\nconst usersDiv=document.getElementById('users');\nconst preview=document.getElementById('preview');\nconst frame=document.getElementById('htmlFrame');\nconst statusEl=document.getElementById('status');\nfunction esc(s){return (s??'').toString().replace(/&/g,'&amp;').replace(/</g,'&lt;').replace(/>/g,'&gt;').replace(/\"/g,'&quot;').replace(/'/g,'&#39;');}\nfunction renderUsers(){\n  userSelect.innerHTML = users.map(u=>'<option value=\"'+esc(u.Name||u.name||'')+'\">'+esc(u.Name||u.name||'')+((u.Enabled??u.enabled)?'':' (disabled)')+'</option>').join('');\n  usersDiv.innerHTML = '<table><thead><tr><th>Name</th><th>Phone</th><th>Carrier</th><th>Email</th></tr></thead><tbody>'+\n    users.map(u=>'<tr><td>'+esc(u.Name||u.name)+'</td><td>'+esc(u.Phone||u.phone)+'</td><td>'+esc(u.Carrier||u.carrier||'-')+'</td><td>'+esc(u.Email||u.email||'-')+'</td></tr>').join('')+\n    '</tbody></table>';\n}\nasync function loadPreview(){\n  const u=encodeURIComponent(userSelect.value||'');\n  statusEl.textContent='Loading report...';\n  const r=await fetch('/api/report?user='+u);\n  const data=await r.json();\n  if(!r.ok){statusEl.innerHTML='<span class=err>'+esc(data.error||'Failed')+'</span>';return;}\n  preview.textContent=data.text||'';\n  frame.srcdoc=data.html||'<p>No HTML</p>';\n  statusEl.innerHTML='<span class=ok>Preview loaded.</span>';\n}\nasync function sendNow(){\n  const u=userSelect.value||'';\n  statusEl.textContent='Sending...';\n  const r=await fetch('/api/send-test',{method:'POST',headers:{'Content-Type':'application/json'},body:JSON.stringify({user:u})});\n  const data=await r.json();\n  if(data.ok){statusEl.innerHTML='<span class=ok>'+esc(data.message)+'</span>';}\n  else {statusEl.innerHTML='<span class=err>'+esc(data.error||'Send failed')+'</span>';}\n}\ndocument.getElementById('previewBtn').onclick=loadPreview;\ndocument.getElementById('sendBtn').onclick=sendNow;\nrenderUsers();\nif(users.length) loadPreview();\n");
        sb.Append("</script></body></html>");
        return sb.ToString();
    }

    private sealed class SendTestRequest
    {
        public string? User { get; set; }
    }
}
