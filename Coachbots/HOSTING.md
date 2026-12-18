# Hosting Coachbots for friends

The game server runs on your PC. A Cloudflare named tunnel gives it a permanent `https://` address that friends' games connect to. Nothing on your router changes, and your home IP address stays hidden.

You need a Cloudflare account (free) and a domain on it. The examples use `play.example.com`; use your own name everywhere.

## One-time setup

### 1. Put a domain on Cloudflare
- If you have a domain already, add it at dash.cloudflare.com (**Add a domain**) and switch its nameservers to the two Cloudflare gives you.
- If you don't, buy one in the dashboard under **Domain Registration → Register Domains** (about $10 a year for a `.com`).

### 2. Install cloudflared

```powershell
winget install --id Cloudflare.cloudflared
```

Open a new terminal afterwards so `cloudflared` is found.

### 3. Create the tunnel
Sign in (a browser opens; pick your domain):

```powershell
cloudflared tunnel login
```

Create a tunnel named `coachbots`:

```powershell
cloudflared tunnel create coachbots
```

That prints a tunnel ID and saves a credentials file at `C:\Users\<you>\.cloudflared\<tunnel-id>.json`. Keep that file private; it is outside this repo.

Point your address at the tunnel:

```powershell
cloudflared tunnel route dns coachbots play.example.com
```

### 4. Write the tunnel's config
Create `C:\Users\<you>\.cloudflared\config.yml` with your tunnel ID and address:

```yaml
tunnel: <tunnel-id>
credentials-file: C:\Users\<you>\.cloudflared\<tunnel-id>.json
ingress:
  - hostname: play.example.com
    service: http://localhost:5280
  - service: http_status:404
```

WebSockets work through the tunnel without extra settings.

### 5. Add the public address to Google and Discord
Sign-in sends the browser back to the server, so both providers must know the new address. Keep the `localhost` entries for local testing.

- **Google** (console.cloud.google.com → APIs & Services → Credentials → your OAuth client → Authorized redirect URIs): add `https://play.example.com/auth/callback/google`.
  - While the consent screen is in **Testing**, only the test users you list can sign in. For "anyone can play", publish the app (OAuth consent screen → **Publish app**). The basic profile scope needs no review.
- **Discord** (discord.com/developers → your application → OAuth2 → Redirects): add `https://play.example.com/auth/callback/discord`.

## Each time you host

Two terminals, both left running.

**The tunnel:**

```powershell
cloudflared tunnel run coachbots
```

**The server**, from `Coachbots.Dev\Server`:

```powershell
.\run-public.ps1 -PublicUrl https://play.example.com
```

That builds the server and runs it without the test sign-in. It reads `ANTHROPIC_API_KEY`, `GOOGLE_CLIENT_ID`, `GOOGLE_CLIENT_SECRET`, `DISCORD_CLIENT_ID` and `DISCORD_CLIENT_SECRET` from your Windows user environment, as now.

Check it from any browser: `https://play.example.com/` should answer `Coachbots server · protocol …`.

To stop hosting, press Ctrl-C in both terminals. Your PC must stay awake while friends play.

## Game settings

