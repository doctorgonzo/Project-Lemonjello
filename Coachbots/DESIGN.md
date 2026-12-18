# Coachbots: game design

"Coachbots" is a working name. Every number is a **tunable**: it lives in `ArenaConfig`, not in
game logic. Values marked *(proposed)* are Claude's suggestions waiting for your OK.
Items marked **Open** are undecided. Items marked *(provisional)* are placeholders Claude chose so
the code could be written; change any of them.

## Core loop
Two AI models each write the C# control code for a combat robot. The robots fight. Between
rounds, human coaches give their AI short plain-English notes; the AI rewrites its code; rematch.

## Look
Neon tactical vector style: dark grid, glowing outlines, tracers, combat data around events,
per-part health drawn on the robot, critical parts flashing. Mockup: `../art/neon-v2.html`.

## Parts
Seven parts on a Standard robot, each with its own **health** and **armor**. Other chassis drop a gun or add a
second main gun (see **Loadouts**); a part a chassis doesn't fit can't fire, be hit or be repaired.

| Part | Damaged (not destroyed) | Destroyed |
|---|---|---|
| Left / right tread | Lower top speed and turning; pulls toward the more damaged side | Half speed, pulls to that side |
| Both treads | | Can't move, can still shoot |
| Front hull | No effect | Main gun disabled |
| Rear hull | No effect | Large cut to speed and turning |
| Both hulls | | **Robot is out** |
| Main gun | Worse accuracy, slower fire rate | Can't fire |
| Machine gun | Worse accuracy, slower fire rate | Can't fire |
| Radar | Shorter scan range | Blind, except the direction hits come from |

**Radar and movement:** radar reaches about **94%** of its normal range while moving (raised from 25% by +25%, then +50%, then doubled on 2026-12-15) and **150%** *(proposed)* while holding still (both tunable).
**Radar sliders:** the setup screen has sliders for moving (10%-200%) and still (50%-300%) radar range, applied to the next match.
**Radar and cover:** cover blocks radar like it blocks shots (default since 2026-12-17; the setup screen and lobby can switch radar to see through cover).
**Opening boost:** for the first **5 seconds** of a match, radar range is **2×** normal *(proposed)*, moving or not, so robots can find each other across the arena.

**Ramming:** a collision does a little health damage to the part it strikes, **only if that part has no armor left**. It never wears armor. *(proposed)* up to 4 damage at full closing speed, nothing below 30 u/s.

*(provisional)* Both guns sit on one rotating turret. The radar sweeps its own cone.

### Which part a shot hits
A shot hits whichever side of the robot it strikes: the side strips are the treads, the front half
of the body is the front hull, the back half is the rear hull. A shot that strikes the hull has a
chance to hit a mounted part instead: front hull → main gun or machine gun, rear hull → radar.

## Armor: angled + flat + ablative
1. **Angled:** effective armor = armor / cos(impact angle). At or past the ricochet angle the shot bounces off.
2. **Flat:** damage taken = shot damage − effective armor (never below 0).
3. **Ablative:** every hit that doesn't ricochet wears that part's armor down.

## Weapons
- **Main gun:** slow, heavy, gets through armor; costs a little energy per shot.
- **Machine gun:** fast, does little against armor, wears armor down very slowly; shreds parts
  whose armor is gone.

## Destructible cover (decided 2026-12-16)
- **Chips away in chunks:** every cover block is made of square chunks about one robot wide. A shot damages the chunk it hits, and a chunk at zero disappears, so you can blast a hole or gnaw off a corner.
- **Everything damages it** at full value: main gun, machine gun and drone fire.
- **Toughness:** a chunk takes 3 main-gun hits.
- **Always on:** all cover in every match, with no setting.
- **Built 2026-12-16:**
  - Chunks aim for 60 units (one robot wide) and come out 50 to 67; health is 90, so 3 main-gun, 18 machine-gun or 23 drone hits.
  - Chunks per arena: Two Pillars 6, Crossroads 36, The Wall 11, Open Floor 4, Bunkers 12.
  - Robots, shots, radar, pickups and navigation all follow the cover that still stands. Online, chunk health travels in every frame (protocol 6).
  - Intact cover looks as before. Damaged chunks dim and crack at two-thirds and one-third health. A destroyed chunk bursts into shards, and the outline closes around the hole.
