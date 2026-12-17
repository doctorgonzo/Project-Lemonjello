# Coachbots multiplayer plan

Draft, 2026-12-16. Nothing here is built yet. **Decisions marked 🎨 are yours** (creative or product calls). Decisions marked 🔧 are technical: I give a recommendation and the reason, and you can overrule it.

## Your decisions (2026-12-16)

| # | Decision | Your answer |
|---|---|---|
| D1 | Who plays whom | **Humans + AI fill-ins**: up to **4 humans** per room; empty robot seats are filled by AI-only bots |
| D2 | Finding each other | **Public lobby list** of open rooms |
| D3 | Identity | **Sign in with Google or Discord**; bot library stored on the server |
| D4 | Slow-mo order line | **Slow-mo budget**: opening the order line slows everyone to ×0.25, up to **10 s per player per match**; voice orders unaffected |
| D5 | Coaching break | **Timer, and "ready" ends it early** (length *(proposed: 90 s)*) |
| D6 | Secrecy | **Private during play, revealed after the match**: both sides' code diffs and orders on the results screen |
| D7 | Bots brought in | **Any bot from your saved library** |
| D8 | Format | **Room host picks** single match or best-of series |
| D9 | Spectators | **Anyone can watch** from the lobby (never sees private orders until the reveal) |
| D10 | AI cost | **Your key pays, with generous limits**: about **60 live orders and 20 code rewrites per player per hour** |
| D11 | Disconnects | **Robot fights on** with its current code and last order; the player can rejoin mid-match |
| D12 | Hosting | **Your PC first** (with a tunnel) while testing with friends, **then a cloud VM** |
| — | Web build | **Dropped** for now (designer 2026-12-16). Phase 7 is off the plan; §5 stays as reference only |

**Phase 3 decisions (2026-12-16):**
- **Second test player:** ParrelSync, a cloned project in a second editor.
- **Sign-in:** Google and Discord, built now in phase 3. You register both apps.
- **Entry point:** a new title menu with **PLAY LOCAL** and **PLAY ONLINE**, over a dimmed live match. The background watches a random live online room when one is playing, and falls back to local sample bots fighting when none is.
- **Empty seats:** filled with random sample bots.
- **Starting:** the host starts once every human is ready.
- **Seats:** players pick a free colored seat; in 2v2 that also picks the team.
- **Privacy:** public rooms only.

Still open, to decide when we reach them: lobby room settings (name, password option, max seats), and how the results-screen reveal looks.

---

## 1. What multiplayer means here

Today one person sits at one screen, picks every robot, and coaches all of them. Multiplayer means **each human owns and coaches their own robot(s)**:

- each player gives their own live orders during the match;
- each player writes their own coaching notes between rounds, and only their own bots get rewritten;
- the match plays out on every player's screen at the same time.

