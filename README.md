# TeamTicker 🏆

**TeamTicker** is a free, self-hosted .NET app that sends you (or your friends/family) a daily SMS-style report for your favorite pro sports teams.

It pulls live data from ESPN's public endpoints (no API key required) and builds a "graphic" text card with:

- Last night's score (W/L, score, opponent) + a little score bar
- Current record and streak
- Standings position (division/conference summary)
- Games behind / seed
- Playoff-picture snapshot (where your team sits in the conference)
- Magic number (or elimination number) context
- A "root for" hint when outside the playoff line
- Next game

It can also generate a nice HTML report card you can open on your phone.

Built for your Cleveland teams out of the box: **Cavaliers, Guardians, Browns**.

## Why this is "free"

- No paid sports API (uses ESPN public endpoints).
- Runs on your own Linux server.
- Two free/low-cost SMS options:
  - **Console mode (default):** prints the report (and writes an HTML file). Great for testing, cron + email, or just checking locally.
  - **Email-to-SMS gateway:** uses your own SMTP account (e.g. Gmail app password) to send to your carrier's SMS gateway address (e.g. `number@vtext.com`). No Twilio bill.
  - **Twilio (optional):** most reliable, but not free.

## Requirements

- .NET 10 SDK (to build/run from source) or .NET 10 runtime
- Linux (works anywhere .NET runs)
- Internet access to reach ESPN

## Quick start

```bash
cd /home/millhouse/team-ticker

# 1) Create a sample config
dotnet run --project src/TeamTicker/TeamTicker.csproj -- init

# 2) Edit the config
$EDITOR config/config.json

# 3) Run a dry-run (prints the report, does NOT send SMS)
dotnet run --project src/TeamTicker/TeamTicker.csproj -- --config config/config.json --dry-run --force

# 4) Run for real (sends via the configured provider)
dotnet run --project src/TeamTicker/TeamTicker.csproj -- --config config/config.json run-once --force

# 5) Start the local web dashboard (LAN)
dotnet run --project src/TeamTicker/TeamTicker.csproj -- --config config/config.json web --port 8787
```

## Configuration

`config/config.json`:

```json
{
  "sendHourLocal": 8,
  "sendMinuteLocal": 0,
  "timeZone": "America/New_York",
  "sms": {
    "provider": "console",
    "twilioAccountSid": "AC...",
    "twilioAuthToken": "...",
    "twilioFromNumber": "+15551234567",
    "emailGateway": {
      "smtpHost": "smtp.gmail.com",
      "smtpPort": 587,
      "useSsl": true,
      "username": "you@gmail.com",
      "password": "app-password-here",
      "fromAddress": "you@gmail.com",
      "gateways": {
        "12165551234": "12165551234@vtext.com"
      }
    }
  },
  "users": [
    {
      "name": "Me",
      "phone": "+12165551234",
      "enabled": true,
      "teams": [
        { "sport": "basketball", "league": "nba", "teamId": "5", "displayName": "Cleveland Cavaliers" },
        { "sport": "baseball",   "league": "mlb", "teamId": "5", "displayName": "Cleveland Guardians" },
        { "sport": "football",   "league": "nfl", "teamId": "5", "displayName": "Cleveland Browns" }
      ]
    }
  ]
}
```

### Teams

TeamTicker uses ESPN team IDs/slugs. For Cleveland teams:

| Team | League | Team ID |
|---|---|---|
| Cleveland Cavaliers | nba | 5 |
| Cleveland Guardians | mlb | 5 |
| Cleveland Browns | nfl | 5 |

You can also use a slug like `cle` in many cases. To add other teams, find the team on ESPN and grab its ID/slug from the URL, or use the ESPN team endpoint:
`https://site.api.espn.com/apis/site/v2/sports/{sport}/{league}/teams/{id-or-slug}`.

Supported leagues (ESPN): `nba`, `wnba`, `nfl`, `mlb`, `nhl` (sport is inferred if omitted: basketball/football/baseball/hockey).