- **My calls, flagged (🔧):**
  - A robot needs a gap about 76 wide, so a one-chunk hole lets shots through but usually takes two chunks to drive through.
  - Bots are told a chunk's full health but not each chunk's current health.
  - Pickups can spawn where cover used to stand.
  - No feed line when cover is hit or destroyed.
  - The coach's match summary gets one "cover destroyed" line.
- **Sample bots shoot cover (decided 2026-12-16):** by personality. Brawler and Titan start after 1 s (changed from 2 s on 2026-12-16) of a blocked shot at an enemy they can see on radar; Skirmisher and Dart after 2 s (your call, changed from 4 s); Sniper never. They chew it with the machine gun and add the main gun only at 60% energy or more (🔧) with no repair wanted. They stop as soon as the line clears or contact is lost.
  - Result: 22 chunks destroyed across 50 test 1v1 matches (4 before bots shot cover). Win rates: Brawler 27%, Skirmisher 81%, Dart 78%, Titan 28%, Sniper 35%.
  - Known: Titan has no machine gun and starts at 40 energy, so it can't blast cover until it has picked up energy. A bot that loses radar contact (or with radar blocked by cover) never blasts.

## Order buttons and abilities (decided 2026-12-16)
- **Goal:** give the player more decisions during a match.
- **Bottom bar** of buttons with hotkeys, hidden from the opponent. Each press sets one live order instantly and free (no AI call):
  - Attitude: AGGRESSIVE / BALANCED / TIMID.
  - Cover: HUG COVER / FIGHT IN OPEN / BLAST COVER.
  - Target: REAR / LEFT TREAD / RIGHT TREAD / GUN.
  - Pickups: CHASE / IGNORE, plus RETREAT NOW.
- **Cooldown:** 5 s after any press.
- **Abilities:** each player picks one of three before the match, one use per round. Strong values:
  - Overdrive: 5 s of +60% speed and fire rate.
  - Emergency repair: restores the most damaged part fully.
  - Smoke: 6 s hidden from enemy radar and aim.
- **Computer opponents** imitate a player: they press the buttons and use an ability too.
- **Built 2026-12-16** (not yet seen in play):
  - Hotkeys: 1-0 for attitude, cover and target; Q chase, W ignore, E retreat now; F fires the ability. The bar is a strip under the arena; the camera shows more below the arena so nothing is covered.
  - Effects: overdrive is a yellow pulsing ring with speed streaks; repair is a green flash and a "part restored" card; smoke is a drifting cloud with the robot dimmed. A feed line appears when an ability is used.
  - Computer coach: checks every quarter second, presses a non-urgent button every 7-13 s. It goes timid or aggressive by the health gap, blasts cover after 3 s blocked, targets the enemy's weakest part, and retreats when a hull is under 30%. It repairs a part under 25%, smokes when hurt and under fire, and overdrives when closing on a weak enemy. It picks its personality's favourite ability half the time (Brawler and Dart overdrive, Skirmisher and Sniper smoke, Titan repair), otherwise random.
- **My calls, flagged (🔧):**
  - You start with no ability until you pick one.
  - Retreat now pulls back until 15% healthier than when pressed, like a typed "fall back and repair".
  - Emergency repair brings back a destroyed part.
  - Blast cover overrides Sniper's never-blast personality.
  - Buttons share the 5 s cooldown with typed orders, and don't count against the hourly typed-order limit.
  - Ability picks stay hidden from the opponent until used or revealed after the match.
  - Offline, computer robots' orders are hidden, including typed orders when you switch to viewing another robot.
  - Smoke hides a robot only from enemies; teammates and coaches still see it.
- **Known gaps:**
  - No ability picker on the online series-break screen.
  - "Before coaching" comparison matches get no computer coach or abilities.
  - The cooldown runs in match time, so slower during slow-mo.
  - A typed order still waiting on the AI is refused if a button press lands first.
  - Bots following the computer coach's orders simulate about 2.5 times slower (still far above real time).