Every number the two games use (damage, speeds, prices, money, SALVO's shot clock, and so on) is in two text files on the server:

- `Coachbots.Dev\Server\data\settings\arena.json`
- `Coachbots.Dev\Server\data\settings\salvo.json`

The server writes them the first time it starts, with every setting at its default. To change one, edit the file in any text editor, save it, and restart the server (Ctrl+C, then `.\run-public.ps1` again). Every game on that server uses the new numbers, and players' games follow the server's settings while they're connected, whatever their own settings are.

- Lines starting with `//` are notes. A changed value is marked `// default ...` the next time Unity writes the file.
- Delete a line to go back to that setting's default; delete the file to go back to all of them.
- A typo or a wrong kind of value (text where a number goes) is reported in the server's log at start, and that line is skipped.
- Things each room or arena picks for itself aren't in the files: the arena's size, cover and spawn points (they come with each arena layout), teams, drones, see-through cover, and SALVO's number of rounds.
- A different folder: `--settings D:\my-settings` when starting the server.

**In Unity:** the same settings are the assets `Arena Settings` and `SALVO Settings` in `Assets/Coachbots/Resources/Settings`. Local play uses them as soon as you press Play. Any change in their Inspector also rewrites the server's files above, ready for the next restart. If you edited a file by hand, **Import the server's file** in the Inspector brings it into the asset (otherwise the next change in Unity writes over it).

**Friends hosting their own server** edit their own copies of these files; nobody needs Unity for it.

## Giving friends the game

In Unity: **Coachbots → Build Friend Build (Windows)...**, enter `https://play.example.com`, and build. It makes one file to send: `Coachbots/Builds/Coachbots.zip` (about 40 MB). Friends extract it and run `Coachbots.exe` in the `Coachbots` folder inside; Windows may show a "protected your PC" prompt for an unsigned game (**More info → Run anyway**).

The address is baked into the build, and friends can change it on the PLAY ONLINE screen if yours ever changes. Friends need nothing else: no Unity, no .NET, no API key. Every AI call happens on your server.

Single-player coaching in a friend build is off, because it uses your local developer setup. Online coaching works.

### Updates (no more re-sending the zip)

Every friend build is also published as an update on your server: it goes into `Coachbots.Dev\Server\data\updates` (the zip as `Coachbots-<version>.zip` plus `latest.json`; the version is the build's date and time on your own clock, like `20261217222500` for 10:25 PM on December 17). No server restart needed. Any friend's game that has the updater shows **NEW VERSION · UPDATE (U)** on its title screen; one click downloads it (checked against its SHA-256), the game closes, swaps in the new files and starts again. Only the game's own files are replaced; their bots, sign-in and settings live elsewhere and stay.

- Games built before 2026-12-17 (16:00) don't have the updater: send those friends one zip by hand, the last time.
- The update comes from the server the game is set to (your tunnel), about 40 MB per friend per update.
- The folder keeps the latest two zips (anyone halfway through a download can finish).
- If the game's folder can't be written to (say it's in Program Files), the title says so: move the folder, e.g. to the Desktop.
- A different folder: `--updates D:\my-updates` when starting the server. To stop offering an update, delete `latest.json`.

## Releasing a new version

Pushing a git tag named `release-...` makes a release. Ordinary pushes do nothing.

The easy way: double-click `Coachbots.Dev\Release.cmd`. It shows the commit that is checked out, asks, pushes it,
tags it `release-<date>-<time>` (local time) and pushes the tag. By hand: `git tag release-something` then
`git push origin release-something`.

The pushed tag opens a window (`Coachbots.Dev\release.ps1`) that:

1. Checks the tag is the commit that is checked out, that nothing is uncommitted, and that the tag reached GitHub.
   The build is made from the files on disk, so it stops if they are not what the tag says.
2. Builds the friend build. With the Unity editor open it builds inside it (not while in play mode); with the editor
   closed it starts Unity in the background.
3. Checks a new update was published.
4. Waits until nobody is connected (up to 30 minutes), restarts the server so it runs the same code, and checks it
   is offering the new version. If people are still playing after 30 minutes it leaves the server alone and says so.

Two things to know:

- An update built for a different protocol number than the running server is **held back**: the server does not
  offer it until it has been restarted on the same code. So friends never get a game the server cannot talk to.
- The hook lives in `.githooks`, and git on this PC is pointed at it with `git config core.hooksPath .githooks`.
  A fresh clone needs that command run once. The build and the server both run on this PC; nothing runs on GitHub.

`powershell -File Coachbots.Dev\release.ps1 -Tag release-something -DryRun` runs the checks and says what it would
do without building or restarting anything.

## What it costs you

- **AI calls** are on your Anthropic key. Each player gets about 60 live orders and 20 rewrites an hour. The server also stops all AI calls for the day once the total reaches **$10** (change it with `-DailyCap`).
- **Checking spend:** open `http://localhost:5280/admin/status` on the hosting PC. It only answers locally, never through the tunnel.
- **Logs:** daily files under `Coachbots.Dev\Server\data\logs\`.
- **Cloudflare:** the tunnel is free; the domain is the only cost.

## If something's wrong

| Symptom | Likely cause |
|---|---|
| Browser shows Cloudflare error 1033 or 502 | The tunnel is up but the server isn't running (or the other way round) |
| Sign-in ends on a "redirect_uri mismatch" page | The public callback address isn't added at Google or Discord, or `-PublicUrl` doesn't match it exactly |
| Google says "access blocked" for a friend | The consent screen is still in Testing and they aren't a listed test user |
| Game says it can't reach the server | Wrong address in the game (CHANGE SERVER on the PLAY ONLINE screen), or hosting is stopped |
| Orders or rewrites refused for everyone | The daily cap was reached; it resets the next day |

## Later: a cloud VM

The same server runs on a small Windows or Linux VM with .NET 10. Copy `Coachbots.Dev\Server\data\` across to keep accounts and bot libraries, set the same five environment variables there, and either run cloudflared on the VM with the same tunnel or point the domain at the VM with its own TLS.
