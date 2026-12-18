# SALVO: design

A second game mode for Coachbots. Cannons sit at random points on a mountain landscape and trade carefully aimed
shells until one is left. You don't aim yourself: each cannon has an AI gunner who turns your spoken or typed orders
into a shot.

This is an original take on the artillery genre: its own name, rules, gunners and look. It is not a recreation of any
existing game.

## Your decisions (2026-12-17)

### The core loop
- **You call each shot in words.** "A bit more power", "lob it higher", "switch to the cluster". The AI turns your
  words into changes to **angle and power**. It never computes the perfect shot: the skill is reading where your
  shells land and correcting.
- **Simultaneous volleys.** Every cannon locks in its shot during a **15 s** shot clock (raised from 10 s on 2026-12-17), then all shells fly together.
- **Late orders:** an order sent before the clock ends always counts. The volley waits up to **4 s** for its
  translation, then fires. A translation still not back skips that shot.
- **Silence skips your shot.** No fallback: if you don't order, your cannon doesn't fire that volley.
- **Words + weapon picker.** Aim is words only. The weapon or item for the volley is chosen by clicking or a hotkey,
  so the AI doesn't have to get it right.
- **2 to 6 cannons:** free-for-all, or teams.

### The AI gunner crew
- Each cannon has an **AI gunner** with a personality who interprets your words, radios back, and occasionally
  misreads sloppy orders.
- **You pick your gunner before the match.** Starting roster:
  - **Cocky ace:** brags, rounds orders up ("a bit more" becomes a lot more); great when you're bold.
  - **Nervous rookie:** panics after near misses, takes orders very literally, apologizes constantly.
  - **Old veteran:** dry and terse; quietly corrects obviously bad orders a little.
  - **By-the-book officer:** wants precise numbers; vague orders get small, cautious changes.
- **Model:** Claude Sonnet 5.5, one call per player per volley.
- **Computer opponents** are AI-written bot code that aims by itself.

### Battlefield
- **Landscape:** flat colour silhouettes. Solid, layered mountains against a gradient sky: a different look from the
  arena's neon wireframe.
- **Destructible terrain:** every explosion carves a crater, and dirt weapons add ground. Cannons can sink, fall or
  be buried.
- **Cannons never move.** Your spot is your spot; only the ground falling away moves you.
- **Wind** changes every volley and is shown (arrow and strength). Shells drift with it.

### Damage and winning
- **Shields + health.** Health, plus a shield (bought in the shop) that must be broken first.
- **Last cannon standing wins the round.**
- **Rounds:** the host chooses, like the arena's BEST OF setting.

### Shop and economy
- **The shop opens between rounds.** The basic shell is always free and unlimited.
- **Money:** earned per point of damage dealt, a bonus per kill and a bonus for surviving the round. Everyone starts
  with a little, and leftover money carries over.
- **Attack weapons:**
  - **Heavy shell:** 2x blast radius.
  - **Nuke:** a huge blast; expensive.
  - **Cluster shell:** splits into 5 bomblets at the top of its arc.
- **Dirt and defence items:**
  - **Dirt ball:** a shell that piles a mound where it lands, to bury an enemy.
  - **Dirt wall:** rises in front of your own cannon.
  - **Shields:** light and heavy tiers that absorb damage before health, bought per round.
  - **Repair kit:** restores some health instead of firing that volley.
  - **Parachute:** no fall damage when the ground under you is blown away.
  - **Digout:** clears dirt burying you.

### Online
- **Online from the start:** built into the server and rooms from day one, alongside single-player against computer
  gunners.

## Open numbers (placeholders, yours to change)

None of these were decided. They are starting values to tune in play.

