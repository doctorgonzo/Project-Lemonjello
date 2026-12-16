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

## Giving friends the game

In Unity: **Coachbots → Build Friend Build (Windows)...**, enter `https://play.example.com`, and build. It makes one file to send: `Coachbots/Builds/Coachbots.zip` (about 40 MB). Friends extract it and run `Coachbots.exe` in the `Coachbots` folder inside; Windows may show a "protected your PC" prompt for an unsigned game (**More info → Run anyway**).

The address is baked into the build, and friends can change it on the PLAY ONLINE screen if yours ever changes. Friends need nothing else: no Unity, no .NET, no API key. Every AI call happens on your server.

Single-player coaching in a friend build is off, because it uses your local developer setup. Online coaching works.

## What it costs you

- **AI calls** are on your Anthropic key. Each player gets about 60 live orders and 20 rewrites an hour. The server also stops all AI calls for the day once the total reaches **$5** (change it with `-DailyCap`).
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