## Tactics: energy, repair, mines, drone, zone (decided 2026-12-16)
- **Energy routing:** presets EVEN / GUNS / ENGINE / ARMOR on their own 8 s cooldown. The favoured system gets +30% (fire rate, speed, or 25% less damage taken); the other two get -15%.
- **Repair priority:** TREADS / HULL / GUNS / BOT DECIDES on its own cooldown (🔧 5 s, my number).
- **Mines:** 3 per round, dropped behind the robot. They arm after 1 s and stay hidden from the enemy until it's within 120 units. A hit does heavy tread damage and slows the victim for 3 s.
- **Call a drone:** once per round for 30 energy. A friendly drone fights for 15 s, attacking the nearest enemy robot or drone.
- **Zone:** appears at 30% of the match timer and moves to a new spot every 5 s. Standing in it alone gives energy and slow repair, and builds hold time. Holding it 15 s in total wins the round. CONTEST / IGNORE order buttons.
- **Computer coach** uses all of these too.
- **Built 2026-12-16** (not yet seen in play):
  - Hotkeys: Y U I O energy (even, guns, engine, armor); H J K L repair (treads, hull, guns, bot decides); Z X zone (contest, ignore); M mine; D drone. They sit on a second row of the bottom bar, and each group shows its own cooldown.
  - Numbers chosen by the agents (🔧 all):
    - Armor preset takes 0.75× damage; the guns and engine presets take 1.15×.
    - Mines drop 45 behind the robot, trigger within 36, do 40 tread damage ignoring armor, and halve speed for 3 s.
    - The called drone moves at speed 70.
    - The zone has radius 90 and jumps 1.5 to 3 radii each move. Holding it alone gives 4 energy/s and 2 health/s.
  - Hidden information: the server sends each team its own version of every frame, so the opponent's game never holds your unrevealed mines. Energy presets are visible only to your own team. Watchers see only revealed mines.
  - Computer coach:
    - Armor when badly hurt; engine when retreating or far from a wanted zone; guns at range with a clear line.
    - Repairs its worst part group first.
    - Drops a mine when chased or at the zone edge.
    - Calls the drone with 40 or more energy and the enemy within 600.
    - Contests the zone unless badly hurt, and always contests once the enemy has held it 8 s.
- **My calls, flagged (🔧):**
  - A revealed mine stays revealed.
  - A dead robot's mines stay live.
  - Drones don't trigger mines.
  - Called drones drop nothing and hostile drones ignore them.
  - The zone counts a robot as inside when its centre is.
  - Zone policy shares the order cooldown.
  - The engine preset also boosts acceleration.
- **Known gaps:**
  - No marker for the zone's next spot.
  - The coach's match summary doesn't mention mines or the zone.
  - No key legend in the online room screen.

## Energy, repair, pickups
- Energy pays for main-gun shots and repairs.
- **Repair** works only on damaged parts. A destroyed part is gone for good.
- One part is repaired at a time. While repairing, the robot **can't fire** and moves at **50% speed** (tunable).
- **Pickups** spawn at semi-random times and random places. They come from the match seed,
  so replays stay exact. Robots only see pickups **inside their radar cone**; bots must remember them.

## Sitting duck (decided 2026-12-15)
Robots locked in close must keep maneuvering instead of parking and trading shots.
- A robot within **120 units** (center to center, about one body-gap) of the enemy, moving slower than **15 u/s**, for more than **0.75 s**, becomes a **sitting duck**.
- A sitting duck takes **x1.5 damage** on every hit (shots and rams) until it moves or gets clear. Pushing nose-to-nose counts as stopped.
- Bots see `ISensors.StillUpCloseSeconds` / `ISensors.SittingDuck` and the numbers in `BotInfo`. The AI's instructions tell it to keep maneuvering when locked in, unless the coach explicitly accepts the penalty. Sample bots slide sideways and back out after 0.3 s.
- Viewer: an amber arc fills around the robot during the grace period, then a pulsing red ring, a SITTING DUCK card and a feed line. Hit cards on a duck show "(x1.5 DUCK)".

