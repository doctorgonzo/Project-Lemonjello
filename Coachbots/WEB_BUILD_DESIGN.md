# Web build: design

Asked for by the designer on 2026-12-17: a copy of the game that runs in a browser, hosted on itch.io, so a friend with no PC can play on an Xbox (its Edge browser, with a keyboard and mouse plugged in).

**Short answer:** nothing rules it out, but it is a port, not a build switch. The game leans on seven things a browser build of a Unity game can't do. Each has a known replacement. Two questions can only be answered on the Xbox itself, so the plan starts with a ten-minute test there.

## What already works on the web
- **Drawing.** Everything is drawn through one mesh-based canvas (`NeonCanvas`) on URP. That runs on WebGL 2 as it is.
- **The fights.** The Punch! sim, the crowd, the betting core and the wire codecs are plain C# with no engine or OS calls.
- **Keyboard and mouse.** The Input System package supports the web, and every Punch! screen is already clickable.
- **The fighters' voices and the sound effects.** They are synthesized into ordinary clips (`AudioClip.Create` with the samples set once), which the web supports.
- **Saves.** The wallet and settings in PlayerPrefs are kept in the browser's storage.
- **Online play with Windows builds.** The web copy would speak the same protocol. A browser may do float maths a hair differently from Windows, but a client's copy of a fight already checks itself against the server and corrects (built for exactly this).

## What doesn't, and what replaces it

| # | The game uses | Where | On the web | Replacement |
|---|---|---|---|---|
| 1 | Windows dictation (voice orders) | `PunchViewer.Voice.cs`, `ArenaViewer.Orders.cs` | Doesn't exist | Your call 2 below |
| 2 | Background threads (`Task.Run`, `Parallel.For`, `Thread`) | `NetClient`, `PunchLocalDesk`, `PunchBetting`, music and SALVO sound set-up, `CoachLink` | C# threads aren't supported | Spread the work over frames on the main thread; fewer odds sims per price |
| 3 | .NET networking (`ClientWebSocket`, `HttpClient`) | `NetClient`, `AuthClient`, `LocalAiClient` | Not supported | A small JavaScript bridge to the browser's WebSocket; `UnityWebRequest` for HTTP |
| 4 | Sign-in that listens on a local port | `AuthClient` (a `TcpListener` the browser redirects to) | Impossible in a page | Your call 3 below, plus new server endpoints |
| 5 | Code loaded at run time (`Assembly.Load`) | `GuardedBot`, `SalvoLoadedGunner`: AI-written bots and gunners | Impossible (web builds are compiled ahead of time) | Punch! doesn't need it. For the arena and SALVO, see your call 1 |
| 6 | Sound written sample by sample (`OnAudioFilterRead`, a streaming clip) | `MusicOut` (the music), listen-in playback | Not supported | Render the music into looping clips at load; listen-in through a JavaScript audio queue, or cut it at first |
| 7 | The microphone (`Microphone`) | Listen in: a coach being heard by watchers | Not supported | Browser microphone through JavaScript, or cut at first (your call 4) |

Also off on the web, with nothing to replace:
- **The self-updater.** itch.io always serves the newest upload. A copy left open across a server update gets "refresh the page" when the protocol doesn't match.
- **The coach helper process.** Web copies always ask the game server for the AI, as friend builds already do.
- **Settings files and the bot library on disk.** Not needed for Punch!.

## Unknowns to settle first (step 0)
These decide your calls 2 and 4, and I couldn't confirm either from documentation:
- **Does the Xbox's Edge give a page the microphone, and does it have browser speech recognition?** I found nothing reliable either way.
- **Does it run a Unity web build at a playable speed, and how much memory does it allow?** Reports say it runs browser games and emulators well, with keyboard and mouse supported since late 2021. I found no figures.

**The test:** a small page on moonbutter.cc that your friend opens on the Xbox. It reports WebGL 2, WebAssembly, memory, whether a WebSocket reaches the game server, whether the microphone prompt appears, and whether speech recognition exists. Then a bare Unity web build of the Punch! title screen on the same address, for speed. Ten minutes of his time; no account needed.

Also needed before any build: **Unity's Web Build Support module isn't installed** on this machine (only Windows and Mac are). It's added through Unity Hub: Installs, 6000.7.0f1, Add modules.

## Your calls

**1. What's in the web copy?**
- **A. Punch! only (recommended to start).** Self-contained, no run-time code loading, and it's the mode your friend can play alone, online against you, or watch and bet on.
- **B. Punch! plus watching arena and SALVO matches the server runs.** More screens to port; no local matches with AI-written bots.
- **C. Everything.** Every match with an AI-written bot would have to run on the server instead of in the game. That is new server work on top of the port.