| What | Placeholder |
|---|---|
| Cannon health | 100 |
| Light / heavy shield | 30 / 60 points |
| Basic shell | 30 damage at the centre, 40-unit blast radius, falling off to 0 at the edge |
| Heavy shell / nuke | 2x / 4x radius, 1.3x / 2x damage |
| Cluster | 5 bomblets, 15 damage each, 25 radius |
| Fall damage | 2 per 10 units fallen, max 30 (none with a parachute) |
| Buried | No damage, but a buried cannon's shells explode in the dirt over it; each one digs some off (20 for a basic shell, more for bigger ones) |
| Repair kit | +25 health |
| Wind | -10 to +10, new each volley |
| Angle / power | 0-180 degrees, 0-100% power |
| Default order sizes | "a bit" = 2 degrees or 3% power, "more" = 5 degrees or 8%, "a lot" = 12 degrees or 20% (gunners scale these by personality) |
| Starting money | $1,000 |
| Earnings | $10 per damage point, $500 per kill, $300 for surviving |
| Prices | Heavy $600, nuke $2,500, cluster $900, dirt ball $400, dirt wall $500, light shield $700, heavy shield $1,400, repair kit $800, parachute $300, digout $250 |
| Landscape | 2,400 x 900 units, cannons spaced at least 300 apart |

## Cost and timing

- **AI cost:** each player's order is one Sonnet call per volley. A 4-player match of ~30 volleys is up to 120 calls;
  at today's prices that is roughly $0.10–0.30 per match. Online, it counts against the server's $5-a-day cap, like
  arena orders.
- **Timing:** a Sonnet translation takes about 2–4 s. With a 10 s clock and the 4 s grace, orders sent in the first
  ~10 s count, but speaking takes time, so players will often be speaking right up to the buzzer. Worth watching in play.

## How it fits the existing code

SALVO reuses Coachbots' structure, with new pieces where the mode differs:

- **Simulation (new):** a deterministic, engine-free SALVO match. It handles the terrain height map, shell physics
  with gravity and wind, explosions, craters, falling dirt, damage, the shop and money. It is separate from the arena
  sim.
- **Bot API (new):** computer gunners get the terrain, wind, cannon positions and their own last shots, and return
  angle, power and weapon. It is sandboxed and budgeted like arena bots.
- **AI translation (new prompt):** turns words, gunner personality, last shot, where it landed and the wind into an
  angle/power change plus a radio reply.
- **Server and rooms (extended):** a game-mode choice per room, the volley clock, collecting orders, and translation
  with the grace window. Each player's orders stay hidden until the volley fires.
- **Viewer (new screens):**
  - a side-view landscape renderer in flat colour silhouettes
  - the shot clock, wind and the gunner's radio
  - the weapon picker, the shop screen and the gunner picker
  - a mode choice on the title and setup screens
- **Checks:** determinism, physics, terrain, the shop and money, the volley clock and online streaming.

## Build plan (proposed)

1. **Simulation core:** terrain, shell physics, explosions, craters and dirt, damage, wind. Checks for determinism
   and physics.
2. **Computer gunners and the volley loop:** the bot API, sample gunners, volleys, rounds, money and the shop. This
   ends with SALVO playable headlessly in SimRunner.
3. **AI gunner crew:** the translation prompt, personalities, radio replies and late-order grace. Tested with a fake
   translator; real calls only when you ask.
4. **Online:** the game-mode room setting, server volley loop, protocol messages, hidden orders, streaming and the
   mirror.
5. **Viewer:** landscape rendering, shot clock, wind, radio, weapon picker, shop, gunner picker and mode selection.

Steps 1–2 and step 5 can partly run in parallel once the simulation API is fixed.

## Step 1 notes (built)

The simulation core lives in `Assets/Coachbots/Scripts/Salvo/` (assembly `Coachbots.Salvo`, engine-free, references
only `Coachbots.Api`). Checks: `dotnet run -- salvo` in `Coachbots.Dev/SimRunner`. Every number is a field on
`SalvoConfig`.

**Numbers beyond the doc (step-1 starting values):**
- Physics: 60 ticks/s, gravity 300, full-power launch speed 850 (a 45° full-power shot carries about 2,400 on flat
  ground, i.e. the whole map), wind 4 units/s² of sideways push per point of wind.
- Cannon: radius 10, barrel 20 long; buried when the ground over its base is 20 or more (its full height).
- Terrain: average height 300, kept between 80 and 700; four layered waves (130/70/30/10 high); a 40-wide level pad
  under each cannon; spots prefer slopes under 0.6; cannons at least 100 from the map sides.
- Cluster bomblets spread 30 units/s apart sideways. Dirt ball: 50-radius mound, no damage. Dirt wall: 14 thick,
  50 high, 22 from the cannon's centre. Digout clears 30 either side of the cannon.