### 🎨 D1. Who plays whom?
- **A.** 1v1 only (two humans, one robot each) to start; more later.
- **B.** Up to 4 humans, one robot each (free-for-all or 2v2 human teams).
- **C.** Humans plus AI-only robots filling empty seats (the sample bots, or a player's saved bots playing unattended).

### 🎨 D2. How do players find each other?
- **A.** Private room codes ("join ABCD"), friends only.
- **B.** A public lobby list of open rooms.
- **C.** Automatic matchmaking queue (needs enough players online).
- **D.** A then B, then C later.

### 🎨 D3. Identity
- **A.** No accounts: type a display name, bots live with the session/room only.
- **B.** Lightweight accounts (name + password or e-mail link) so your bot library follows you between sessions and machines.
- **C.** Sign in with an existing provider (Google, Discord, Steam).

---

## 2. Architecture

### 🔧 T1. Authoritative game server (recommended)

One server process runs every match; clients send inputs and draw what the server tells them.

**Why not peer-to-peer lockstep** (each client simulates the same match from the same inputs, like our replays do)?
1. **AI-written bot code is compiled C#.** It must run inside our sandbox, and it can't run in a browser at all (see §5). A server can run it for everyone.
2. **The API key must never reach a player's machine.** All Claude calls (live orders, code coaching) have to happen server-side anyway.
3. **Cross-machine determinism isn't guaranteed.** Our match is deterministic on one machine, but `MathF.Sin/Cos/Atan2` and float behaviour can differ slightly between CPUs, browsers and Unity builds. A one-bit drift makes lockstep matches split apart. A server-run match can't desync.
4. **Cheating:** a client can't edit its robot's health or peek at the other coach's orders if it never holds the authoritative state.

**Why it's cheap for us:** `Coachbots.Api`, `Coachbots.Sim` and the sample bots are already engine-free. SimRunner already runs whole matches in plain .NET, and CoachHost already does the AI coaching, compiling and sandboxing outside Unity. The server reuses all of that unchanged.

### 🔧 T2. Server technology (recommended: plain .NET, not a headless Unity server)
- **Recommended:** a new `Coachbots.Server` project (ASP.NET Core, WebSockets), compiling the same shared sources as SimRunner and CoachHost. It's light to host, starts fast, and runs one thread pool for many rooms.
- **Alternative:** a headless Unity dedicated server with Netcode for GameObjects. It's heavier to host, and nothing in our match needs Unity on the server.
- **Consequence:** the client talks a small custom message protocol over WebSockets instead of using Netcode for GameObjects' synced objects. That suits us, because the viewer already draws from plain sim objects.

### 🔧 T3. Transport: WebSockets everywhere
Browsers can't open raw TCP/UDP sockets, so a web build has to use WebSockets ([Unity Web networking](https://docs.unity3d.com/Manual/webgl-networking.html)). Using WebSockets for the desktop build too gives one protocol and one server. They must be secure WebSockets (`wss://`) when the game is served over HTTPS.

### Data flow

```
 client (Unity, desktop or web)                server (Coachbots.Server, .NET)
 ─────────────────────────────                 ───────────────────────────────
 join room, pick bot, ready      ──────────►   room: seats, settings, bot picks
                                               Match.Step() 60×/s (same code as now)
 draw interpolated snapshots     ◄──────────   snapshot 20×/s: poses, parts, shots, drones, pickups
 effects / feed / popups         ◄──────────   SimEvents (reliable, in order)
 live order text (typed/voice)   ──────────►   Sonnet 5.5 translator → GiveOrders (cooldown enforced here)
 robot's radio reply             ◄──────────   (sent only to that robot's coach)
 coaching note between rounds    ──────────►   BotAuthor → compile → sandbox → player's library
 "new version ready" + diff      ◄──────────
```

**Bandwidth estimate:** about 1 KB per snapshot with 4 robots, 6 drones and a busy sky of shots, at 20 snapshots/s. That's about 20 KB/s per player, which is fine for any connection.

**Latency:** clients draw about 100 ms behind the newest snapshot and interpolate, so motion looks smooth. Robots are AI-driven, so nobody steers in real time and 100–200 ms of lag is invisible. Orders already take about 2 s to translate.

---

## 3. Decisions about the match itself

### 🎨 D4. The slow-motion order line
Single-player slows the match to ×0.25 while you type an order. With two humans that can't stay as it is.
- **A.** No slow-down in multiplayer: type fast or use voice.
- **B.** Anyone opening the order line slows the match for everyone (open to abuse; needs a per-player budget, e.g. 10 s of slow-mo per match).
- **C.** A limited number of short "timeouts" per player per match that pause everyone.

### 🎨 D5. Coaching break between rounds
- **A.** A fixed timer (e.g. 60 or 90 s) for everyone; the next round starts when it ends or when all players are ready.
- **B.** No timer: the round starts when everyone presses ready.
- **C.** Timer, plus "ready" ends it early.

### 🎨 D6. Can you see the other side's code and orders?
- **A.** Fully private: you see only your own bot's code, diff and orders (orders are already private in match reports).
- **B.** Revealed after the match (both diffs shown on the results screen).
- **C.** Always visible: a spectator-style "open book" mode.

### 🎨 D7. Which bots can a player bring?
- **A.** Start from a sample bot each session and coach it up during a series.
- **B.** Any bot from your saved library (needs D3 B or C so the library is stored on the server).
- **C.** A or B, chosen per room.

### 🎨 D8. Format
- **A.** Single matches.
- **B.** Best-of series (as now: arenas rotate, coaching between rounds).
- **C.** Both, room host picks.

### 🎨 D9. Spectators
- **A.** None at first.
- **B.** Anyone with the room code can watch (they see snapshots and the feed, not private orders).

### 🎨 D10. Who pays for the AI calls?
Every live order (~300 tokens on Sonnet 5.5) and every code rewrite (several thousand tokens) costs money on the key it runs on.
- **A.** Your key pays for everyone, with per-player limits (e.g. N rewrites and M orders per hour).
- **B.** Players bring their own Anthropic key (entered once, stored only on the server, never shown back).
- **C.** Free tier with tight limits, plus option B for more.

### 🎨 D11. Disconnects
- **A.** A dropped player's robot keeps fighting on its current code and orders; they can rejoin within the match.
- **B.** The match pauses up to N seconds for them to reconnect.
- **C.** A forfeit after N seconds.

---

## 4. Build phases

Each phase ends in something you can test. Sim-side checks run in SimRunner as now, and you do the Unity testing.

| # | Phase | What gets built | Done when |
|---|---|---|---|
| 0 | **Decisions** ✅ | Your answers to D1–D12 (table at the top) | Recorded in DESIGN.md |
| 1 | **Server skeleton** ✅ (2026-12-16) | `Coachbots.Server`: rooms, a WebSocket endpoint, runs a Match at 60 Hz, streams snapshots and events. A headless test client in SimRunner | A test client receives a full match whose final state matches the same match run locally |
| 2 | **Viewer refactor** ✅ (2026-12-16) | The viewer draws from a "match view" interface, fed either by a local Match (single-player, unchanged) or by network snapshots with interpolation | Single-player looks and plays exactly as now; the viewer can draw a server match |
| 3 | **Lobby and rooms** ✅ (2026-12-16, tested in Unity) | Create/join room (per D2), seat and robot pick, ready-up, start; per D3 for names/accounts | Two Unity clients on one PC play a server match with sample bots |
| 4 | **Live orders online** ✅ (2026-12-16, awaiting your Unity test) | Order line and voice send text to the server; the server translates (Sonnet 5.5) and applies orders with the cooldown; the reply goes to that coach only; slow-mo per D4 | Each player orders only their own robot; opponents never see the orders |
| 5 | **Code coaching online** ✅ (2026-12-16, awaiting your Unity test) | Server-side BotAuthor, compiler, sandbox and per-player library; coaching break per D5; diffs per D6; spend limits per D10; the best-of series (pulled forward from phase 6) | A player's note rewrites only their bot, and the new version fights next round |
| 6 | **Rematch, resilience** ✅ (2026-12-16, awaiting your Unity test) | REMATCH vote (decided 2026-12-16), rematches, reconnect per D11, spectators per D9 | A best-of-3 survives one client dropping and rejoining |
| ~~7~~ | ~~**Web build**~~ (dropped 2026-12-16) | See §5: browser WebSocket bridge, Web Speech voice, web-safe code paths | The game runs in Chrome against the server |
| 8 | **Hosting** ✅ (2026-12-16, built; tunnel setup and Unity test are yours) | Deploy the server (TLS/`wss`), static hosting for the web build, logging, spend caps and alerts | Friends can play from their own machines |

**Size, roughly:**
- Phases 1, 3 and 4 are medium.
- Phase 2 is the largest client change: the viewer currently reads `Match`/`Robot` objects directly in 80+ places.
- Phase 5 is mostly moving the existing CoachHost logic behind the server.
- Phase 8 depends on your hosting choice (🎨/🔧 D12).

### 🎨 D12. Hosting (a cost decision)
- **A.** Your own PC as the server while testing with friends (free; needs port forwarding or a tunnel).
- **B.** A small cloud VM (a few dollars to low tens of dollars a month).
- **C.** A managed container service that scales with players (more setup, pay per use).

---

## Phase 1 notes (built 2026-12-16)

- **Server:** `Coachbots.Dev/Server` (ASP.NET Core, .NET 10). Run it with `dotnet run -c Release` in that folder. It listens on `http://127.0.0.1:5280` (WebSocket at `/ws`), localhost only until sign-in exists.
- **Shared protocol:** `Assets/Coachbots/Scripts/Net` (engine-free `Coachbots.Net` assembly, compiled by Unity, the server and SimRunner). It has binary messages, `MatchSettings` and `MatchSetup` (builds a match from settings), and `Frame` snapshots carrying the events since the last frame.
- **Rooms:** create (the creator watches), list, watch (also mid-match), start, leave. A room that never started closes when empty. A running match keeps going with nobody watching, and a finished room closes 30 s after the end.
- **Loop:** 60 ticks/s, a frame every 3rd tick (20/s), about 630 bytes per frame with 4 robots and 3 drones (about 12 KB/s per watcher).
- **Checks:** `dotnet run -c Release -- net` in SimRunner (also part of the full run). It starts the real server and confirms:
  - streamed matches equal local runs frame for frame, with every event once and in order and the same final hash and result;
  - mid-match watchers get the same match;
  - server-picked random seeds and arenas replay;
  - 8 rooms at once stream correctly;
  - normal speed runs in real time;
  - bad settings and junk messages are refused without taking the server down.
- **Not yet:** seats and owned robots (phase 3); sample bots only, no saved/coached bots (phase 5); no Unity client (phase 2).

## Phase 2 notes (built 2026-12-16)

- **Approach (🔧):** a *mirror* match instead of rewriting the viewer. `MatchMirror` (Net) builds a real `Match` with placeholder bots and the server's names/chassis, never steps it, and copies each frame in. Between frames (3 ticks apart) positions and angles are interpolated tick by tick; parts and flags change on the frame; each event lands on its own tick. The viewer draws the mirror with no changes to its drawing code, and single-player still steps a local match exactly as before.
- **Playback:** `PlaybackClock` shows the match about 100 ms behind the newest frame and catches up after a stall. `NetClient` is the game's WebSocket connection (background tasks, messages drained once per game frame).
- **In Unity:** the W test path was replaced by the phase 3 title menu and lobby.
- **Checks:** the mirror equals the server's state on every frame (2,311 frames over 1v1, 4-robot and 2v2-with-6-drones matches); interpolated robots stay within 1.7 units of the truth; every event once, in order; right end tick and result, also for late watchers; playback paces correctly with jitter and recovers from a 400 ms stall; the game's NetClient plays a whole server match; an unreachable server fails with a reason.
- **Testing two players in Unity (from phase 3):** needs a second game instance. Options: Unity's own **Multiplayer Play Mode** package (extra virtual players inside one editor), **ParrelSync** (a cloned project in a second editor), or a standalone build next to the editor. To decide at phase 3.

## Phase 3 notes (built 2026-12-16)

- **Title menu:** PLAY LOCAL (the existing setup screen) and PLAY ONLINE, over a dimmed live match. The game asks the server for a room that is playing and watches it without signing in (a random one if several). With none, or no server, sample bots fight locally; it checks again every 5 s and after each match. The corner says LIVE · ROOM … or DEMO · SAMPLE BOTS.
- **Sign-in:** Google and Discord through the browser:
  1. The game opens `/auth/start` on the server.
  2. The provider signs the player in and sends the browser back to `/auth/callback/{provider}`.
  3. The server hands the browser to a one-time port on the game's own machine with a ticket.
  4. The game redeems the ticket with a secret only it knows (PKCE-style) and gets a 30-day session.
  - Accounts and sessions are in `Coachbots.Dev/Server/data/accounts.json` (gitignored).
  - The game keeps its session in `Library/CoachbotsSession.txt` in the editor (`CoachbotsSession-Player2.txt` and so on for Multiplayer Play Mode's extra players, told apart by their `-name` launch argument), and in the player data folder in builds.
- **Provider setup:** environment variables `GOOGLE_CLIENT_ID`, `GOOGLE_CLIENT_SECRET`, `DISCORD_CLIENT_ID`, `DISCORD_CLIENT_SECRET` (Windows user environment is read too). Redirect URIs: `http://localhost:5280/auth/callback/google` and `/discord`. Never in the repo.
- **Test sign-in (🔧):** with `--dev-auth` the server also accepts any typed name (shown as a name box on the sign-in screen). It is for local testing only; that flag also lets tests run rooms faster than real time. Run `dotnet run -c Release -- --dev-auth` in `Coachbots.Dev/Server`.
- **Lobby:** the public room list (playing rooms first), refreshed every 2 s. Click a room to join or watch it; CREATE ROOM makes "NAME'S ROOM" with you as host in seat 1. Sign out is here.
- **Room:**
  - The host edits mode, arena, drones and both radar settings. Every rule change un-readies everyone; shrinking the room moves people in removed seats to watching.
  - Players take any free seat (in 2v2, seats 1 and 3 are team 1) and pick a sample bot or random, then READY.
  - The host starts once everyone seated is ready. Empty seats get random sample bots.
  - The match plays full screen. Esc leaves the room; your robot fights on, and your seat is kept if you come back during the match.
  - After the match the room shows the result and is ready for another round. Seats of people who left are freed.
  - When the host leaves, a seated player (or a signed-in watcher) becomes host.
- **Reviewed by you (2026-12-16):**
  - Robots carry the player's name in human seats and the bot's name in AI seats: kept.
  - Watching needs no sign-in: kept.
  - The title demo picks a random mode (1v1, 3, 4 or 2v2) with 0-2 drones: kept.
  - Room name is always "NAME'S ROOM", with no rename: kept.
  - After a match or series: **changed to a REMATCH button** (phase 6). The result screen gets a REMATCH vote; once every player votes, the same seats, bots and settings go again. Until then the host can change settings.
- **Checks** (`dotnet run -c Release -- net`, also in the full run), against the real server with a fake Google/Discord:
  - Both browser sign-ins complete end to end. Tickets are useless without the game's secret and can't be reused. Bad providers and ports are refused. Cancelling at the provider is reported. Sign-out ends the session. A made-up token only watches.
  - Rooms list correctly. The creator hosts from seat 1. Taken seats and anonymous players are refused. Only the host starts, and only once all seated are ready.
  - 2v2 seats pick teams. Seats are locked mid-match. Only the host changes rules, and shrinking moves people to watching. Host handoff works.
  - A player who drops keeps their seat and rejoins the running match; while waiting, dropping frees the seat.
  - Every streamed match still equals the local run frame for frame.
- **Testing two players:** Unity's Multiplayer Play Mode (`com.unity.multiplayer.playmode` 3.0.0, installed). Window → Multiplayer → Multiplayer Play Mode, tick Player 2 (up to 4), press Play. ParrelSync was tried first and dropped: on Unity 6.7 its clone copy hit locked cache files and its folder linking failed.

## Phase 4 notes (built 2026-12-16)

- **Your phase 4 answers (2026-12-16):**
  - **Slow-mo cue:** name + slow-mo. Everyone sees "ANN IS GIVING ORDERS · SLOW-MO" while it's slowed.
  - **Slow-mo meter:** always in the HUD, a small bar by your robot's panel for the whole match.
  - **2v2:** you order your own robot only; AI teammates can't be ordered.
  - **Order limit:** always shown on the order line ("42 ORDERS LEFT THIS HOUR"), blocked at zero.
- **Keys online:** T opens the order line for your own robot (no Tab switching), and that slows the match for everyone. Holding V talks without slowing it. Esc cancels. Watchers get no order line.
- **Slow-mo:** ×0.25 while anyone with budget left holds it. It drains each holder's 10 s (real time) and switches off by itself at zero. The server runs the match slower, and the game slows its playback by the same factor.
- **The order path:**
  1. The game sends the words.
  2. The server checks them: you're seated in a running match, one order at a time, the 5 s cooldown, the hourly limit.
  3. The server calls the same Sonnet 5.5 order translator as single-player, with the API key only on the server.
  4. It applies the orders at the next tick and sends the robot's reply to you alone.
- **Secrecy:** in everyone's frames the order event has its words blanked. You see your own orders under your panel; opponents' never show. After the match, every order (time, player, words, result) goes to everyone in the room, and the room screen shows the last four.
- **Limit:** 60 orders per player per rolling hour, across all rooms. Every order sent to the translator counts, failed ones too. Refused orders (cooldown, busy) don't count.
- **Test flags (🔧):** `--fake-orders` (only with `--dev-auth`) swaps Claude for a keyword stand-in so checks cost nothing; `--orders-per-hour N` (also dev-only) changes the limit.
- **Checks** (`-- net`, against the real server with the stand-in), 10 of them:
  - Each player is told their robot, slow-mo and orders left.
  - An order works and the reply reaches only its player.
  - Opponents and watchers see the order happen with no words.
  - Cooldown, one-at-a-time and watcher refusals.
  - Slow-mo slows the match to ~15 ticks/s for everyone, with the name shown, and comes off the budget; it runs out after 10 s and stays off.
  - The hourly limit counts down to a refusal.
  - The reveal reaches watchers after the match.

## Phase 5 decisions (2026-12-16)

- **Model:** online rewrites use Claude Sonnet 5.5 (faster and cheaper than single-player's Opus 5.5), so a rewrite usually fits inside the break.
- **Series:** pulled forward from phase 6. The host picks single match or best of 3, 5 or 7, and coaching breaks come between rounds.
- **Break:** 150 s; everyone pressing READY ends it early. A rewrite still running when it ends gets up to 60 s more ("WAITING FOR ANN'S REWRITE"). After that the old version fights, and the new one fights the round after.
- **Reveal:** after each round, everyone sees what the other side changed for it (so you can counter-coach), with the full code diff.
- **Single-player bots:** your coached bots from this PC show in the online bot picker; picking one uploads it, and the server re-checks and compiles it.
- **Rewrite limit:** about 20 per player per hour, always shown ("17 REWRITES LEFT THIS HOUR"); blocked at zero.
- **Follow-up answers:** Ctrl+R ready and Ctrl+X cancel a rewrite during the break (letters type the note). A RANDOM seat keeps one sample for the whole series. Empty notes are blocked online. The break screen comes up as soon as a round ends.

## Phase 5 notes (built 2026-12-16)

- **Break screen:**
  - Series score, round history, the countdown, and each seat's rewrite status and READY.
  - For seated players, a note box: Enter sends, Shift+Enter adds a new line, F3 shows your new version's diff.
  - Everyone sees what each other side changed for the last round: Tab picks one, F2 opens its side-by-side code diff.
  - Watchers see it all but get no note box.
- **Bot picker online:** random, the samples, your online library, then your single-player bots not yet uploaded ("(UPLOAD)"). Picking an upload sends its code; the server re-checks and compiles it, and identical code isn't stored twice. Seat cards show the bot's name.
- **Library:** per player in `Coachbots.Dev/Server/data/bots/` (gitignored). A rewrite saves "<BASE> V<n>" and the seat switches to it for the next round. Every library bot in a match gets its own loaded copy.
- **Rules:** seats and bots are locked from series start to end. The series goes to the first side with a majority of rounds. If all rounds are played without one, most wins takes it and a tie is a draw.
- **Test flags (🔧, dev only):** `--fake-coach` (a stand-in that makes a real, compiled change without calling Claude), `--rewrites-per-hour`, `--break-seconds`, `--late-seconds`.
- **Checks:** 21 new ones against the real server: series config, break and late wait, rewrites making new versions that fight next round, privacy and the reveal, limits, refusals, uploads (good, duplicate, banned code), series end. Full suite: 254 pass.
- **My calls, flagged (🔧):**
  - Uploads are limited to 30 per hour and keep their own name.
  - Rewrite refusals come back as plain errors.
  - A cancelled rewrite still counts against the limit.
  - New random arena and seed every round.
  - If everyone leaves during a break, the room closes; rewrites still running finish and save.
- **Known gaps:**
  - Every loaded bot stays in the server's memory until a restart (fix with collectible load contexts; planned for phase 8).
  - A rewrite still running when a disconnected player's seat is freed at series end is lost.

## Phase 6 decisions (2026-12-16)

- **REMATCH vote:** after a match or series, seated players can vote REMATCH. It starts once most players have voted (more than half), with the same settings and no host start needed. Players who didn't vote are moved to watching, and their seats go to AI bots.
- **Rematch bots:** each player chooses. The result screen keeps the bot picker, so you can take any library bot (including versions coached during the series) before voting.
- **A player gone during a series:** their robot fights on every round with its current bot. Breaks don't wait for them, and they can rejoin any time.

## Phase 6 notes (built 2026-12-16)

- **Rematch:** a REMATCH button (V key) for seated players on the result screen. Seat cards show "VOTED REMATCH", with a tally line. It starts when yes-votes are more than half the seated players. Votes clear on a host settings change, a normal start, or leaving the seat.
- **Reconnect:** in the lobby or a room, a dropped connection shows "RECONNECTING..." and retries after 1, 2 and 4 s, then every 8 s, for up to 2 minutes.
  - Kept: your screen, the last picture of the match, the note you were typing.
  - Room gone: you land in the lobby. Gave up: the title screen.
- **Catch-up on joining or rejoining:** the room state with the series score; mid-match the match itself, your slow-mo and orders left; in a break or after a series the last round's reveal and orders; and for a seated player their rewrite status.
- **Rewrites of a gone player:** a running rewrite is no longer cancelled when its seat is cleared. It finishes and saves to that player's library.
- **Checks:** 20 new ones, including a best-of-3 that survives a player dropping mid-round and rejoining in the break. Full suite: 274 pass.
- **My calls, flagged (🔧):**
  - Cancelling your vote counts the same as not voting.
  - The majority is re-counted when a player leaves, so 2 of 4 becomes 2 of 3 and starts.
  - A host moved to watching stays host.
  - The order line closes when the connection drops.
  - A first connection that never succeeds also gives up after 2 minutes.
- **Known gaps:**
  - If a rematch fails to start (a bot won't load), non-voters have already been moved to watching.
  - Someone joining in the instant a match ends can miss that round's order reveal.

## Phase 8 notes (built 2026-12-16)

- **Your answers:** a Cloudflare named tunnel to your PC; anyone with Google or Discord can play; a $10 daily cap on AI spending (raised from $5) for all players together; a friend build with the address baked in and changeable in the game. The setup guide is `HOSTING.md`.
- **Spend cap:** every Claude call's cost is added up from its token counts and kept per day in `data/spend.json`. At the cap, orders and rewrites are refused ("the server's AI budget for today is used up, back tomorrow") without using the player's hourly count. Warnings are logged at 50%, 80% and 100%. Change it with `--daily-cap`.
- **Status page:** `http://localhost:5280/admin/status` on the hosting PC only (never through the tunnel): spend, cap, rooms, connections, loaded bots.
- **Limits (🔧, flags):** 200 connections in total, 8 per network address, 50 rooms, 20 rooms created per player per hour.
- **Bot memory:** each match's library bots load into their own context and are freed when the match ends.
- **Logs:** daily files in `data/logs/`. Player words are clipped to 80 characters; no tokens or keys.
- **Start script:** `Coachbots.Dev/Server/run-public.ps1 -PublicUrl https://...` runs the server with real sign-in only.
- **Game:**
  - `https` addresses connect over `wss`.
  - The sign-in and room list screens show the server address with CHANGE SERVER and RESET TO DEFAULT.
  - "CAN'T REACH <ADDRESS>" shows with TRY AGAIN when the server is down.
  - Sign-ins are kept per server.
- **Friend build:** Coachbots → Build Friend Build (Windows)... builds to `Coachbots/Builds/CoachbotsFriends/`. Single-player coaching is off there ("COACHING OFFLINE NEEDS THE DEVELOPER SETUP · PLAY ONLINE TO COACH"), and the title menu gets QUIT.
- **Checks:** 33 new ones (spend and cap, restart keeps the day's spend, status page hidden from the tunnel, public sign-in addresses, limits, bot unloading, logs). Full suite: 307 pass.
- **My calls, flagged (🔧):**
  - The day rolls over at the server PC's local midnight.
  - Bare IP addresses and localhost connect without encryption; domain names use it.
  - The room list stops at CAN'T REACH after a first failed connect; a later drop still reconnects by itself.
- **Not done or not verified:**
  - `run-public.ps1` and the friend build have not been run end to end.
  - The limits per network address don't cover the sign-in pages.
  - An order still being translated when its match ends can delay freeing that match's bots until the next round.

## 5. Can it run in a browser?

**Yes, as a client of the server above. Not as the game exists today.** Five things in the current build can't work in a browser, and each has a fix:

| Today | Why it fails in a browser | Fix |
|---|---|---|
| **AI coaching:** CoachLink starts the CoachHost program with `Process.Start` and reads it on a background thread, with the API key in its environment | Browsers can't start programs, managed C# threads aren't available on the Web platform ([Unity Web limitations](https://docs.unity3d.com/Manual/webgl-technical-overview.html)), and the key must never be in a web page | All coaching goes through the server (phases 4–5) |
| **AI-written bots** load as compiled DLLs with `Assembly.Load(bytes)` | Web builds are ahead-of-time compiled (IL2CPP/WebAssembly); newly loaded C# can't be compiled at runtime there | AI-written bots run on the server; browsers only draw them. Sample bots are built in, so they still run locally for offline single-player |
| **Voice:** Windows `DictationRecognizer` | Windows-only | The browser's Web Speech API through a small JavaScript plug-in ([MDN: Web Speech API](https://developer.mozilla.org/en-US/docs/Web/API/Web_Speech_API/Using_the_Web_Speech_API)). Good in Chrome and Edge, patchy elsewhere; speech goes to the browser maker's service |
| **Bot library** saved as files on disk | No normal file system in a browser | Stored on the server (D3 B/C), or in browser storage for offline single-player |
| **Networking** | No `System.Net` sockets in a browser; .NET's ClientWebSocket isn't supported there ([Unity Web networking](https://docs.unity3d.com/Manual/webgl-networking.html), [Web .NET API support](https://docs.unity3d.com/Manual/web-dotnet-api-support.html)) | The browser's own WebSocket via a JavaScript plug-in (or Unity Transport's WebSocket mode, [docs](https://docs.unity3d.com/Packages/com.unity.transport@2.5/manual/websockets.html)) |

**Things that should be fine in a browser:**
- **Simulation speed:** the match is light (SimRunner plays hundreds of full matches in one test run on one thread). A web client only interpolates snapshots anyway.
- **Rendering:** the neon look is lines and fills through URP with bloom, which the Web platform supports. Bloom cost on low-end laptops needs a check, with a quality toggle as the fallback.
- **Offline single-player on the web:** works with the sample bots, but without coaching, which needs the server.

**What it costs to try:**
- A web build of the current single-player game, without coaching and voice and with sample bots only, is a small job. It mostly means hiding the Windows-only and process-based code behind `#if !UNITY_WEBGL` and adding the Web build target.
- A good first step is to check performance and looks in a browser before the multiplayer work starts.
- The full web experience (coaching, voice, multiplayer) arrives with phases 4–7.

---

## 6. Risks to watch

- **AI cost runaway:** solved by D10 limits plus server-side spend caps and alerts.
- **Sandbox escape attempts:** player-written notes steer the AI that writes code. Our compile-time sandbox and op budget already block file, network and reflection access, and the server runs it the same way. Bot runs could also be isolated per room process.
- **Server load:** each match is cheap. AI-written bots run under the op budget per tick. A small VM should handle many rooms. Measure in phase 1.
- **Viewer refactor regressions (phase 2):** single-player must stay identical. A replay comparison (local vs streamed, same seed) guards it.
