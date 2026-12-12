using System.Net;
using System.Text.Json;
using TeamTicker.Configuration;
using TeamTicker.Models;
using TeamTicker.Services;

namespace TeamTicker.Web;

public static class WebDashboard
{
    private static readonly JsonSerializerOptions JsonOpts = new() { PropertyNameCaseInsensitive = true };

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
                users = cfg.Users.Select((u, i) => new { index = i, u.Name, u.Phone, u.Carrier, u.Email, u.Enabled, teams = u.Teams.Select(t => new { t.Sport, t.League, t.TeamId, t.DisplayName }) })
            });
        });

        app.MapGet("/api/users", () =>
        {
            var cfg = SafeLoad(configPath);
            return Results.Json(cfg.Users.Select((u, i) => new { index = i, u.Name, u.Phone, u.Carrier, u.Email, u.Enabled, teams = u.Teams.Select(t => new { t.Sport, t.League, t.TeamId, t.DisplayName }) }));
        });

        app.MapPost("/api/users", async (HttpContext ctx) =>
        {
            try
            {
                var input = await JsonSerializer.DeserializeAsync<UserConfig>(ctx.Request.Body, JsonOpts) ?? new UserConfig();
                NormalizeUser(input);
                ValidateUser(input);

                var cfg = SafeLoad(configPath);
                cfg.Users.Add(input);
                ConfigStore.Save(configPath, cfg);
                return Results.Json(new { ok = true, message = $"Added user '{input.Name}'.", users = SafeUsers(configPath) });
            }
            catch (Exception ex)
            {
                return Results.BadRequest(new { ok = false, error = ex.Message });
            }
        });

        app.MapPut("/api/users/{index:int}", async (int index, HttpContext ctx) =>
        {
            try
            {
                var input = await JsonSerializer.DeserializeAsync<UserConfig>(ctx.Request.Body, JsonOpts) ?? new UserConfig();
                NormalizeUser(input);
                ValidateUser(input);

                var cfg = SafeLoad(configPath);
                if (index < 0 || index >= cfg.Users.Count) return Results.NotFound(new { ok = false, error = "User not found." });
                cfg.Users[index] = input;
                ConfigStore.Save(configPath, cfg);
                return Results.Json(new { ok = true, message = $"Updated user '{input.Name}'.", users = SafeUsers(configPath) });
            }
            catch (Exception ex)
            {
                return Results.BadRequest(new { ok = false, error = ex.Message });
            }
        });

        app.MapDelete("/api/users/{index:int}", (int index) =>
        {
            try
            {
                var cfg = SafeLoad(configPath);
                if (index < 0 || index >= cfg.Users.Count) return Results.NotFound(new { ok = false, error = "User not found." });
                var removed = cfg.Users[index].Name;
                cfg.Users.RemoveAt(index);
                ConfigStore.Save(configPath, cfg);
                return Results.Json(new { ok = true, message = $"Removed user '{removed}'.", users = SafeUsers(configPath) });
            }
            catch (Exception ex)
            {
                return Results.BadRequest(new { ok = false, error = ex.Message });
            }
        });

        app.MapGet("/api/report", async (string? user) =>
        {
            var cfg = SafeLoad(configPath);
            var target = ResolveUser(cfg, user);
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
            var body = await JsonSerializer.DeserializeAsync<SendTestRequest>(ctx.Request.Body, JsonOpts) ?? new SendTestRequest();
            var target = ResolveUser(cfg, body.User);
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

    private static UserConfig? ResolveUser(AppConfig cfg, string? user)
    {
        if (!string.IsNullOrWhiteSpace(user) && int.TryParse(user, out var idx))
        {
            if (idx >= 0 && idx < cfg.Users.Count) return cfg.Users[idx];
        }
        return cfg.Users.FirstOrDefault(u => u.Enabled && (string.IsNullOrWhiteSpace(user) || string.Equals(u.Name, user, StringComparison.OrdinalIgnoreCase)))
               ?? cfg.Users.FirstOrDefault(u => string.IsNullOrWhiteSpace(user) || string.Equals(u.Name, user, StringComparison.OrdinalIgnoreCase))
               ?? cfg.Users.FirstOrDefault(u => u.Enabled)
               ?? cfg.Users.FirstOrDefault();
    }

    private static object SafeUsers(string configPath)
    {
        var cfg = SafeLoad(configPath);
        return cfg.Users.Select((u, i) => new { index = i, u.Name, u.Phone, u.Carrier, u.Email, u.Enabled, teams = u.Teams.Select(t => new { t.Sport, t.League, t.TeamId, t.DisplayName }) }).ToList();
    }

    private static void NormalizeUser(UserConfig u)
    {
        u.Name = (u.Name ?? "").Trim();
        u.Phone = (u.Phone ?? "").Trim();
        u.Email = string.IsNullOrWhiteSpace(u.Email) ? null : u.Email.Trim();
        u.Carrier = ConfigStore.NormalizeCarrier(u.Carrier);
        u.Teams ??= new List<TeamConfig>();
        foreach (var t in u.Teams)
        {
            t.League = (t.League ?? "").Trim().ToLowerInvariant();
            t.TeamId = (t.TeamId ?? "").Trim();
            t.Sport = (t.Sport ?? "").Trim().ToLowerInvariant();
            t.DisplayName = string.IsNullOrWhiteSpace(t.DisplayName) ? null : t.DisplayName.Trim();
            if (string.IsNullOrWhiteSpace(t.Sport))
            {
                t.Sport = t.League switch
                {
                    "nba" or "wnba" => "basketball",
                    "nfl" => "football",
                    "mlb" => "baseball",
                    "nhl" => "hockey",
                    _ => t.League
                };
            }
        }
    }

    private static void ValidateUser(UserConfig u)
    {
        if (string.IsNullOrWhiteSpace(u.Name)) throw new InvalidOperationException("Name is required.");
        if (string.IsNullOrWhiteSpace(u.Phone)) throw new InvalidOperationException("Phone number is required.");
        var digits = new string(u.Phone.Where(char.IsDigit).ToArray());
        if (digits.Length < 10) throw new InvalidOperationException("Phone number looks invalid.");
        if (u.Teams.Count == 0) throw new InvalidOperationException("Add at least one team.");
        foreach (var t in u.Teams)
        {
            if (string.IsNullOrWhiteSpace(t.League)) throw new InvalidOperationException("Each team needs a league (nba/nfl/mlb/nhl).");
            if (string.IsNullOrWhiteSpace(t.TeamId)) throw new InvalidOperationException("Each team needs a teamId (ESPN team id/slug).");
        }
        var allowedCarriers = new HashSet<string?>(StringComparer.OrdinalIgnoreCase) { null, "", "tmobile", "att", "verizon", "googlefi" };
        if (!allowedCarriers.Contains(u.Carrier))
            throw new InvalidOperationException("Carrier must be one of: tmobile, att, verizon, googlefi (or blank).");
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
        var usersJson = JsonSerializer.Serialize(cfg.Users.Select((u, i) => new { index = i, u.Name, u.Phone, u.Carrier, u.Email, u.Enabled, teams = u.Teams.Select(t => new { t.Sport, t.League, t.TeamId, t.DisplayName }) }));
        var sb = new System.Text.StringBuilder();
        sb.Append("<!doctype html><html><head><meta charset='utf-8'/><meta name='viewport' content='width=device-width,initial-scale=1'/>");
        sb.Append("<title>TeamTicker</title><style>");
        sb.Append("body{font-family:system-ui,-apple-system,Segoe UI,Roboto,Arial,sans-serif;margin:0;background:#0b1020;color:#e5e7eb}");
        sb.Append(".wrap{max-width:1200px;margin:0 auto;padding:24px}.card{background:#121a2e;border:1px solid #26324d;border-radius:14px;padding:16px;margin:12px 0}");
        sb.Append("h1{margin:0 0 6px;font-size:28px}h3{margin:0 0 10px}.muted{color:#9fb0cc}.row{display:flex;gap:12px;flex-wrap:wrap;align-items:end}");
        sb.Append("label{display:block;font-size:12px;color:#9fb0cc;margin-bottom:4px}input,select,button,textarea{background:#0f172a;color:#e5e7eb;border:1px solid #334155;border-radius:8px;padding:10px 12px;font:inherit}");
        sb.Append("input[type='checkbox']{width:auto;padding:0}textarea{width:100%;min-height:90px}");
        sb.Append("button{cursor:pointer;background:#1d4ed8;border-color:#1d4ed8;font-weight:600}button.secondary{background:#0f172a;border-color:#334155}button.danger{background:#7f1d1d;border-color:#991b1b}");
        sb.Append("pre{white-space:pre-wrap;background:#0a0f1e;border:1px solid #223047;border-radius:10px;padding:12px;overflow:auto}");
        sb.Append(".grid{display:grid;grid-template-columns:1.1fr .9fr;gap:16px}@media(max-width:1000px){.grid{grid-template-columns:1fr}}");
        sb.Append(".pill{display:inline-block;padding:2px 8px;border-radius:999px;background:#1e293b;color:#cbd5e1;font-size:12px;margin-left:8px}");
        sb.Append(".ok{color:#86efac}.err{color:#fca5a5}table{width:100%;border-collapse:collapse}th,td{padding:8px;border-bottom:1px solid #223047;text-align:left;font-size:14px;vertical-align:top}");
        sb.Append("code{background:#0a0f1e;padding:2px 6px;border-radius:6px}.small{font-size:12px}.actions{display:flex;gap:8px;flex-wrap:wrap}");
        sb.Append(".team-row{display:grid;grid-template-columns:120px 100px 100px 1fr auto;gap:8px;margin-bottom:8px}@media(max-width:800px){.team-row{grid-template-columns:1fr 1fr}}");
        sb.Append("</style></head><body><div class='wrap'>");
        sb.Append("<div class='card'><h1>TeamTicker <span class='pill'>local web UI</span></h1>");
        sb.Append("<div class='muted'>Served on your local network. Port: <code>").Append(port).Append("</code> &bull; Config: <code>")
          .Append(WebUtility.HtmlEncode(configPath)).Append("</code></div></div>");

        sb.Append("<div class='card'><div class='row'><div><label>User</label><select id='userSelect'></select></div>");
        sb.Append("<div><button id='previewBtn' class='secondary'>Preview report</button></div>");
        sb.Append("<div><button id='sendBtn'>Send test/report now</button></div><div id='status' class='muted'></div></div>");
        sb.Append("<div class='muted' style='margin-top:10px'>Normal scheduled runs only send around game days and skip offseason teams. This button forces a real send now.</div></div>");

        sb.Append("<div class='grid'><div class='card'><h3>Users</h3><div id='users'></div>");
        sb.Append("<p class='muted small' style='margin-top:10px'>Manage users here. Changes are saved to <code>config.json</code>. Carrier options: <code>tmobile</code>, <code>att</code>, <code>verizon</code>, <code>googlefi</code>.</p></div>");
        sb.Append("<div class='card'><h3 id='formTitle'>Add user</h3>");
        sb.Append("<div class='row'><div style='flex:1;min-width:180px'><label>Name</label><input id='name' placeholder='Name'/></div>");
        sb.Append("<div style='flex:1;min-width:180px'><label>Phone (+1...)</label><input id='phone' placeholder='+12165551234'/></div></div>");
        sb.Append("<div class='row' style='margin-top:10px'><div style='flex:1;min-width:160px'><label>Carrier</label><select id='carrier'><option value=''> (none)</option><option value='tmobile'>tmobile</option><option value='att'>att</option><option value='verizon'>verizon</option><option value='googlefi'>googlefi</option></select></div>");
        sb.Append("<div style='flex:1;min-width:220px'><label>Email (optional, gets full HTML report)</label><input id='email' placeholder='you@example.com'/></div>");
        sb.Append("<div><label>Enabled</label><input id='enabled' type='checkbox' checked/></div></div>");
        sb.Append("<div style='margin-top:14px'><label>Teams</label><div id='teams'></div><div style='margin-top:8px'><button id='addTeamBtn' class='secondary' type='button'>+ Add team</button></div>");
        sb.Append("<div class='muted small' style='margin-top:8px'>Use ESPN league/team IDs (e.g. nba/5 Cavs, mlb/5 Guardians, nfl/5 Browns).</div></div>");
        sb.Append("<div class='actions' style='margin-top:14px'><button id='saveUserBtn' type='button'>Save user</button><button id='resetBtn' class='secondary' type='button'>Clear / New</button></div>");
        sb.Append("<div id='formStatus' class='muted' style='margin-top:10px'></div></div></div>");

        sb.Append("<div class='card'><h3>Preview (text)</h3><pre id='preview'>Click \"Preview report\" to load...</pre></div>");
        sb.Append("<div class='card'><h3>Preview (HTML report card)</h3><iframe id='htmlFrame' style='width:100%;min-height:520px;border:1px solid #223047;border-radius:10px;background:white'></iframe></div>");
        sb.Append("</div><script>");
        sb.Append("let users = ").Append(usersJson).Append(";");
        sb.Append("let editingIndex = null;");
        sb.Append(@"
const userSelect=document.getElementById('userSelect');
const usersDiv=document.getElementById('users');
const preview=document.getElementById('preview');
const frame=document.getElementById('htmlFrame');
const statusEl=document.getElementById('status');
const formStatus=document.getElementById('formStatus');
function esc(s){return (s??'').toString().replace(/&/g,'&amp;').replace(/</g,'&lt;').replace(/>/g,'&gt;').replace(/""/g,'&quot;').replace(/'/g,'&#39;');}
function teamRow(t){
  const sport=t?.sport||t?.Sport||''; const league=t?.league||t?.League||''; const teamId=t?.teamId||t?.TeamId||''; const displayName=t?.displayName||t?.DisplayName||'';
  return `<div class='team-row'>
    <div><label>Sport</label><input class='t-sport' value='${esc(sport)}' placeholder='basketball'/></div>
    <div><label>League</label><input class='t-league' value='${esc(league)}' placeholder='nba'/></div>
    <div><label>Team ID</label><input class='t-teamid' value='${esc(teamId)}' placeholder='5'/></div>
    <div><label>Display name</label><input class='t-name' value='${esc(displayName)}' placeholder='Cleveland Cavaliers'/></div>
    <div style='display:flex;align-items:end'><button type='button' class='secondary' onclick='this.closest("".team-row"").remove()'>Remove</button></div>
  </div>`;
}
function renderTeams(teams){ document.getElementById('teams').innerHTML = (teams&&teams.length?teams:[{sport:'basketball',league:'nba',teamId:'5',displayName:'Cleveland Cavaliers'}]).map(teamRow).join(''); }
function getTeams(){
  return Array.from(document.querySelectorAll('.team-row')).map(r=>({
    sport:r.querySelector('.t-sport').value.trim(),
    league:r.querySelector('.t-league').value.trim(),
    teamId:r.querySelector('.t-teamid').value.trim(),
    displayName:r.querySelector('.t-name').value.trim() || null
  })).filter(t=>t.league || t.teamId || t.displayName || t.sport);
}
function renderUsers(){
  const opts = users.map((u,i)=>`<option value='${i}'>${esc(u.name||'User '+(i+1))}${u.enabled?'':' (disabled)'}</option>`).join('');
  userSelect.innerHTML = opts || '<option value="">(no users)</option>';
  usersDiv.innerHTML = `<table><thead><tr><th>Name</th><th>Phone</th><th>Carrier</th><th>Email</th><th>Teams</th><th>Actions</th></tr></thead><tbody>`+
    users.map((u,i)=>`<tr><td>${esc(u.name)}</td><td>${esc(u.phone)}</td><td>${esc(u.carrier||'-')}</td><td>${esc(u.email||'-')}</td><td>${esc((u.teams||[]).map(t=>t.displayName||((t.league||'')+' '+(t.teamId||''))).join(', '))}</td><td class='actions'><button class='secondary' onclick='editUser(${i})'>Edit</button><button class='danger' onclick='deleteUser(${i})'>Remove</button></td></tr>`).join('')+
    `</tbody></table>`;
}
function resetForm(){
  editingIndex=null; document.getElementById('formTitle').textContent='Add user';
  document.getElementById('name').value=''; document.getElementById('phone').value=''; document.getElementById('carrier').value='tmobile';
  document.getElementById('email').value=''; document.getElementById('enabled').checked=true;
  renderTeams([]); formStatus.textContent='';
}
window.editUser=function(i){
  const u=users[i]; if(!u) return; editingIndex=i;
  document.getElementById('formTitle').textContent='Edit user';
  document.getElementById('name').value=u.name||''; document.getElementById('phone').value=u.phone||''; document.getElementById('carrier').value=u.carrier||'';
  document.getElementById('email').value=u.email||''; document.getElementById('enabled').checked=!!u.enabled;
  renderTeams(u.teams||[]); formStatus.textContent='Editing '+(u.name||('user #'+i));
}
window.deleteUser=async function(i){
  const u=users[i]; if(!u) return;
  if(!confirm(`Remove user '${u.name}'? This updates config.json.`)) return;
  formStatus.textContent='Removing...';
  const r=await fetch('/api/users/'+i,{method:'DELETE'});
  const data=await r.json();
  if(!r.ok||!data.ok){ formStatus.innerHTML='<span class=err>'+esc(data.error||'Delete failed')+'</span>'; return; }
  users=data.users||[]; renderUsers(); resetForm(); formStatus.innerHTML='<span class=ok>'+esc(data.message)+'</span>';
}
async function saveUser(){
  const payload={ name:document.getElementById('name').value.trim(), phone:document.getElementById('phone').value.trim(), carrier:document.getElementById('carrier').value, email:document.getElementById('email').value.trim()||null, enabled:document.getElementById('enabled').checked, teams:getTeams() };
  formStatus.textContent='Saving...';
  const url = editingIndex===null ? '/api/users' : '/api/users/'+editingIndex;
  const method = editingIndex===null ? 'POST' : 'PUT';
  const r=await fetch(url,{method,headers:{'Content-Type':'application/json'},body:JSON.stringify(payload)});
  const data=await r.json();
  if(!r.ok||!data.ok){ formStatus.innerHTML='<span class=err>'+esc(data.error||'Save failed')+'</span>'; return; }
  users=data.users||[]; renderUsers();
  const msg=data.message||'Saved.';
  resetForm(); formStatus.innerHTML='<span class=ok>'+esc(msg)+'</span>';
}
async function loadPreview(){
  const u=encodeURIComponent(userSelect.value||'');
  statusEl.textContent='Loading report...';
  const r=await fetch('/api/report?user='+u);
  const data=await r.json();
  if(!r.ok){statusEl.innerHTML='<span class=err>'+esc(data.error||'Failed')+'</span>';return;}
  preview.textContent=data.text||'';
  frame.srcdoc=data.html||'<p>No HTML</p>';
  statusEl.innerHTML='<span class=ok>Preview loaded.</span>';
}
async function sendNow(){
  const u=userSelect.value||'';
  statusEl.textContent='Sending...';
  const r=await fetch('/api/send-test',{method:'POST',headers:{'Content-Type':'application/json'},body:JSON.stringify({user:u})});
  const data=await r.json();
  if(data.ok){statusEl.innerHTML='<span class=ok>'+esc(data.message)+'</span>';}
  else {statusEl.innerHTML='<span class=err>'+esc(data.error||'Send failed')+'</span>';}
}
document.getElementById('previewBtn').onclick=loadPreview;
document.getElementById('sendBtn').onclick=sendNow;
document.getElementById('saveUserBtn').onclick=saveUser;
document.getElementById('resetBtn').onclick=resetForm;
document.getElementById('addTeamBtn').onclick=()=>{document.getElementById('teams').insertAdjacentHTML('beforeend', teamRow({sport:'basketball',league:'nba',teamId:'',displayName:''}));};
renderUsers(); resetForm(); if(users.length) loadPreview();
");
        sb.Append("</script></body></html>");
        return sb.ToString();
    }

    private sealed class SendTestRequest
    {
        public string? User { get; set; }
    }
}