- Falls under 2 units are a settle: no damage, no event, no parachute used.
- **Turn limit: 50 volleys.** A volley drops any shell still flying after 30 s (safety net only).

**My calls, flagged (yours to change):**
- At the turn limit, the team with the most health left wins; a tie is a draw.
- A buried cannon's shot is wasted: it bursts in the dirt with **no damage**, but it blows 20 of the dirt off
  (twice that for a heavy shell, four times for a nuke, none for a dirt ball), so about two basic shots free a cannon
  with no digout (designer 2026-12-18). The item is still used up.
- Ordering an item you don't have is rejected: that cannon fires nothing that volley (like silence).
- Actions (repair, digout, wall) happen before any shell flies, in cannon order.
- The dirt wall goes on the side the order's angle points (90° or less = right).
- A parachute is a counted item, used up by any real fall.
- Own blasts hurt your own cannon, and teammates hurt each other (friendly fire on). Only damage to enemies counts
  towards `DamageDealt`/`Kills` (for money later). Fall damage is credited to whoever's blast dug the ground away.
- Shields are set per cannon at the start of the round (the shop will set them in step 2); they absorb damage first,
  including fall damage.
- Knocked-out cannons are wrecks: they don't block shells, don't take damage, and don't count for burying.
- Blast distance is measured to the cannon's edge, so a blast touching the cannon does full damage.
- Shells may fly above the top of the map and come back; only the sides end them.
- A cluster fired downward (never reaching its peak) bursts as a single bomblet.
- Cannon order on the map is random (cannon 1 isn't always leftmost).
- `PreviewLanding` (where a basic shell would land, wind-aware) exists but is internal: used by the checks only. Whether
  computer gunners or the viewer get an aim preview is your call for step 2.

**Not built yet (steps 2+):** shop, money, rounds/series, the bot API, the AI translation, online.

## Step 2 notes (built)

Computer gunners, the volley loop, rounds, money and the shop. SALVO now plays headlessly:
`dotnet run -- salvo-play [seed] [bestOf]` in `Coachbots.Dev/SimRunner` narrates a 4-gunner series.

**Where things are:**
- Gunner API: `Assets/Coachbots/Scripts/Api/Salvo/SalvoGunnerApi.cs`, in the `Coachbots.Api` assembly so sandboxed
  gunner code can use it. It sits in a subfolder, so it stays out of the arena bot-writing prompt. `SalvoItem` and
  `SalvoOrder` moved there too.
- Series: `Salvo/SalvoSeries.cs`. Sandbox loader: `Salvo/SalvoLoadedGunner.cs`. Series, money and shop numbers:
  `Salvo/SalvoConfig.Series.cs`.
- Sample gunners: `Salvo/Samples/` (assembly `Coachbots.Salvo.Samples`): **Bracketer** (basic shells; buys a
  parachute, a digout and repair kits), **Bombardier** (nukes and heavy shells once its shots land close; lobs high),
  **Mole** (buries its target with dirt balls, then pounds it; digouts and a light shield).
- The sandbox compiler (`Coachbots.Dev/Coach/BotCompiler.cs`) takes an optional main-interface name, so the same
  sandbox and budget compile gunners. Arena bots are unchanged. The live server isn't rebuilt.

**The gunner API:** `ISalvoGunner.OnRoundStart(SalvoRoundInfo)` and `OnVolley(ISalvoView) -> SalvoOrder`. Optional
`ISalvoShopper.OnShop(ISalvoShop)`. The view is a fresh snapshot each volley. It holds the wind, every cannon's
position, health, shield and buried state, the terrain heights, the gunner's own inventory, and its own shots this
round (order, wind, outcome, where it came down, any direct hit). Gunners never see other cannons' orders.

**Numbers beyond the doc:** sandbox budgets of 2M operations per volley and per round start, 500k per shop visit;
at most 20 of any item; best of 1 by default.

**My calls, flagged (yours to change):**
- **No physics numbers for gunners:** they get no gravity, launch speed or wind strength, only their own shot
  reports, so they walk their shots in like a player. They also get no aim preview.
- **The shop opens before the first round too**, so the starting $1,000 can be spent.
- **Unused items carry over to the next round; shields last one round only.** Health resets each round.
- **Shields:** buying a heavy shield over a light one upgrades it (you pay the full price); a light shield can't be
  bought over a heavy one.
- **Earnings** count only damage to enemies (shield and health), rounded to the dollar, plus kills and survival.
  Survival pays out at the turn limit too. A knocked-out cannon earns its damage and kills.
- **Series end:** first team to BestOf/2+1 round wins, or after BestOf rounds (most wins takes it, a tie is a drawn
  series). Drawn rounds count for nobody. Teammates share round wins.
- **A gunner that throws or runs out of budget** skips that volley (or that shop visit) and the error is logged.
- **Humans in a series:** orders are passed per volley; a missing order is a skip.
- **Each round gets a fresh map**, seeded from the series seed.

**Worth watching in play:** repeated blasts dig cannons into deep pits (falls of 50–60 units), and shots out of a pit
hit its walls. With the sample gunners a 4-cannon round averages about 39 volleys, and about a quarter of rounds reach
the 50-volley limit. That's more than the doc's ~30 per match. Knobs: crater depth (blast radius), the turn limit,
and the samples' aim.

**Not built yet (steps 3+):** the AI translation and gunner personalities, online play, the viewer.

## Step 3 notes (built)

The AI gunner crew: the translation prompt, the four personalities, radio replies, the shot clock and the late-order
grace. All of it is tested with a fake translator: **no Claude calls were made.** To try one real call on a sample
situation (it costs money), run `dotnet run -- salvo-radio [cocky_ace|nervous_rookie|old_veteran|by_the_book] "words"`
in `Coachbots.Dev/SimRunner`.

**Where things are:**
- `Salvo/SalvoCrew.cs`, engine-free:
  - personalities (titles and blurbs for the picker)
  - `SalvoOrderDesk`: the 10 s clock and 4 s grace, with time passed in
  - `SalvoCrew`: one gunner per human player, connected to a `SalvoSeries`
  - the translator interface, and `FakeSalvoTranslator` (keyword-based, follows the doc's order sizes)
- `Salvo/SalvoRadioText.cs`: writes the message each call gets (gunner, aim, weapon, wind, where the last shot came
  down, the other cannons, the words).
- `Coachbots.Dev/Coach/Prompts/salvo-gunner.md`: the fixed, cached instructions.
  `Coachbots.Dev/Coach/SalvoGunnerTranslator.cs`: the Claude call. Sonnet 5.5, thinking off, low effort, 300 max
  tokens, 20 s timeout; it answers `{"angle", "power", "reply"}`.
- `SalvoPlayer.Personality` is the gunner a human picked before the match.

**How a volley works for a human:** the host opens the volley (the clock starts). The player's words go to their
gunner, and the weapon picker sets the item. At the buzzer the volley fires once every translation is back, or after
the 4 s grace. The aim the gunner set is kept for the next volley.

**My calls, flagged (yours to change):**
- **Personality sizes:** the cocky ace scales changes by about 1.5x. The by-the-book officer halves vague orders and
  follows exact numbers. The rookie is literal. The veteran softens an obviously bad order a little. These are
  written into the prompt.
- **Misreads come from the model:** the prompt lets every gunner occasionally misread a sloppy order and own it in
  the reply. There's no dice roll in the game code.
- **Aim stays with the gunner:** it isn't asked to compute the shot, and changes only what the words ask. It hears
  the wind but only allows for it when asked.
- **What the gunner is told:** every cannon's position and health, and how far the last shot landed from the
  nearest enemy, so it can react to near misses.
- **Starting aim each round:** 45° toward the nearest enemy, 50% power.
- **Order timing:** the latest order before the buzzer counts. A failed translation skips the shot, like a late
  one. Words after the buzzer are dropped.
- **Weapons:** the picked weapon stays picked between volleys. If it has run out, the shot uses the basic shell.
  Asking the gunner for a weapon in words gets "it's on your picker".
- **Replies:** at most 15 words, cut to 140 characters.

**Worth watching:** a scripted player using plain "more / less / a bit / a lot" orders through the fake rookie took
about 24 volleys to knock out a target that never moved or fired back. With the real model and real players this
needs a play test.

**Not built yet (steps 4–5):** online play (room mode choice, server volley loop, hidden orders, streaming, the
daily cost cap for gunner calls) and the viewer.

## Step 4 notes (built)

SALVO online: a room setting for the game, the server's volley loop, the protocol, hidden orders, streaming and the
client mirror. Checked against a Debug test server with the fake gunner: **no Claude calls were made**, and the live
Release server was not touched or rebuilt. **The live server does not have SALVO** until it is rebuilt and restarted,
and protocol 7 means players need the matching game build.

**Where things are:**
- `Net/Protocol.cs`:
  - `RoomConfig.Mode` / `RoomInfo.Mode` (`GameMode.Arena` or `GameMode.Salvo`).
  - New messages: `SalvoPickItem`, `SalvoBuy` (client); `SalvoRound`, `SalvoVolley`, `SalvoState`, `SalvoRadio` (server).
  - Protocol version 7.
- `Net/SalvoProtocol.cs`: the message types, `SalvoCodec`, and `SalvoMirror`, the client's copy of a round.
- `Net/MatchSetup.cs`: room rules for SALVO.
- `Server/SalvoRoom.cs`: the SALVO room. `Server/GameRoom.cs`: the `IGameRoom` interface it shares with the arena's
  `Room`. `Server/SalvoGunners.cs`: the Claude gunner and the test stand-in.
- `Salvo/Samples/SalvoSampleGunners.cs`: sample computer gunners by name.
- Checks: `SimRunner/NetChecks.Salvo.cs` (run alone with `dotnet run -- salvo-net`; also part of the full run).

**How an online series runs:**
1. **Setup.** The host makes a SALVO room with 2–6 cannons and best of 1/3/5/7. Players take seats and pick a gunner
   (the PICK BOT message carries a gunner key; empty means random). Everyone presses READY and the host starts. Empty
   seats get a random sample computer gunner (Bracketer, Bombardier or Mole).
2. **Shop.** Before every round, including the first, the shop opens. It closes after 30 s, or early once every
   connected player is READY. Computer gunners shop when it opens.
3. **Round start.** The server sends `SalvoRound`: the map seed and cannon setups. With the default config, these
   rebuild the match exactly on the client.
4. **Each volley:**
   - The 10 s clock runs. Words go in the ordinary ORDER message; the weapon picker sends `SalvoPickItem`.
   - The gunner's answer goes to that player only (`SalvoRadio`). Others see only that the player has spoken.
   - At the buzzer, the volley waits up to the 4 s grace, then fires.
   - The server plays the volley at once and sends `SalvoVolley` to everyone. It holds every order, each player's
     words and reply (revealed now), the outcome, the tick count, and the state hash afterwards.
   - Clients replay the volley at 60 ticks/s. The server waits out the flight time, plus a 1.5 s pause, before
     opening the next clock.
5. **Joining mid-round.** Someone joining or rejoining gets the round and every volley so far, and the mirror
   catches up.
6. **Cost.** Gunner calls count against the server's $5-a-day budget as their own kind, "gunner" (shown on
   /admin/status). They also count against an hourly limit per player.

**My calls, flagged (yours to change):**
- **Teams online:** two sides on alternating seats (seats 1, 3, 5 against 2, 4, 6), so 4 or 6 cannons. Single-player
  is not affected.
- **The game is fixed when the room is made:** the host can't switch a room between the arena and SALVO.
- **Shop:** 30 s, also before round 1 (so the starting money can be spent), and closes early when everyone is READY.
- **Pause after a volley lands:** 1.5 s before the next clock.
- **Gunner order limit:** 300 per player per hour (about one per volley for an hour). Kept separate from the arena's
  60 live orders, which would run out within a few rounds.
- **What others can see:**
  - Hidden until the volley fires: a player's words, weapon pick, gunner aim and replies.
  - Visible to everyone: each player's money and inventory, and whether they have spoken this volley (not what).
- **Shot clock is skipped when nobody can speak.** When no standing cannon has its player in the room (all out, or
  everyone left), volleys fire without the clock, so a computer-only finish doesn't drag.
- **Leaving:**
  - A player who drops keeps their seat, and their cannon goes silent.
  - If everyone leaves, the room closes and the series stops. The arena instead lets a running match finish; a SALVO
    series can run for many minutes.
- **No rematch vote in SALVO rooms:** they go again with READY and START.
- **Streaming:** orders plus a state hash, no frames (the simulation is deterministic). A client whose hash doesn't
  match sees `SalvoMirror.Desynced`; nothing re-sends the state yet.

**Checked (Debug server, fake gunner):**
- Room rules, listing and gunner picks.
- The shop: buying, refusals, and the early close on READY.
- The shot clock and the starting aim.
- The radio going only to its player; Ann's words never reaching Ben before the volley fired.
- The volley reveal: fired, silent and computer outcomes.
- The watcher's mirror matching the server tick for tick and on the hash.
- A translation that misses the grace skipping the shot; words after the buzzer refused.
- A late joiner catching up.
- Gunner cost recorded as its own kind.
- A full series played out by the computer after the players left, with no desync.
- Orders refused once the day's budget is used up.

**Not built yet (step 5):** the viewer and scene: the landscape, shot clock, wind, radio, weapon picker, shop, gunner
picker, and the mode choice in the room screens. The game client can't open a SALVO room until then.

## Step 5 notes (built)

**What's there.** `Assets/Scenes/Salvo.unity` (made by the menu item **Coachbots ▸ Build Salvo Scene**, second in the build list after the arena), driven by `Scripts/SalvoViewer/` (its own assembly). The arena's title screen has a **PLAY SALVO** button (or S), which carries the server address and the arena's online sign-in across. SALVO's title offers PLAY LOCAL, PLAY ONLINE and BACK TO THE ARENA (Esc).

- **Local:** a setup screen (2–6 cannons, two sides for 4 or 6, best of 1/3/5/7, your gunner with its blurb). The other cannons are the sample computer gunners. It plays through the same volley messages as online (`SalvoLocalGame` builds `SalvoVolleyInfo`/`SalvoStateInfo` as the server does), and the field replays them with `SalvoMirror`, so there is one rendering path.
- **Online:** a room list (SALVO rooms only), a new-room box, and room seats (take seat, gunner picker with blurb, READY, START and the room settings for the host, LEAVE). The game follows the room into play and back to the seats after the series.
- **Field:** a banded sky with a sun, three far hill layers from the round's seed (decoration only), the real ground in 4-unit columns with a darker crust, and cannons as domes with barrels. Your barrel shows your gunner's current aim; others show their last shot. Names, health and shield bars sit over each cannon. Shells have trails; blasts, launches, dirt, cluster splits and cannons going out are effects; damage, repairs, digouts and burials float as text. Playback is 60 ticks a second.
- **HUD:** the shot clock (red at 3 s), GRACE "WAITING FOR THE GUNNERS", FIRE while flying; a wind arrow and strength; round and volley, series wins, money and your gunner. Below: the radio (last 3 lines), the order box (always typing; Enter sends), your aim, the 8-slot weapon picker with counts, and the last volley's revealed words. The shop is an overlay with BUY buttons, money, other players' readiness, the shop timer online, and READY. Results show per round, with PLAY AGAIN / SETUP locally or BACK TO THE ROOM online.
- **Local gunner:** the CoachHost helper gained op `salvo` (it holds the key, as for the arena coach). Without the helper the keyword gunner (`FakeSalvoTranslator`) answers, with a note on screen.
- **Checks:** `SalvoViewerChecks` (in `salvo` and the full suite) plays a 3-cannon best-of-3 through `SalvoLocalGame` with the viewer's own replay pacing. It checks the shop, the full clock, the radio, the picker, late words refused, the feed, and the mirror's hash after every volley.

**My calls, flagged:**
- The SALVO scene is separate from the arena (no change to `ArenaViewer.cs`). Arena hooks are minimal edits in `ArenaViewer.Net.cs`: the PLAY SALVO title entry and S key (QUIT moved down one), and the arena room list now hides SALVO rooms. `CoachLink.cs` gained `angle`/`power` on its request and reply. `SalvoLaunch.cs` is new. `ArenaSceneBuilder` now keeps other scenes in the build list instead of replacing it.
- Weapon hotkeys are **F1–F8**, because letters always go to the order box. Clicking a slot works too.
- The single-player shop has no timer: it waits for READY (Enter). Online keeps the server's 30 s shop.
- Watching: in local play the player is always cannon 0. Online sign-in comes only from the arena hand-off (no sign-in screen of SALVO's own). Without it you can watch but not take a seat.
- Look: "artillery" palette (deep-blue to warm sky, mauve-to-plum hills, brown earth), not the arena's neon. Cannon colours: cyan, pink, lime, amber, white and violet, by seat. The text uses the shared SDF font.
- Layout numbers (map 2400×900, 200-unit bottom panel, 100-unit top band, text sizes) are constants in `SalvoViewer.cs`.
- Not built in step 5: sound, a camera that follows the shells, aiming previews (step 6 below).

**Real gunner, tested (2026-12-17).** Through the Release CoachHost helper exactly as the SALVO screens ask (`salvo-radio --host`): the four personalities each answered in character in 1.1–2.3 s for $0.001–0.004 a call, and the aim changes matched the words. (A Claude Code session doesn't inherit the user's key and carries a base-URL override, which gives 401; Unity and the server, launched normally, are unaffected.)

## Step 6 notes (built): sound, follow camera, aim preview

You chose this step (the build plan stopped at 5).

- **Sound** (`SalvoViewer.Sound.cs`): two sources, both made in code, no audio files. (Rewritten 2026-12-18 to match the code.)
  - The battlefield's own sounds are synthesized when the scene starts: launch thumps, blasts in three sizes by radius, dirt thuds, cluster pops, the last three seconds of the shot clock and its buzzer, the radio blip, the till, button clicks. A caught-up volley plays at most 4 sounds a frame.
  - Music, and the interface's small sounds (moving between buttons, going back, typing), come from the `MusicEngine` the arena and Punch! share: the menu songs on the menus, SALVO's own groove in a match with layers that come and go with the action, and its stings for results.
  - Volumes: the MUSIC and SOUND rows in OPTIONS, the same saved settings as the other modes. F10 mutes everything.
- **Follow camera** (`SalvoViewer.Camera.cs`): while shells fly, the battlefield eases in to frame every shell in the air plus blasts under 0.5 s old. It holds that framing 0.8 s after the last landing, then eases back to the whole map.
  - The view never shows past the map's edges or under the ground.
  - Only the battlefield zooms; the sky, clock and panels stay put.
  - Several shells far apart give a wide frame, so the camera often stays near the whole map in big free-for-alls.
- **Aim preview** (only for the player's own cannon, during the clock and grace):
  - a dashed arrow from the barrel at the gunner's current angle, whose length is the power, labelled "45 DEG 63%"
  - a faint arrow for the last shot when the aim has changed since
  - crosses where your shells came down last volley, labelled "YOUR LAST SHOT" (or "OFF THE MAP" at the edge), cleared when you fire again
- **Keys:** F9 switches the camera between following and the whole map; F10 turns sound on and off. Both are remembered between runs (PlayerPrefs `salvo.follow`, `salvo.mute`) and shown in small text in the top band.
- The SALVO scene's camera now has an AudioListener (scene rebuilt). The viewer also adds one if a scene lacks it.

**My calls, flagged:**
- No flight-path preview. Your core loop says the skill is reading where shells land, so the preview shows only angle, power (as arrow length), the last shot and where it came down.
- The sounds are plain synth placeholders, made in code, not recorded; volumes are set by ear in code.
- Follow numbers: 1.8x zoom at most, 170 units of padding, 0.8 s hold, easing at rate 4 per second (constants in `SalvoViewer.Camera.cs`).
- The camera frames all shells together rather than one chosen shell (yours, say): with simultaneous volleys there's no single shell to follow.
- F9 and F10 for camera and sound, because letters always go to the order box.
- Not checked on screen or by ear: play mode hasn't been run.

## Later changes (2026-12-17)

- **Shot clock 15 s** (you chose it; was 10 s): `SalvoConfig.ShotClockSeconds` and the server's default.
- **Words sent at the buzzer** (you chose it): whatever is in the order box when the clock runs out goes to the gunner as if Enter were pressed (online it leaves 0.35 s early to reach the server in time; locally 0.05 s). A note says "SENT AT THE BUZZER". My call, flagged: the lead times (`BuzzerLeadOnline/Local` in `SalvoViewer.cs`).
- **Settings files and assets** (you chose them, for both games; see HOSTING.md, "Game settings"):
  - `Scripts/Settings/` (engine-free, also compiled by the server and SimRunner): `SettingsText` reads and writes a settings class as JSON with comments and trailing commas allowed. `GameSettings` holds the settings in force for each game: the connected server's while online, else this machine's own. Every `new ArenaConfig()` / `new SalvoConfig()` takes them in its constructor, so no game code had to change (the arena viewer included).
  - Server: `data/settings/arena.json` and `salvo.json` (`--settings DIR`), read at start, written in full with defaults if missing. Mistakes are logged and skipped. The log lists every value that differs from the default. SALVO's shop time and post-volley pause moved into `SalvoConfig` (`ShopSeconds`, `AfterVolleySeconds`) so a host can set them; the dev flags still win on test servers.
  - Protocol 8: Welcome carries the server's settings (the whole text, up to 64 KB), and the game's `NetClient` puts them in force until it disconnects. SALVO needs this: its replays rebuild each match locally (checked: a replay with your own different gravity desyncs, the server's stays in step).
  - Unity: the `Arena Settings` and `SALVO Settings` assets (`Resources/Settings`, made by **Coachbots ▸ Create Settings Assets**). They're loaded at Play, and their Inspector hides the per-room fields and rewrites the server's files on every change (buttons: reset to defaults, import the server's file, show it, write it now).
- **My calls, flagged:** per-room and per-arena-layout fields are left out of the files and the Inspector (arena size, cover, spawns, teams, drones, see-through cover; SALVO's best-of). The Unity asset is the master for your own server's files, so a hand edit is overwritten by the next Inspector change unless imported first. There are no per-setting descriptions in the files; field names, the header and the code's comments explain them. Field order follows the code (SALVO's money and prices come first because of how its two files compile).

## SALVO polish (2026-12-18)

From a review of the mode; you picked what to fix.

- **No more waiting out the clock.** A volley fires once every standing player's order is in and 2 s have gone by with nothing new (`OrdersInSeconds`). Typing or talking holds it (`SalvoHold`), up to the clock. Away players aren't waited for. Someone mid-sentence at the buzzer gets 1.5 s for the words to land.
- **Orders add up.** Each one in a volley builds on the last answer. If a newer one fails or comes back late, the last good answer fires. An order said while another is still out goes to the gunner together with it.
- **The aim on screen is the pending one:** the arrow and the AIM line move as the gunner answers.
- **Repair kit, digout, dirt wall:** picking one is the order. No words, no AI call.
- **Skip to the result** once every player's cannon is out: the computers' volleys resolve at once and the last one plays.
- **Round results** get a banner (`RoundOverSeconds`, 2.5 s) before the shop; the shop says what the round paid; the end panel has damage, knockouts and accuracy for everyone. The volley limit is shown, with a warning for the last five.
- **Voice:** hold TAB or the TALK button. Same listening as the arena and Punch! (`LocalEar`, or Windows dictation), with SALVO's own vocabulary hint.
- **Computers:** EASY, NORMAL, HARD (wind sense 0 / 0.6 / 1, power shake 12% / 4% / 0). In simulated rounds 16 / 22 / 32% of their shots hurt someone. BRACKETER goes after whoever hit it, BOMBARDIER the strongest, MOLE the weakest. No two share a name.
- **Menus:** arrows and Enter everywhere, hover highlight, HOW TO PLAY, OPTIONS, an Esc menu in matches (the first Esc clears half-typed words), room list pages, teams and difficulty for the host.
- **Drift:** when a replay doesn't match the server's state hash, the game says so and asks for the round again (`SalvoResync`), at most three times a round.
- **Text** is at least 12 pixels tall where the layout has room (windows from about 1600 wide; a 1280 window gets about 9).
- **Protocol 15:** hold, resync and skip messages; round pay and totals in the state; `RoomConfig.Skill`.

**My calls, flagged:** the 2 s and 2.5 s; TAB (letters always type, so V can't be the talk key here); NORMAL as the default; who each computer goes after.

**Open, yours:** a buried cannon with no digout can only wait for a blast to free it.