**2. How does a web coach give orders?** Punch! is voice-only today, by your call.
- **A. Typed orders plus a row of quick-order buttons.** Works everywhere, including the Xbox with a keyboard. The typed line goes through the same translator as speech.
- **B. Browser speech where the browser has it, A as the fallback.** Best case it feels like the Windows game. Depends on step 0, and inside an itch.io page it also depends on itch allowing the microphone.
- **C. Record in the browser, recognize on the server.** Works wherever a microphone does, but adds a speech service to run and pay for.

**3. How does a web player sign in?** AI orders need a sign-in, because they spend your API budget.
- **A. A code.** The game shows a short code; he signs in on his phone at moonbutter.cc and types it. Works on anything, consoles included.
- **B. A pop-up window** to the Google or Discord sign-in. Smoother on a PC browser; pop-ups from inside an itch.io frame are unreliable on consoles.
- **C. Guest play.** No sign-in: keyword orders only (the instant path that already exists), no AI. Could sit alongside A.

**4. Listen in on the web?**
- **A. Cut it at first.** Web watchers can't listen and web coaches aren't heard. Betting still works.
- **B. Hear only.** Web watchers hear Windows coaches.
- **C. Both ways.** Needs the browser microphone (step 0).

**5. Where does it live, and who can open it?**
- **Embedded on an itch.io page** (what you asked for), or a page on moonbutter.cc that itch links to. Embedded is the plan unless step 0 or sign-in makes it awkward.
- **Visibility matters for cost.** A public itch.io page lets strangers in, and every AI order is paid for by your key. itch.io can restrict a page to people with a secret link or a password. Recommended: restricted, plus sign-in.

**6. Music on the web:** rendered into loops at load (a few seconds on a loading bar), or silent at first.

## Build order
Each step ends with something you or your friend can open.

0. **The Xbox test** (above), and install the Web module.
1. **It builds and starts.** Windows-only code fenced off. A `link.xml` so the settings screens, which find numbers by reflection, survive code stripping. A "Build Web Build" menu like the friend build's that makes the zip itch.io wants. Ends at the Punch! title screen in a browser.
2. **No threads.** The WebSocket bridge and `UnityWebRequest`. Betting odds priced a few sims per frame, with fewer sims on the web. Sound set-up on a loading bar. Ends with a full fight against the computer, orders by keyword only.
3. **Orders** (call 2) **and sign-in** (call 3). Server: the new sign-in endpoints, and cross-origin permission for itch.io's game address on `/ai`, `/auth` and the WebSocket. Ends with AI-translated orders in the browser.
4. **Online.** Rooms, lobby, watching and betting from the web copy against Windows builds. Add the web copy to the online checks.
5. **Sound.** Music (call 6) and listen-in (call 4).
6. **The Xbox pass.** Speed with a full house of 400 spectators (fewer or simpler meeples if it struggles), memory, text size on a TV, anything the test turned up.
7. **Publishing.** Upload by hand, or itch.io's `butler` tool from the build menu (it needs your itch.io key, kept in a Windows variable like the others).

## Risks
- **The Xbox browser is the least known piece.** Step 0 exists so the rest isn't built on a guess. If it can't run the build at all, the fallback is a PC browser copy only, and your friend is no better off.
- **Speed.** A web build runs on one thread and slower than Windows. The sim is cheap (a fight tick is a few microseconds). The crowd drawing and the odds sims are the heavy parts, and both can be thinned.
- **Two copies to keep working.** Every later feature has to build for both. The checks cover the shared code; the web-only bridges need their own.
- **itch.io's frame.** Microphone, pop-ups and storage inside an embedded frame behave differently per browser. Hosting the page on moonbutter.cc is the escape hatch.
- **Size of the job.** My estimate: steps 0 to 3, which get your friend playing Punch! against the computer with AI orders, are about one working session the size of the betting phase. Steps 4 to 7 are about another. That's a guess until step 1 shows how much Windows-only code is tangled into the shared screens.

## Sources
- Unity 6 manual, Web platform technical limitations (no C# threads, no `System.Net`): https://docs.unity3d.com/6/Documentation/Manual/webgl-technical-overview.html
- Unity 6 manual, audio on the Web platform (no `Microphone`): https://docs.unity3d.com/6/Documentation/Manual/webgl-audio.html
- itch.io, SharedArrayBuffer option for embedded games: https://itch.io/t/2025776/sharedarraybuffer-enabled
- Pure Xbox (2021), the Edge browser on Xbox running browser games with mouse and keyboard: https://www.purexbox.com/news/2021/09/the_new_xbox_internet_browser_can_run_ps1_and_nintendo_64_games