## Live orders (decided 2026-12-15)
Coaches can steer a robot mid-match without changing its code.
- **Orders (`ISensors.Orders`, a `CoachOrders`):** stance (aggressive / balanced / cautious), preferred range, flank side (left = counter-clockwise), cover use (hug cover / fight in the open), retreat-and-repair below an integrity level, target part (rear hull = get behind, treads = hit the side, front/guns = head-on), pickups (chase / ignore). Each field has a "bot decides" value; orders stay until replaced.
- **Giving them:** **T** opens the order line and the match drops to **x0.25** while you type (inspector: `orderSlowMotion`); Tab picks the robot, Enter sends, Esc cancels. **Hold V** and speak (Windows speech-to-text); letting go sends it (`voiceAutoSend`).
- **Translation:** the coach helper sends the words, the current orders and a one-line situation to **Claude Sonnet 5.5** (thinking off, low effort); it returns the full updated order set plus a short radio reply from the robot ("Copy. Closing in, circling left."). Anything it can't express is left as is and the reply says it needs a code change.
- **Chase pickups** outranks fighting: with energy under 85% the robot sweeps its radar for pickups and drives to the nearest one, turret still firing. Only a retreat order comes first.
- **Cooldown:** one order per robot every **5 s** of match time (`ArenaConfig.OrderCooldownSeconds`).
- **HUD:** current orders under each robot's corner panel, the cooldown, a radio card by the robot with the reply and how long the order took, and a feed line.
- **Code coaching:** the match report lists the orders your coach gave (never the other coach's), and the coding AI is told to keep honoring `Orders`. Sample bots follow them through shared helpers (`Range`, `Side`, `WantPickup`, `FollowOrders`).
- Ghost replays don't receive live orders.

## Navigation service (decided 2026-12-15)
Getting around cover is a built-in game service, so AI-written code spends its effort on tactics instead of re-inventing pathfinding.
- **How it works:** at match start every cover block is grown by the robot's collision radius plus 8 units, and the grown corners become waypoints, joined wherever a robot can drive straight between them. Routes are the shortest path over that map, so they hug corners and use every gap a robot fits through. The follower aims a short way ahead along the route, and aims at the corner itself on sharp turns so it doesn't clip cover.
- **Calls (`ISensors.Nav`):** PathTo / HeadingTo (shortest route), FindCover (nearest reachable spot hidden from a threat), FindFiringSpot (nearest reachable spot with a clear shot, at a preferred range), FlankRoute (to the enemy's side or rear, staying out of its line of fire where cover allows; spots that a wall or cover pushes back within 60° of the enemy's nose are rejected, and if all five usual spots fail it tries more distances and angles), IsFree and ClearShot.
- **Route variety:** each robot's route map is varied a little per match, seeded so the same seed always replays the same (ghosts and rematches stay exact). Three knobs in ArenaConfig: `NavRouteVariety` 0.15 (each link costs up to 15% more at random, so near-equal routes such as left or right round a pillar vary), `NavCornerVariety` 24 (corner waypoints sit up to 24 units further out from cover), and `NavWander` 50 (long straight legs bow sideways by up to 50 units). Ramming routes go straight. Set all three to 0 for identical routes every match.
- **The enemy:** routes swing around the enemy where radar last saw it (within the last second), unless the bot passes `avoidEnemy: false` because it has decided to ram.
- **Cost:** a small fixed charge against the bot's 200,000-operation tick budget: 2,000 per route, 6,000 per cover / firing-spot / flank search, 50 per IsFree / ClearShot. Built-in sample bots aren't charged when run natively.
- **Sample bots** use it through a shared `GoTo` helper (re-plans when the goal moves 40+ units or every 0.5 s); the old look-ahead steering is now only a fallback for heading-based moves (orbits, dodges).
- **Hunting (2026-12-17):** with no enemy in sight, sample bots first drive to where it was last seen (plus a little of its drift), then to whichever part of the arena their radar has swept least recently, weighed against distance and favouring spots hidden behind cover. They keep moving with the radar spinning, stop for most of a sweep on arriving, and give up on a goal they make no progress toward. Measured (SimRunner `search`, radar blocked by cover): time standing still while out of sight fell from 39% to 20%.
- **Measured:** on random goals across all arenas, planned routes reach 147 goals vs 106 with the old steering, and stuck time falls from 2.0% to 0.6% (The Wall: 28 vs 4).

## Arenas
Ten arenas, all 1600 × 900, every one mirrored through the centre so both sides get the same cover (`ArenaLayouts.cs`). Approved 2026-12-15: Two Pillars, Crossroads, The Wall, Open Floor, Bunkers. Approved 2026-12-17, denser and more varied cover:
- **Switchback:** walls hang off the top and bottom edges and force an S-shaped route; each has a foot pointing inward to hide behind.
- **Scrapyard:** 15 small crates of mixed sizes. Lots of peeks, nothing to sit behind for long.
- **Hourglass:** two huge blocks pinch the middle into one channel with a post in it; short walls and the blocks' lips cover the way in.
- **Pinwheel:** four hooked walls swirl round a central block; each hook makes a pocket facing the centre.
- **Colonnade:** a grid of pillars, thin at the edges and fat in the middle, so sightlines open and close as you move.

Every gap a robot is meant to use is at least 90 units wide (routes need 76); smaller gaps are closed by making the boxes touch.

## Drones (decided 2026-12-16)
- Hostile drones: small red X-frame quad-rotors with spinning rotor rings and a faint range circle.
- They fly over cover, drift slowly toward the nearest robot (**35 u/s** *(proposed)*, holding at 200 u) and shoot any robot within **350 u** *(proposed)* with a **light gun** (4 damage every **0.4 s**, halved from 0.2 s on 2026-12-16, wears armor slowly). Robots only: drones never shoot each other.
- **Destroyable** (40 health, no armor *(proposed)*); shot down, a drone **drops an energy pickup** (+25) where it fell and a new one appears at a random spot away from robots **20 s** later.
- Count: **setup screen slider, 0-6** (default 0). Their shots stop at cover. Bots see them in `ISensors.Drones`.
- Sample bots shoot the nearest drone when no enemy robot is close (or a drone is right on top of them).

## 3-4 robots (decided 2026-12-16)
- Setup **MODE**: 1v1, 3-robot free-for-all, 4-robot free-for-all, or **2v2 teams** (cyan + lime against magenta + white *(proposed pairing)*).
- Robot colors 3 and 4: **lime (#B6FF3B)** and **ice white (#E8F0FF)**.
- Friendly fire off *(proposed)*: shots and rams pass through teammates. Teammates always know each other's positions (`ISensors.Allies`); `Contacts` lists enemies only.
- Spawns: robots 0 and 1 on the arena's spawns; with 4, each spawn splits into a pair (teammates together in 2v2); with 3, the third starts off to the side of the centre.
- Winning: last robot (or team) standing; at time-up the best integrity among those still standing (a team's average, knocked-out members count 0).
- Live orders: **any robot**, Tab cycles through all of them. Code coaching works for every robot (Tab pages through them). Series and before/after ghosts stay one-on-one.
- HUD: compact panels, two stacked in each top corner.

## Multiplayer (decided 2026-12-16; plan in MULTIPLAYER_PLAN.md; phases 1-6 and 8 built; hosting guide in HOSTING.md)
- **Seats:** up to 4 humans per room, each coaching their own robot; empty robot seats filled by AI-only bots.
- **Finding games:** public lobby list. **Identity:** sign in with Google or Discord; your bot library lives on the server, and you can bring any saved bot.
- **Live orders:** opening the order line slows everyone to ×0.25, up to 10 s per player per match; voice orders unaffected.
  - Everyone sees "NAME IS GIVING ORDERS · SLOW-MO" while slowed, and your slow-mo meter is always in the HUD.
  - You order only your own robot (in 2v2 too; AI teammates can't be ordered).
  - The order line always shows how many orders you have left this hour.
  - Orders stay private until the match ends; then the room screen reveals them.
- **Coaching break:** 150 s between series rounds, ended early when everyone is ready, plus up to 60 s for rewrites still running. Online rewrites use Sonnet 5.5 for speed. About 20 rewrites per player per hour, the count always shown.
- **Series:** the room host picks single match or best of 3, 5 or 7.
- **Bots online:** a per-player library on the server; single-player coached bots upload when picked.
- **Secrecy:** code and orders private during play. Orders are revealed after each match, and code changes after each series round they fought in.
- **Format:** room host picks single match or best-of series. **Spectators:** anyone can watch from the lobby.
- **AI cost:** the designer's key pays, about 60 live orders and 20 code rewrites per player per hour.
- **Disconnects:** the robot fights on with its current code and last order, through every round of a series; the player can rejoin.
- **Rematch:** a REMATCH vote after a match or series. It starts once most players vote; non-voters move to watching and AI bots take their seats. Each player can change bot first.
- **Hosting:** the designer's PC behind a Cloudflare named tunnel for friend tests, then a cloud VM. Anyone with Google or Discord can play. AI spending stops at $5 a day for all players together. Friends get a Windows build with the server address baked in and changeable. **Web build:** dropped for now.
- **Title menu:** PLAY LOCAL and PLAY ONLINE over a dimmed live match. It watches a random live online room when one is playing; otherwise local sample bots fight.
- **Rooms:** public only. Players pick a free colored seat (in 2v2 that picks the team), and empty seats get random sample bots. Each human presses READY, and the host starts once everyone is ready.
- **Testing two players:** Unity's Multiplayer Play Mode (ParrelSync was tried first and dropped: it failed on Unity 6.7).

## Before/after and series (decided 2026-12-15)
- **Ghost overlay:** when a robot fields a coached version, the version it was coached from replays on the same seed, arena and opponent in the background. Its path shows as a faint dashed trail and outline, with a "PATHS SPLIT" marker where the new version first leaves the old route, and an X where the old one was knocked out. The HUD and the result card say how the old version did. **G** toggles it.
- **Code changes:** the coach screen keeps the AI's plain-English change list. **F2** (or the button) opens a side-by-side diff: removed lines red on the left, added lines green on the right, long unchanged runs folded. Up/Down/wheel scroll, PgUp/PgDn, N/P jump between changes, Esc back.
- **Version history:** each coach column shows the bot line's versions as chips (V1, V2...). Clicking one fields that version, to roll back or forward again.
- **Series:** the setup screen picks Single match, Best of 3, 5 or 7. The robots stay fixed for the series; each round moves to the next arena (starting from the picked or rolled one) with a new seed. Draws don't count. After each round that doesn't settle it, the coach screen opens for a coaching break; "START ROUND N" continues. R replays the current round (its result is replaced).

## Loadouts (decided 2026-12-15)
Every robot is built on a **chassis**. The bot declares it (`IChassisChoice`); bots that don't are **Standard**.
A coached version keeps its parent's chassis: the coaching step refuses rewrites that change it. Bots read their
own loadout from `BotInfo.Loadout` (whose specs already include the chassis) and see the enemy's chassis on radar
(`RadarContact.Chassis`, then `BotInfo.LoadoutOf`). All numbers live in `ArenaConfig` (`*Chassis` fields).
In the viewer each robot gets a **trim outline** and a small **chassis tag** in its chassis color, plus its own shape.

### Standard
Main gun + machine gun, all stats normal. Trim: soft white. Samples: Brawler, Skirmisher.

### Dart: glass cannon
- **Machine gun only**, no main gun.
- **+40%** top speed, acceleration and hull turn rate (turret turn unchanged). Armor **x0.6** on every part.
- Machine-gun hits wear armor **4x** as fast (0.4 per hit). Added after the first round-robin, where Dart lost
  every game to bots with machine guns: 5-damage rounds couldn't get through Standard armor.
- Look: arrowhead nose on the front hull, only the machine-gun barrel. Trim: lime green.
- Sample **Dart**: circles at long machine-gun range, jinking and reversing, strips armor; never repairs mid-fight.

### Titan: twin main guns
- **Two main guns** on one turret, side by side; **no machine gun**. Each barrel has its own trigger
  (`FireMainGun`, `FireSecondMainGun`) and its own reload, so it can fire one, the other, or both.
- Main-gun shots cost **x1.5** energy (4.5), so it can't keep both firing. Armor **x1.25**, added after the first
  round-robin, where Titan ran dry after about 9 shots and won 14%.
- The second gun is its own part (`PartId.SecondMainGun`): front-hull hits can strike either barrel, and both go
  offline if the front hull is destroyed.
- Look: twin parallel barrels and heavier hull outlines. Trim: violet.
- Sample **Titan**: plants at medium range, alternates barrels while energy is plentiful, one per reload when low,
  a salvo only for near-certain hits; chases pickups; repairs only with plenty of energy.

### Sniper: cautious marksman
- Main gun + machine gun. Radar range **+60%** (1200 normal, 1800 still). Armor **x0.85**.
- Look: extra-long main barrel and a big radar dish. Trim: deep blue.
- Sample **Sniper**: nests at long range near cover, fires only when steady and not rushed, hides behind cover
  when a heavy shot lands, repairs while hidden, uses the machine gun only up close.

### Round-robin (SimRunner, 5 arenas x 4 seeds x both sides = 40 games per pair)
Wins of the row bot against the column bot:

| | Brawler | Skirmisher | Dart | Titan | Sniper | Total |
|---|---|---|---|---|---|---|
| Brawler | - | 5 | 23 | 33 | 5 | 41% |
| Skirmisher | 35 | - | 37 | 36 | 37 | 91% |
| Dart | 17 | 3 | - | 21 | 12 | 33% |
| Titan | 7 | 4 | 19 | - | 29 | 37% |
| Sniper | 35 | 3 | 28 | 11 | - | 48% |

## Starting numbers *(proposed)*
Arena 1600 × 900 units. Robot body 60 long × 56 wide (treads are the outer 11 units each side).

| Part | Health | Armor |
|---|---|---|
| Front hull | 120 | 8 |
| Rear hull | 100 | 5 |
| Left / right tread | 60 | 4 |
| Main gun | 50 | 6 |
| Machine gun | 35 | 3 |
| Radar | 30 | 2 |

| Weapon | Damage | Projectile speed | Fire interval | Armor wear per hit | Spread | Energy |
|---|---|---|---|---|---|---|
| Main gun | 30 | 450 u/s | 1.6 s | 1.5 | 1° | 3 per shot |
| Machine gun | 5 | 650 u/s | 0.1 s | 0.1 | 3° | 0 |

Damaged guns: spread grows by up to +6° and fire interval by up to ×2 as health falls to 0.

| Movement and sensing | Value |
|---|---|
| Top speed / acceleration | 120 u/s, 240 u/s² |
| Hull turn rate / turret turn rate | 90 °/s, 120 °/s |
| One tread destroyed | −50% top speed, pulls 25 °/s toward that side |
| Damaged treads | top speed and turning scale down to 60% at 0 health; pull up to 25 °/s toward the more damaged side |
| Rear hull destroyed | −60% top speed, −50% turning |
| Radar | 45° cone, 750 u normal range (1125 still, ~700 moving), sweeps 180 °/s; range drops to 40% as health falls to 0 |
| Mounted-part hit chance | front hull → guns 20%, rear hull → radar 15% |
| Ricochet angle | 70° |

| Energy | Value |
|---|---|
| Max / starting energy | 100 / 40 |
| Repair | 10 health per second, 0.5 energy per health |
| Pickup | +25 energy, spawns every 5–15 s, at most 3 on the field |
| Critical threshold (part flashes) | 30% health |

Rough feel these numbers give: a straight-on main-gun hit does 22 to the front hull (30 − 8), so
about 6 clean front hits destroy it. A machine-gun round does nothing to fresh front armor
(5 vs 8) but 1 to a fresh tread (5 vs 4), and after ~40 rounds on one spot the armor has worn
down by 4.

## Coaching loop (built 2026-12-15)
- After (or during) a match, press **C** for the coach screen. Type a note for either robot (Tab switches), Enter sends it.
- The note, the bot's current code, a match report (stats, part damage, key moments, positions every 2 s, the bot's own log lines and errors) and earlier notes go to Claude, which returns a plain-language change list and a complete new file.
- The new code is compiled in a sandbox: only the bot API, math, strings, collections and LINQ; no files, network, threads, reflection, randomness, clocks or static fields. Compile errors go back to Claude automatically (up to 3 tries).
- **Operation budget** *(provisional)*: 200,000 operations per tick (loop passes, calls, array elements), 2,000,000 for OnStart. Going over cuts that tick's thinking short and is reported to the coach and the AI; the bot keeps playing.
- New versions are named "<Base> vN", saved under the player data folder, and appear in match setup. Rematch (F5) replays the same seed so the change is easy to see.
- Model `claude-opus-5-5`, effort `medium` (chosen 2026-12-15): about 1.5 minutes per rewrite (high took ~2.5). Tunable on the viewer.
- The AI's instructions live in `Coachbots.Dev/Coach/Prompts/system.md`. Its persona and tone are **Open**.

## Menus and controls (reworked 2026-12-18)
- **Arena menus use as little text as possible** (designer): icons, with the words in a tip on hover or keyboard focus. The match screen keeps its readouts.
- **Esc** opens a menu in a match, room or lesson (resume, restart, setup, options, leave) instead of leaving at once. **R** and **N** need two presses.
- **Setup is remembered** between runs; the seed can be typed. **Bot library** (L in setup) renames and deletes saved bots; a deleted bot moves to a "Deleted bots" folder beside the library.
- A local rewrite can be cancelled while the AI works. Code view keeps upper and lower case and wraps long lines.
- Sign-in buttons carry the Google and Discord marks.
- Smallest text is 10.5 px high at 720p.