### SMS providers

#### 1) `console` (default, free)
Prints the message to the terminal and writes an HTML report to `./reports/`. No SMS is sent.

#### 2) `email-gateway` (free-ish, uses your SMTP)
Sends the report via SMTP to a carrier SMS/MMS gateway. You can either:
- set `carrier` on each user (`tmobile`, `att`, `verizon`), or
- add an explicit per-number mapping in `sms.emailGateway.gateways`.

Common gateways (US):
- Verizon: `number@vzwpix.com` (MMS, recommended) / `number@vtext.com` (SMS)
- AT&T: `number@mms.att.net` (MMS) / `number@txt.att.net` (SMS)
- T-Mobile: `number@tmomail.net` (SMS/MMS gateway)
- Google Fi: `number@msg.fi.google.com`

Gmail works with an **App Password** (recommended). This option is convenient but carrier gateways can be unreliable for long/formatted messages. TeamTicker now sends a compact SMS text for better delivery and can also email the full HTML report when `user.email` is set.

#### 3) `twilio` (reliable, paid)
Set `provider` to `twilio` and fill in the Twilio credentials (or use env vars):

```bash
export TEAMTICKER_TWILIO_SID=AC...
export TEAMTICKER_TWILIO_TOKEN=...
export TEAMTICKER_TWILIO_FROM=+15551234567
```

## Running daily

### Option A: built-in daemon
Runs forever and checks once per day at the configured time (it will only send on game days and skip offseason teams):

```bash
dotnet run --project src/TeamTicker/TeamTicker.csproj -- --config config/config.json daemon
```

### Option B: local web dashboard (LAN)
Start a small local web page to preview/send reports from your network:

```bash
dotnet run --project src/TeamTicker/TeamTicker.csproj -- --config config/config.json web --port 8787
```

Then open `http://<your-server-lan-ip>:8787/`.

### Option B: systemd timer (recommended on a server)
Use `run-once` from a systemd timer/cron so it only runs when needed.

Example systemd service (`/etc/systemd/system/teamticker.service`):

```ini
[Unit]
Description=TeamTicker daily sports report
After=network-online.target
Wants=network-online.target

[Service]
Type=oneshot
WorkingDirectory=/home/millhouse/team-ticker
ExecStart=/usr/bin/dotnet run --project src/TeamTicker/TeamTicker.csproj -- --config config/config.json run-once
User=millhouse
```

Example timer (`/etc/systemd/system/teamticker.timer`):

```ini
[Unit]
Description=Run TeamTicker every morning

[Timer]
OnCalendar=*-*-* 08:00:00
Persistent=true
Timezone=America/New_York

[Install]
WantedBy=timers.target
```

Then:

```bash
sudo systemctl daemon-reload
sudo systemctl enable --now teamticker.timer
```

### Option C: cron

```cron
0 8 * * * cd /home/millhouse/team-ticker && /usr/bin/dotnet run --project src/TeamTicker/TeamTicker.csproj -- --config config/config.json run-once >> /home/millhouse/team-ticker/teamticker.log 2>&1
```

## Output

- **SMS/text card**: printed to console (and sent if a real provider is configured).
- **HTML report**: written to `./reports/report-<user>-<timestamp>.html`.

## Notes / limitations

- "Last night's score" means the most recent completed game from yesterday (local time). If there wasn't a game last night, it shows the most recent completed game.
- Magic/elimination numbers are calculated from standings (standard formula). They are a helpful guide, not an official clinch calculation (tiebreakers can be complex).
- ESPN endpoints are unofficial/public; fields can occasionally change.
- Email-to-SMS gateways can be flaky depending on carrier.

## Project layout

```
src/TeamTicker/
  Configuration/   # config load + sample writer
  Models/          # config and report models
  Services/        # ESPN client, report builder, SMS senders, scheduler
  Rendering/       # text "graphic" card + HTML report
```

## Name

**TeamTicker** — a little daily ticker tape for your teams.
