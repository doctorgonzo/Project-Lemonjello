# Punch!: design

*Status: design agreed 2026-12-17; phases 1-8 built (the whole plan), pending the designer's look and balance pass. Named **Punch!** by the designer on 2026-12-17 (working name was "Corner"). In code it's `Punch` (folder, assembly, class prefix), since names can't carry the "!".*

A boxing mode where you are the coach, not the fighter. Your fighter is an AI boxer that does what its corner tells it,
and the only way to fight is to talk to it: *"Hands up, be patient."* *"Go to the body."* *"He drops his left after the
jab, make him pay."* The fighter keeps following its last orders until it hears new ones. The skill is reading the
opponent and saying the right thing at the right time.

It's a behind-the-fighter boxing game in the pattern-reading style, with our own fighters, names and look. Nothing is
taken from any existing boxing game's characters, art or roster.

## Decisions (designer, 2026-12-17)
| Question | Decision |
|---|---|
| Name | **Punch!**, exclamation mark included (2026-12-17) |
| View | Behind the fighter, 2.5D. Fighters are **pseudo-3D wireframes** |
| Rounds | 3 rounds; **5 for title fights** |
| Order cooldown during a round | **3 s** |
| Refusals | **None.** The fighter always tries to follow orders. It only falls short where it physically can't (see Physical limits) |
| Coaching | A player coaches **exactly one fighter**, always |
| Cheek damage | Each cheek takes its own damage. A hurt cheek slows stamina recovery, and punches to an already-hurt cheek do extra damage |
| Rib damage | Left and right ribs take their own damage, and it **heavily** slows stamina recovery. Body work hurts stamina; head work hurts health (mostly) |
| Orders | **Voice only.** No typed orders (phases 4 and 5 merged). Number-key plans survive only as an editor-only developer shortcut (Alt + 1-9) |
| Fighter's voice | Heavy **8-bit grunge**: overdriven, sample-and-held to a cheap DAC's rate, crushed to 4 bits, with buzz, hiss and the odd cartridge skip |
| Rough language | Coaches swear. The corner AI ignores profanity and insults, never takes offense, and reads the order inside |
| Fighter's voice speed | At least 50% faster than the shared robot voice (now 1.6x; a setting) |
| Settings | Every Punch! tunable in a **Punch! Settings** asset (Resources/Settings): grouped, alphabetical, every field tool-tipped, like the arena's and SALVO's |
| Corner AI's role | It **is** the boxer. It thinks from inside the fight and turns vague shouts ("do something!", "he's figured you out") into a concrete plan, using the fight state |

## What already exists and gets reused
- **Hold-V voice orders:** Windows speech-to-text, with "LISTENING..." and "HEARD:" on screen (`ArenaViewer.Orders.cs`).
- **Translators from words to structured orders:** `OrderTranslator` (live robot orders), and `SalvoGunnerTranslator`, which also writes a spoken radio reply.
- **Synthesized speech** (`Speech.cs`) for the fighter's replies.
- **The deterministic sim pattern** (60 ticks/s, seeded, replayable), online live orders, rooms, the lobby, the game server, and SimRunner checks.

New work: the boxing sim and its fighter AI, the orders vocabulary and its translator, the 2.5D view, the opponents, and the corner scenes.

## Match structure
- **Rounds:** 3 rounds of **90 s of sim time**, or 5 for title fights. A fight ends in a KO, a TKO (3 knockdowns in a round) or a decision.
- **During a round:** hold V and speak. An order takes effect after a short "heard you" beat (about 0.5 s), and the fighter visibly switches stance at once, so it never feels ignored.
- **Order cooldown:** **3 s** between orders during a round. You coach; you don't play.
- **Between rounds, 40 s in the corner:** the conversational heart of the mode. The fighter reports how it's doing, built from real sim numbers (*"My right eye's closing, I can't see the hook coming"*, *"Left cheek's swollen, I can't get my breath back"*), and you talk strategy for the next round, back and forth by voice.

## The fight sim
A one-on-one sim, deterministic like the arena sim.
- **Fighter state:** **health** (mostly drained by head shots), **stamina**, **guard** (high, normal, low), **damage to each eye** (worse vision on a side means slower reactions to punches from that side), **damage to each cheek** and **to each side's ribs** (see below), and ring position (centre or ropes, near or far).
- **Offence:** jab, cross, hook (left or right), uppercut, body shot. Each has a **visible wind-up** (a tell), a speed, a stamina cost, and the openings it leaves.
- **Defence:** block high or low, slip left or right, duck, step back, clinch.
- **Counters:** a punch thrown into a slipped wind-up lands for extra damage. This is what makes reading patterns pay off.
- **Cheek damage:** head punches land on the left or right cheek (hooks and crosses mostly on the side they come from, jabs and uppercuts split). Each cheek's damage does two things (confirmed by the designer 2026-12-17):
  - **Slower stamina recovery:** each cheek at full damage cuts recovery by up to 25%, so two busted cheeks recover at half speed.
  - **It snowballs:** a punch to a damaged cheek does up to **+50% damage** at full cheek damage, scaling with how hurt that cheek is.

  So a coach should both *protect* a damaged cheek ("cover up on the left", "turn him so he can't reach the right side") and *target* the opponent's ("keep hooking that left cheek").
- **Ribs, and what body work does** (designer, 2026-12-17): body punches land on the left or right ribs (a lead-hand body hook on the opponent's right side, a rear-hand one on the left). *Numbers proposed:*
  - **Body work hurts stamina:** a landed body shot drains stamina straight away (2.5x its damage) and takes only a little health (25% of its damage).
  - **Ribs heavily slow stamina recovery:** each side's ribs at full damage cut recovery by up to 40% (both sides gone: 80%), stacking with the cheeks' slowdown.
  - **Head work hurts health:** head shots drain health, which is what leads to knockdowns.
  - **The "mostly":** a body shot that lands on a fighter with almost no stamina left and badly hurt ribs on that side drops them: the body-shot knockdown.
- **Knockdowns:** a 10-count with a recovery check driven by health and stamina. The corner can shout through it (*"Stay down till eight!"*), and when the fighter gets up is part of its orders.

### Physical limits (the only way an order falls short)
The fighter always tries. It only falls short of an order where its body can't do it, and it says so in its reply:
- **Out of stamina:** punches slow down and lose power, and "all-out" pressure can't be kept up.
- **Badly hurt or on the ropes:** footwork is slower, so "circle left" happens slowly.
- **Eye damage:** reactions to punches from that side are slower, whatever the orders.
- **Cheek damage:** stamina comes back slower, so high-tempo orders run out of gas sooner.
- **Rib damage:** stamina comes back much slower; a fighter with busted ribs can't keep up a busy tempo for long.
- **Knocked down:** no orders apply until it's up.

## Orders: what the coach can say
The translator turns speech into a standing **game plan**:
- **Guard:** high, normal, low ("hands up!").
- **Aggression:** survive, patient, steady, pressure, all-out.
- **Target:** head, body, mixed, or a side ("go after his left cheek", "work his right ribs").
- **Range:** inside, mid, outside ("stay on the outside, use the jab").
- **Tempo:** slow, normal, busy.
- **Focus** (one at a time): counter the right hand, work the jab, go for the KO, clinch when hurt, circle left, stay off the ropes, protect the left (or right) side...
- **Read** (optional): a pattern the coach has spotted, like "he drops his left after a jab". If it's real, counters against it get faster and stronger. If it isn't, nothing happens. This rewards actually watching the fight.

The fighter **answers out loud** in its own voice (*"Hands up. Got it."*). Emotional or vague input still works:
*"He's killing you!"* → survive, high guard, clinch when hurt. *"He's gassed, GO!"* → pressure, KO hunt.
A **keyword fallback** applies the common orders instantly and offline; the AI translator refines them when it answers.

## Opponents (all original)
A ladder where each opponent needs *different advice*:
1. **A patient counterpuncher** who punishes lazy jabs. Needs "feint, don't commit".
2. **A body-snatcher** who wears down stamina. Needs "elbows in, guard low".
3. **A slow giant** with a huge haymaker and an obvious wind-up. Read the tell, call the counter.
4. **A southpaw** whose angles break your fighter's default guard.
5. **A switch-hitter** who changes style every round, so the coach has to read again in the corner.
6. **A mirror boss** that uses the coach's own last order, one round later.

**The opposing corner is audible:** you hear their coach bark ("Go to the body!"). A fair tell against the computer, and the mind game in PvP.

## Modes
- **Career:** the ladder, with a short corner scene before each fight. Title fights are 5 rounds.
- **Online PvP:** two coaches, two AI fighters, one sim, orders as the only input. Reuses rooms, the lobby and online live orders. Spectators hear both corners.
- **Exhibition:** pick any two fighters and coach one of them. A player only ever coaches one fighter.

## View and UI
- **Behind your fighter, 2.5D,** in the game's neon line-art style. The opponent is big and readable, with clearly animated tells.
- **Pseudo-3D wireframe fighters** (designer, 2026-12-17). Each fighter is a low-poly model (6-8-sided limbs, a faceted head and jaw, gloves) on a skeleton of joints. Poses (guard, jab, hook wind-up, uppercut, block, slip...) are joint positions, and animation blends between them. Every frame the points are projected through a camera behind the player's fighter and the edges drawn as neon lines with `NeonCanvas`, so it matches the arena's look. **Hidden lines are removed:** faces are drawn back to front, each filled with the background colour before its edges are stroked, so the far side doesn't show through. Further lines are dimmer and thinner for depth. Tells flash amber on the moving limb, and damage shows on the model (a flickering, cracked cheek or eye panel). The view is display-only: the fight sim stays deterministic and doesn't know about the 3D.
- **Orders card**, always on screen: `GUARD HIGH · BODY · PATIENT · COUNTER RIGHT`, flashing when it changes, with the cooldown shown.
- The "HEARD: ..." transcript line and the fighter's reply bubble.
- Health and stamina bars for both fighters, plus eye, cheek and rib damage (a small face-and-torso diagram), and the round clock.
- **After the fight:** a coaching report with every order on a timeline next to what happened (*"Pressure at 1:12 → took 3 counters"*).

## Build order (each phase checked in SimRunner before the next)
1. **Fight sim:** fighter state (health, stamina, guard, eyes, cheeks, ribs, ring position), punches and defence, counters, knockdowns and the 10-count, rounds and judges, physical limits, and the fighter AI driven by standing orders. Checks: determinism, every order *measurably* changes behaviour, physical limits (including cheek and rib damage, and the body-shot knockdown).
2. **Wireframe view:** skeleton and low-poly models, pose library and blending, projection with hidden lines in `NeonCanvas`, ring and crowd, tells and damage on the model, the camera behind the fighter. **Decision point:** do fights look and feel right before building more.
3. **HUD and screens:** health, gas and face diagrams, orders card with the cooldown ring, round clock, fight intro, between-round and result screens.
4. **Text orders:** the orders vocabulary, a new translator (like `OrderTranslator`), the keyword fallback, and checks that phrases map to the right orders.
5. **Voice in the ring:** hold-V, the 0.5 s acknowledgement, the 3 s cooldown, spoken replies through `Speech`, the reply bubble.
6. **Corner scenes:** the fighter's report built from real stats, back-and-forth voice between rounds, the strategy carried into the next round.
7. **Opponents and career:** six original fighters with patterns and tells, the opposing corner's barks, the career ladder, 5-round title fights.
8. **Online PvP and polish:** rooms, lobby and server for two coaches, spectators hearing both corners, crowd, bell, commentary, the coaching report.
   - **A crowd that reacts to the fight** (designer, 2026-12-17; slot in phase 8 or earlier): each spectator picks a side when the fight is set up, a random split between fans of fighter 1, fans of fighter 2, and neutrals. Fans react in (near) real time to how their fighter is doing: up on their feet for a big shot landed or a knockdown scored, groaning and sagging when their fighter gets hurt or dropped. Neutrals react only to big moments: haymakers, shots that cause an injury, knockdowns. The view already draws every spectator separately and has a crowd-noise level, so this is per-spectator allegiance plus a reaction per event type.
   - **Crowd colours, energy and signs** (designer, 2026-12-17): each spectator is tinted the colour of the fighter it's rooting for right now (neutrals stay grey), and the colours can change as sentiment shifts: a fighter who's dominating wins neutrals over, and a beaten fighter's fans can go quiet or drift neutral. The more a spectator's fighter is winning (or losing), the more animated it gets (jumping, waving, slumping). Some spectators hold up signs reacting to what's happening: "HANDS UP", "LEFT HOOK", "BODY!", "TIMBER", and so on, driven by the same fight events.
   - **3D meeple crowd** (designer, 2026-12-17): spectators become little low-poly 3D meeples drawn like the fighters (hidden lines removed), not flat dots, so the colours, energy and signs read on real figures.

(Phases 1-5 were the first playable version; every phase is built now.)

### Clicking (2026-12-17)
Everything in Punch! works with the mouse (designer: no keyboard needed). Menu panels and the exhibition pick, the lobby rows and corners, the room's READY / START / title buttons, a hold-to-talk button (same as V), the bell / READY button on the stool, the pause / speed / camera / rematch / menu bar, and the result and report buttons. The keys still work as shortcuts.

### Phase 1 status (2026-12-17): done, pending the designer's look
Code: `Scripts/Punch` (own asmdef, engine-free, deterministic). Checks: SimRunner `punch` section, 35 checks, about 3 s. All numbers live in `PunchConfig` and are first-pass tuning:
- **Even fights** (both on default orders): about half the punches land, about 2 knockdowns a fight, first knockdown around round 2-3, and roughly 15% stoppages / 85% decisions. Identical orders split the wins evenly (200 fights).
- **Injuries build over the whole fight:** eyes average about 25% shut at the final bell. A shut eye sees punches from that side late and covers that side worse (26% of punches stopped on that side vs 44% on the good side). Busted ribs on both sides: 20% stamina recovery.
- **Body work vs head work:** body work holds the opponent's stamina around 32 (vs 81 against head work); body-shot knockdowns happen, but only on an empty tank with wrecked ribs.
- **Rock-paper-scissors, against an opponent who never adjusts:**
  - Body work beats a default fighter 37/40, and "hands low" answers it about evenly.
  - High guard + jab from outside beats a default fighter 36/40, and "work the body inside" beats it 40-0.
  - "All-out, busy" burns itself out (0/40). It's for the last 30 seconds, not a game plan.
- **Not in yet:** feints and the "read" orders (they need the opponent styles, phase 7), and fighter attributes (every fighter is identical for now).

### Phase 2 status (2026-12-17): done, pending the designer's look
Code: `Scripts/PunchWire` (engine-free: camera, skeleton with two-bone IK, 26 poses, rig animation from sim events, scene with hidden-line removal) and `Scripts/PunchViewer` (the Unity screen). Scene `Assets/Scenes/Punch.unity`, built by Coachbots > Build Punch Scene; PLAY PUNCH! (or P) on the title screen. Checks: SimRunner `punch-view` section (12 checks: bone lengths hold in every pose, punches read right, watching never changes the fight, faces sorted back to front, the opponent stays on screen and big, the ghost stays off the opponent's head).
- Number keys 1-9 pick game plans for your fighter (stand-ins for spoken orders); the rival's corner picks a random plan each round. Space pauses, F speeds up, C switches camera (behind / side / overhead), T toggles a title fight, N starts a new one.
- Rough edges left for later phases: the HUD is a bare readout (phase 3), the crowd is static apart from a bob with the noise level (reactive crowd in phase 8), and every fighter shares one body.

### Phase 8 status (2026-12-17): done (crowd, polish and online), pending the designer's look
**Online** code: `Coachbots.Dev/Server/PunchRoom.cs` (the room: two corners, watchers, the server plays the fight and reads both coaches), `Scripts/Net/PunchProtocol.cs` (the messages and `PunchMirror`, the client's copy of the fight), `Scripts/Punch/PunchMatch.State.cs` (the fight's whole state as bytes), `Scripts/PunchViewer/PunchOnline.cs` and `PunchViewer.Online.cs` (lobby and the online fight). Protocol 9 (`GameMode.Punch`, `RoomConfig.Title`, the server's `punch.json` sent at Welcome). Checks: SimRunner `punch-net`.
- **How to play online:** menu > ONLINE (needs the arena's sign-in). The room list shows Punch! fights; N makes one (T: title fight). In a room: 1 / 2 take the red or blue corner, R ready, the host presses Enter to start. An empty corner is the computer's. Anyone else in the room watches.
- **Coaching:** exactly as in single-player, but the server reads the words (op `punch` in the round, `punch-break` on the stool and before the bell), under the same budget and hourly limits. Enter on the stool is READY: the bell rings early once both corners are (pre-fight 25 s, break 40 s otherwise; the bell waits while a fighter is still answering).
- **Both corners are heard by everyone:** your fighter answers in its 8-bit voice; the other corner's words, its fighter's answers and the computer's barks come across the ring in the thinner voice.
- **Staying in step:** the server sends the seed, every plan as it goes in (with its tick), and ten times a second its clock, a hash and the whole fight state (about 300 bytes). Each client plays its own copy for smooth motion and loads the server's state when the hash disagrees, or when it's far behind (joining late, back from the lobby). This is needed: Unity's Mono keeps float sums in double precision mid-expression while .NET rounds each step, so the editor's copy drifts a bit now and then (seen: 5 of 24 checks in one round, each corrected). **The same thing can hit SALVO online**, which replays volleys from orders and only checks a hash: worth checking in the editor.

**Crowd and polish:**
Code: `Scripts/PunchWire/WireCrowd.cs` (who each spectator roots for and how it feels), the meeples and signs in `WireScene`, `Scripts/Punch/PunchCommentary.cs`, `Scripts/Punch/PunchCoaching.cs` and the match's order log, `Scripts/Audio/CrowdBed.cs`, four new sounds in `SfxBank` (Bell, PunchHead, PunchBody, PunchBlock), `Scripts/PunchViewer/PunchViewer.Sound.cs`. Checks: SimRunner `punch-crowd` and `punch-polish`.
- **The crowd:** 400 low-poly 3D meeples (extruded outlines, hidden lines removed, solid sides up close), 36% fans of each fighter and the rest neutral. Each is tinted its fighter's colour (neutrals grey); fans jump with arms up when their fighter lands big or is winning, and slump when it's hurt or losing. Neutrals rise only for big moments, and drift to a fighter who dominates; a beaten fighter's less loyal fans drift neutral. Signs go up for what happened ("LEFT HOOK!", "BODY!", "UPPERCUT!", "HANDS UP!", "FINISH HIM!", "TIMBER!", "GET UP!", "DOWN GOES TULL", "K.O.!"), never more than 8 at once, and never drawn over the opponent. Who's on top = recent damage landed, the cards, and the health gap. Cost: about 8 ms a frame in the editor (no glow halo on the crowd's lines).
- **Sound:** the ring bell (each round's start and end, three for a stoppage), leather on the head, thumps to the body, glove-on-glove blocks, and a looping crowd murmur that swells and brightens with the action. All follow the game's SOUND volume.
- **Commentary:** a ringside line under the clock: big shots, counters, clinches, knockdowns and the count, the finish, and in a lull how things stand (gassed, eye closing, working the body, winning the jab). Big moments always get a line; the rest wait at least 2.8 s. The player's fighter is "YOUR FIGHTER".
- **Coaching report:** R on the result screen: every plan you gave, when (round and clock), what came of it (landed, took, counters, knockdowns), and WORKED / EVEN / HURT YOU. A plan replaced within 4 s folds into the one that replaced it.

### Phase 7 status (2026-12-17): done, pending the designer's look
Code: `Scripts/Punch/PunchStyle.cs` (a fighter's body and habits, and the six opponents), `Scripts/Punch/PunchCpuCorner.cs` (the computer's corner: round plans, mid-round calls and the barks), traits wired into `PunchBrain`/`PunchMatch`, `Scripts/PunchViewer/PunchViewer.Menu.cs` (menu, career, exhibition, the audible rival corner), the pre-fight corner in `PunchViewer.Corner.cs`. Checks: SimRunner `punch-opponents` (each opponent beats the ordinary plan and loses to its own advice over 800 fights (80 until 2026-12-18: too few to trust); no one plan answers the ladder; barks speakable and true to the plan; the mirror copies your last round, not your next; the switch-hitter changes every round; styles measurably change the body). `SimRunner punch-scout [fights] [ids]` prints every opponent against 18 plans plus each answer, for tuning.
- **The ladder (all original; names and numbers are placeholders for the designer):**

  (The percentages are from phase 7. Today's are under "Review fixes" at the end.)

  | # | Opponent | Traits | What beats him (sim, 80 fights) |
  |---|---|---|---|
  | 1 | Silas Marrow "The Wait" | counterpuncher: reacts more, counters almost every slip, never adjusts | body pressure inside (you can't slip a body shot): 100%, ordinary plan 1% |
  | 2 | Mo Kettle "Gut Check" | body-snatcher, pressure inside, busy | guard low (elbows in) and stay long: 56%, ordinary 2% |
  | 3 | Oren Tull "Big" | slow giant: 1.5x power, tough chin, 1.6x tell, slow hands, extra reach, poor engine | hands high, counter the right: 51%, ordinary 14% |
  | 4 | Lefty Duarte | southpaw: punches swap hands; an orthodox fighter reacts late unless it circles left, which also takes power off his left | circle left: 74%, ordinary 11% |
  | 5 | Kit Sato "Chameleon" | a different style each round (body, counter, jab, all-out, patient) | read him each round; his corner's bark tells you: 68%, ordinary 3% |
  | 6 | The Echo "Champion" (title, 5 rounds) | copies the plan you used last round | keep changing so this round beats last round's plan: 53%, ordinary 0% |

- **The computer's corner:** a plan per round from the style, and mid-round calls (tie him up when hurt, go for the KO when you're gassed, elbows in when the ribs go, hands up when an eye goes; the counterpuncher and the giant are too stubborn to adjust). Every change comes with a bark, shown over their side and heard in a thinner voice across the ring.
- **Before each fight:** after the intro, the corner scene (25 s; Enter rings the bell): your fighter says what it's heard about this one, a scouting card shows, and you talk the round 1 plan through with the AI (it gets the scouting report, and so does every in-round message).
- **Menu:** CAREER (the ladder, progress kept on this machine, later fighters hidden until reached, the last one a title fight) or EXHIBITION (any opponent, T for 5 rounds). Esc in a fight goes back to the menu; in the career, Enter after a fight goes to the next one (or a rematch).
- **Balance note for the designer:** with the ordinary rival, a body plan wins about 70% while the ordinary plan wins about 30%, so body work is strong across the board. The opponents are built around that (several adjust to it), but it's worth a look in the balance pass.

### Phase 6 status (2026-12-17): done, pending the designer's look
Code: `Scripts/Punch/PunchCorner.cs` (engine-free: the fighter's report, the stool talk's message, the agreed plan carried into the round), `Scripts/PunchViewer/PunchViewer.Corner.cs` (the scene and the talk), `WireRig` seats and the walk, `WirePoses.Sit`, the corner camera and stools in `WireScene`, `Coachbots.Dev/Coach/Prompts/punch-between.md`, op `punch-break` (coach helper and server, billed as "corner"), `Speech.Clean` and an optional `speed` on `Speech.Say` (default unchanged, so the arena voice is untouched). Checks: SimRunner `punch-break` (every report line speakable; a report says only what the numbers back up, over 40 fights; 28 different lines over 60 fights; the message carries round, report and talk and fits the server's limit; phonemes tidied; the stool pose), `local-ai` (the stool op), `settings` (Punch! settings round-trip and reach the fight), and the manual `SimRunner punch-corner stool` (the real AI: 6/6, about 2.8 s each, phonemes speakable).
- **The scene:** at the bell both fighters walk to their corners and sit on stools; the camera leans in through the ropes at yours. It reports in two or three lines, worst news first, all from the real numbers ("My right eye's closing. I can't see them coming.", "He's killing me downstairs.", "His left eye's going.", "He got that one."), shown in a talk panel beside the round's numbers.
- **The talk:** hold V and talk. The keywords set the plan at once; the AI, as the boxer on the stool, answers in its own words (about 3 s) and sets the next round's plan. It writes its answer as phonemes too, so the 8-bit voice says exactly what it wrote. It's honest from the numbers: told "you're up on the cards" when it isn't, it said "Cards have me behind, coach. But I'll box, jab, stay long, cover ribs."
- **Timing:** 40 s (a setting); the bell waits while you're talking or it's answering; Enter rings it now.
- **Carried into the round:** the last few lines of the talk and the agreed plan go into every in-round message, so "like we said" works.
- **Settings:** the Punch! Settings asset covers the fight, body, punches (each punch's numbers), defence, footwork, clinch, knockdowns, the corner and the voice. The server reads `punch.json` (phase 8) and sends it at Welcome.

### Phases 4+5 status (2026-12-17): done, pending the designer's look (voice only, so text orders were folded into voice)
Code: `Scripts/Punch/PunchVoice.cs` (engine-free: the wire names, the keyword reading, the message to the AI, physical-limit replies), `PunchMatch.RefineOrders`, `Scripts/PunchViewer/PunchViewer.Voice.cs` (hold V, the reply bubble, the fighter's voice), `Coachbots.Dev/Coach/PunchCornerTranslator.cs` and `Prompts/punch-corner.md`, op `punch` in the coach helper and the game server (`/ai`, billed as "corner", its own hourly limit). Checks: SimRunner `punch-voice` (29 shouted phrases, swearing included, read right; heard orders reach the fighter; refine timing; wire round-trip), `local-ai` (the server's corner op), and the manual `SimRunner punch-corner` (the real AI against 15 vague, emotional, sweary and misheard shouts in real fight situations; 15/15, about 1.7 s each; re-run after any prompt edit, it costs pennies).
- **How a shout lands:** hold V and shout (Windows dictation). On release the keyword reading goes in at once, so the fighter answers within the half-second. The AI's reading follows (about 1.5-2 s) and quietly corrects the plan within the same 3 s window without a new cooldown; if it's later than that, it goes in as soon as the corner can be heard again. Words the keywords miss ("lean on him, make it ugly") wait for the AI. Offline, keywords only, and "Say again?" for anything else.
- **The AI is the fighter:** it gets the fight state (round, clock, both fighters' health and gas, its own injuries, the current plan) and writes a one-line "read" of what the coach means before the plan, so vague orders get boxing sense, not literal parsing.
- **Replies:** 28 fixed lines, shown in a bubble over your fighter and spoken through `Speech`, then crushed to 8-bit. Physical limits override the line ("Gassed, coach!", "Can't see it!", "My ribs, coach!").
- **The live server** needs a restart to serve op `punch`; until then the game uses the local coach helper.

### Phase 3 status (2026-12-17): done, pending the designer's look
Code: `Scripts/Punch/PunchReport.cs` (engine-free: per-round and whole-fight lines read from the event log, orders-card chips, cooldown, result headline, injuries in words) and `Scripts/PunchViewer/PunchViewer.Hud.cs` (layout only). Checks: SimRunner `punch-hud` section (the screens' numbers match the sim's own counters over 30 fights; rounds add up to the fight; every order shows on the card; the cooldown ring matches what the fighter accepts; the headline names the winner and how).
- **In the fight:** each fighter's name, health and gas bars, a dot per knockdown, and a small face-and-torso diagram (eyes, cheeks and ribs lit amber to red by damage). Round, clock (red in the last 10 s) and the judges' running cards. The orders card shows your standing orders as chips (guard and aggression always, the rest only when they differ from the default), flashes when new orders take effect, and has the cooldown ring beside it ("GO" when the corner can be heard). "HEARD: ..." shows in the half-second before the fighter changes.
- **Screens:** an intro (names slide in, rounds, "ROUND 1 · FIGHT!"; Enter skips), a ROUND N banner, a "DOWN!" call with the count, a between-rounds card (the round's score and who won it, both fighters' numbers, the biggest shot, injuries, a 12 s countdown; Enter starts early), and a result screen (headline, scorecards by round, fight totals).
- **Camera fix:** with your fighter's back to the ropes, the camera swings round over the ring instead of sitting in the seats (checked: it never leaves the ring), and spectators right on the lens aren't drawn.
- **RNG fix:** Punch!'s seeds are now mixed before use. Before, seed k+1 was seed k's fight one random draw later, so nearby seeds gave near-identical fights. The arena and SALVO RNGs have the same flaw; left alone because fixing them changes every existing replay and the live server's fights (designer's call).

## Phase 9 plan: defence craft (designer asked 2026-12-17; built, pending the designer's look)
Perfect blocks, weaving, counter-striking and stunned states. All four sit on code that's already there, so this deepens the fight rather than bolting on a new one. The coach still only talks: every new mechanic is something you can *order*, and something you can *see* go right or wrong.

### What's there today
- **Defence is per punch.** When a punch is thrown, the defender may react (`PunchBrain.React`: chance from guard, aggression, eyes and style, then a reaction time that stamina and a damaged eye slow down). If in time it picks **block, slip, duck or step back** (`ChooseDefense`). Otherwise only a passive guard can stop it (`PassiveBlockChance`).
- **Counters exist but are thin.** A slip or duck opens a 24-tick window (`CounterReadyUntil`); the next punch thrown in it is a fast rear hand. Separately, landing on a fighter mid-wind-up or in recovery is a "counter" worth x1.5 that also wipes out his punch. "Counter the right" (`Focus.CounterRight`) is the one order for it.
- **No stun.** Damage just drains health until a knockdown (or a body-shot knockdown on empty gas and bad ribs). There's no in-between "hurt" moment for the coach to react to.

### 1. Perfect blocks (the parry)
- **What:** a block that lands at the last moment on the right height. No chip damage, no stamina cost, and the attacker's glove gets knocked off line: his recovery runs longer (+8 ticks by default) and the defender gets a counter window, same as a slip.
- **How it's decided:** in `Resolve`, a block that was in place within the last few ticks before impact (`PerfectBlockTicks`, default 3) *and* at the right height is perfect. It falls out of reaction time naturally: a fresh, sharp-eyed fighter parries more; a tired one with a closing eye almost never does. A new style stat **Timing** nudges the window per fighter.
- **Orders:** "parry", "catch and shoot", "pick it off": a new focus that raises the block weight and holds the guard a beat later (more perfect blocks, but more punches get through when it's mistimed).
- **Seen and heard:** a bright flash on the glove, a sharper *tock* than the block sound, a crowd "ooh" from that fighter's fans, a commentary line, and a PARRIED line in the round panel and the report.

### 2. Weaving (head movement as a stance)
- **What:** today slips and ducks only happen as reactions. Weaving makes head movement a *standing* thing the fighter does between punches: the head keeps moving, so even punches he didn't react to can miss.
- **How:** a new orders axis **Head: Still / Move / Weave** (Move is today's behaviour).
  - **Weave:** passive avoidance of head shots, much better against hooks (rolls under) than straights; slips and ducks get likelier and faster; the punch rate drops a little (busy moving); costs stamina per second; *weaker against uppercuts and body shots* (the head's low and forward).
  - **Still:** a planted, high-guard shell. Better passive block, no slips, no stamina cost; easier to hit clean when the guard's wrong.
- **Orders:** "move your head", "bob and weave", "get under it", "stay low" → Weave; "stand your ground", "plant your feet", "shell up" → Still.
- **Physical limit:** weaving needs gas. Below a stamina floor he can't keep it up and says so ("legs are gone, can't keep moving").
- **Seen:** the torso sways and dips on a rhythm (a pose layer on the rig), hooks visibly roll over the top.

### 3. Counter-striking (make counters a craft, not a coin flip)
- **The counter fits what he made miss:** slip a jab → straight right over the top; roll under a hook → hook or uppercut on the way up; parry → a straight down the middle; step back from a lunge → a pull counter as he comes in.
- **Counters land cleaner:** a counter thrown in the window is harder to react to (the attacker is still in recovery), and the existing x1.5 applies when it catches him recovering.
- **Orders:** the existing "counter the right" stays, and gains siblings: "counter his jab", "counter the hook", "make him miss and make him pay" (any). Each sets *which* of the opponent's punches the fighter waits on, so the corner's job is to spot the habit ("he drops the left after the jab!") and name it.
- **The opponent adapts:** fighters with Adapts on throw less of what's being countered (they already adapt to guards), so a counter plan wears off and the coach has to change it.
- **Seen and heard:** a COUNTER! callout, a crowd pop, and the coaching report gets a "counters landed / counters eaten by type" breakdown.

### 4. Stunned states (the wobble)
- **What:** between "fine" and "down". A big enough shot leaves a fighter **stunned** for 1 to 3 seconds: legs going, reactions slow, guard sagging. It's the moment that decides fights, so it's where the coach's voice matters most.
- **Triggers:** a single shot over a damage threshold, a clean counter, or a burst of damage in a short time (say 3+ head shots in 2 s). Chin and current health decide the threshold, so a fighter already hurt wobbles more easily.
- **While stunned:**
  - reactions much slower, almost no slips or parries, the guard drops a level;
  - footwork slows and drifts (can stumble toward the ropes);
  - the next clean head shot has a big knockdown chance even with health left;
  - it wears off with time; a clinch ends it faster; and every stun in a round makes the next come easier.
- **What the coach can do (this is the point):** shout what he should do *right now*: "tie him up!" (clinch), "cover up!" (Still + guard high), "get out of there!" (step back, circle off), or "fire back!" (a desperate swing, sometimes lands). A stunned fighter takes orders slower and can mishear them.
- **The other corner:** "he's hurt, finish him!" switches its fighter to go for the knockout (more power punches, less defence), which can also be countered.
- **Seen and heard:** a wobble on the rig (knees bend, upper body sways), a flicker on the wireframe, a STUNNED tag on the HUD, the crowd on its feet. His voice goes slurred: the 8-bit voice slower and more garbled until he clears his head.

### 5. Haymakers (designer, 2026-12-17)
- **What:** every punch type can be thrown as a haymaker: harder to block, more damage, more gas, and a short cooldown before that fighter can throw another.
- **Numbers (first guesses, in the settings asset's *Haymakers* group):**
  - damage x1.6;
  - an active block stops it less often (x0.6), a passive guard x0.5, and the chip through a block doubles;
  - gas x1.8;
  - the wind-up is longer (x1.3, a bigger tell: easier to *see*, harder to *stop*, so it's slipped and weaved about as often as a normal punch);
  - a 2.5 s cooldown per fighter.
- **When he throws one:** "go for the KO" and all-out make it likelier, and a stunned opponent makes it much likelier. Patient, survive or a slow tempo make it rarer. New phrases point at the KO focus: "throw bombs", "haymaker", "sit down on it".
- **Stuns:** a haymaker that lands clean is the most likely shot to stun.
- **Seen and heard:** a bigger wind-up on the rig, a heavier impact sound, the crowd rising, commentary, and haymakers thrown and landed in the round panel and the report.

### How it lands (build steps, each checked in SimRunner before the next)
1. **Sim:**
   - add `Stunned` to `FighterState` (or a stun timer beside the state), the perfect-block test, the Head axis, and counter type choice;
   - new events: `Parried`, `Stunned`, `StunCleared`;
   - new fields in `PunchFighter` and `PunchMatch.WriteState/ReadState` (online snapshots need them).
2. **Settings:** every number goes into the Punch! settings asset in new groups (*Parry*, *Weaving*, *Counters*, *Stun*), alphabetized and tool-tipped like the rest. They also reach `punch.json` on the server.
3. **Orders and voice:**
   - the new orders in `PunchOrders`, the keyword phrases, the AI's orders list and its role prompt (when to use them, still ignoring rough language);
   - the fighter's replies (including "legs are gone" and the dazed lines);
   - the opponents' corners and their barks ("he's hurt!").
4. **Opponents:** give the six fighters defence identities (one master parrier, one bob-and-weave pressure fighter, a counter-puncher who punishes one punch, a big puncher who stuns but is stunnable), so scouting and the coach's plan matter more.
5. **View and sound:** weave sway and stun wobble poses, the parry flash, the HUD tag, the new sounds, crowd and commentary reactions, and the report lines.
6. **Online:** bump the protocol (the state snapshot grows), then re-run punch-net.
7. **Balance:** sweep every order against every opponent like the earlier phases, with a target for each mechanic. Rough starting targets: a parry on about 1 in 10 blocks, a stun or two per fight, about 1 in 4 counters landing.

### Calls made (designer, 2026-12-17)
- **Parry reward:** the counter window plus a longer recovery for the attacker.
- **Weaving:** its own orders axis (Head: still / move / weave), so it combines with any focus.
- **Stuns:** rare and long: 2-3 s, about one or two per fight.
- **Mishearing while stunned:** mild. He may only half-follow an order and says so; he never does the opposite.
- **Stunned voice:** properly garbled: slower, the pitch wobbling, extra crunch and dropouts, still understandable.
- **Haymakers** (added the same day): every punch type has a haymaker version; see 5 above.
- **Numbers:** parries, weaves and counters show in the round panel and the coaching report only, not as a live tally on the fight HUD.

### Phase 9 status (2026-12-17): done, pending the designer's look
- **Parry:** about 1 block in 15 by default and about 1 in 4 on the parry focus. It fades with gas and a closing eye, and fighters with good timing (Marrow, Sato) parry more. A parry slows the attacker's recovery and opens a counter.
- **Head axis:** still, move or weave. Weave dodges head shots with no reaction (hooks most, uppercuts least), costs gas, and drops back to move when the tank is low ("my legs are gone"). Still blocks more, never slips, and throws a bit less.
- **Counters:** you can wait on the jab, the hook or anything, and each choice reads that punch sooner and fires when it comes. Waiting on the wrong punch mostly lets it go. Fighters that adapt throw a punch less once it's been countered.
- **Stun:** a head shot's chance to stun is (damage / StunDamage)², or several shots close together can add up (burst). Hurt fighters stun more easily, and there's a 6 s immunity afterwards. Default vs default comes to about 2 a fight (one each), lasting about 2.1 s.
  - While stunned: slow to react, slower feet, a weak guard, and fewer punches. Orders are half-heard: only the most urgent change goes in, and the fighter says "what...?".
  - "Tie him up" gets a fighter through it.
- **Haymakers:** every punch type has one. Each is 1.6× damage, 1.8× gas and a longer wind-up, is harder to block (about 16% blocked vs 32%), and has a 2.5 s cooldown. Go-for-the-KO throws about 3× as many, patient a lot fewer. The wind-up glows red.
- **Opponents:** Tull's scouting now points at the haymaker, and his answer is "hands up, parry". Kettle weaves, and Sato parries in round 2 and weaves in round 3.
- **Gym talk:** the voice rules and both AI prompts know the usual corner lingo, for example get on your bicycle, box and move, bob and weave, slip and rip, tuck your chin, check hook, sit down on it, tie him up, steal the round and spit it out.
- **View:** the weave sway, the planted crouch and the stun wobble, with the figure flickering. The gloves flash on a parry, and a haymaker's wind-up is bigger and red.
  - A STUNNED tag flashes under the bars. That's state, not a tally; the counts are in the round panel and the report only.
  - Sounds: a high tock on a parry, a deep thump on a haymaker, and a ring in the ears on a stun. The commentary has lines for these too.
  - Stunned, the fighter's voice is slower and lower, with a seasick warble, smears and dropouts.
- **Protocol 10:** orders carry the head move. The live server needs a restart to pick it up.

## Phase 10 plan: dirty moves and a ref who responds (designer asked 2026-12-17)

### Calls made (designer, 2026-12-17)
- **Fouls:** low blows, headbutts, rabbit punches (behind the head), holding and hitting in the clinch, and late shots (on the break, after the bell).
- **Who fouls:** the coach can order it ("go low", "use your head", "rough him up inside"). Some rivals are dirty by style. Any fighter gets desperate and fouls on their own when losing badly.
- **The ref's eyes:** a real ref figure in the ring with a sightline. He moves to keep both fighters in view, and fouls on his blind side or buried in a clinch can be missed. He's drawn in the wireframe view.
- **Working the ref:** the ref hears the corner. "Ref, he's going low!" makes him watch closer. Overdo it and he gets annoyed and warns your corner instead. The AI reads ref talk like any other order.

### Proposed (designer confirmed 2026-12-17: "proposed defaults are good")
- **What each foul does:**
  - Low blow: gas and body damage; a clean one doubles the fighter over (a stun-like window).
  - Headbutt: a cut that feeds the eye and cheek damage, and can stun.
  - Rabbit punch: head damage when he's turned or ducking.
  - Holding and hitting: free shots in the clinch.
  - Late shots: free damage, but very easy to see.
- **Punishment:** a warning, then a point off on the cards, then a DQ. Blatant fouls skip straight to a point. A fouled fighter gets a short breather, a few seconds with the clock stopped.
- **The ref's other duties:**
  - He breaks clinches faster when one fighter keeps holding, and warns for it.
  - He stops it sooner when a stunned fighter is eating clean shots.
  - A bad clash of heads brings in the doctor; stopped on a cut early, it's a no-contest, later on it goes to the cards.
- **Refs per fight:** strict, lenient, or "lets them fight". Scouting says which one you've got.
- **Fair play stat** in the report: fouls thrown and seen, warnings, points lost.

### Phase 10 status (2026-12-17): built, pending the designer's look

- **Fouls**: low blows (more damage, a big gas drain, sometimes doubles him over), headbutts (in close, open cuts, can stun), rabbit punches (behind a ducking or weaving head, past the guard), holding and hitting, late shots (after the bell or on the break, nearly always seen), and holding (the ref counts clinches). Three dirt levels: clean, sneaky (only when the ref's view is poor), dirty. The coach orders them by voice ("hit him low when the ref isn't looking", "use your head", "keep it clean"); "go low" and "go downstairs" stay clean body work. Mo Kettle is sneaky. Losing fighters foul out of desperation. A fighter one point from a DQ drops to sneaky on his own.
- **The ref** is a figure in the ring (striped shirt, black trousers), with a sightline: bodies block him from behind, distance and clinches blur it, and he drifts off square-on, so nobody sees everything. Three kinds, picked from the fight's seed and shown in scouting, the intro and under the clock: **fair**, **strict** (sees about 58% of fouls, quick breaks, 1 warning), and **lets them fight** (sees about 38%, 3 warnings, long clinches, hates whining). The ladder runs warning, then points off, then a DQ. Blatant fouls skip to a point. The fouled man gets a time out with the clock stopped.
- **Working the ref**: any sentence to "ref"/"referee" is a complaint (the fighter answers "Tell him, coach!"). A right one (a real foul within 10 s) sharpens his eye on the fouler. Whining annoys him: first the corner gets warned, then a point comes off. CPU corners yell at him when fouled.
- **Stoppages are rare**: only for a fighter who clearly can't defend himself, stunned and nearly out, or both eyes shut and badly hurt, after a run of unanswered clean shots (about 0.02 a fight). **Cuts** grow from punches and butts. The doctor looks at time outs and between rounds. Accidental cuts give a no contest early and a technical decision later. A cut from a seen butt disqualifies the butter.
- **Shown**: the ref's calls mid-screen (BREAK!, TIME!, WARNING, POINT DEDUCTED, DISQUALIFIED, the doctor), the book under each fighter (warned, points off, one from DQ, cut), commentary, sounds, DQ/NC/TD results, and fair-play rows in the report. Protocol 11 carries the new orders. The live server needs a restart for it.
- Checked in SimRunner `punch-fouls` (`punch-p10` prints the numbers).

## Phase 11 plan: spectator mode and betting (designer asked 2026-12-17)

Watch fights you aren't coaching and bet on them with play money. During each round a ringside bookie asks a quick "flash bet" question; lock in an answer before time runs out to win a bonus.

### Calls made (designer, 2026-12-17)
- **Currency**: persistent play-money chips, saved between sessions. Going broke gets a small daily top-up. Never real money: nothing to buy, nothing to cash out.
- **Flash bets**: asked by an original bookie character at ringside. Questions come from templates built on live stats, so every one can be settled from the sim and costs nothing to run.
- **Fights**: a rolling card of AI-vs-AI fights, plus live online fights (watchers already exist from phase 8).
- **Odds**: simulated, not invented. Pre-fight odds come from simulating the matchup many times. Between rounds the prices move, re-simulated from the fight's current state (the snapshot code from phase 8 makes this cheap). Markets: winner, method, round.

### Defaults (designer confirmed 2026-12-17)
- **Wallet**: 1,000 chips to start. A daily top-up to 500 if you're below that. Minimum bet 10. Offline it lives in a local save (like the career). Signed in, it lives on the server with your account, so online bets settle there and can't be edited locally. Both show the same number once you sign in.
- **Pricing**: before the bell, 400 sims of the matchup, run off the main thread. A 5% house margin, so blind betting slowly loses. Markets:
  - Winner (draw included)
  - Method: KO/TKO, decision, or DQ / no contest / technical decision
  - Round group: early, middle, late, or goes the distance
- **Live prices**: in each break, 200 sims from the current state, and the board updates. Betting opens during the break and closes at the bell; nothing is taken mid-round except flash bets.
- **Flash bets**:
  - One a round, asked about 30 s in, with 10 s to lock in. They settle at the bell.
  - The question's window goes away as soon as it's locked in, by your pick or by the clock (designer, 2026-12-17). The result shows at the bell.
  - Free to enter. A right answer pays bonus chips scaled by how unlikely it was, priced by 100 quick sims from that moment.
  - Questions:
    - Who lands more hooks / body shots / jabs this round?
    - Will anyone go down this round?
    - Who lands the next haymaker?
    - Will the ref warn anyone this round?
    - Will he land 10 or more this round?
    - Does the cut get worse?
  - A question is never asked when its answer is already settled or nearly certain.
- **The bookie**: an original character with a name, a look in the crowd, an 8-bit voice and a few lines of patter. The name is the designer's call; I'll offer options.
- **The AI card**: a rolling card of 5 fights from the ladder rivals and generated fighters, with refs of every kind.
  - Before each fight: the tale of the tape (record, style, scouting, the ref).
  - During it, you hear both corners' barks (already there).
  - Speed buttons to skip ahead; bets on a skipped round still settle.
- **Spectators per fight** (designer, 2026-12-17): up to 12 watchers/bettors per online match (coaches don't count). A 13th is turned away with a clear reason; the room list shows N/12. The voice relay stays at about 32 kbps per stream, so 12 listeners × 2 coaches fits a home connection.
- **Online**: watchers bet on live fights with server-held chips. The server prices and settles them (it runs the real fight, so nobody can cheat by being a step ahead). The two coaches can't bet on their own fight, and they can't see watchers' bets.
- **Listen in** (designer, 2026-12-17): on a live online fight, a button toggles hearing both corners **live, in the coaches' real voices**.
  - The mic is recorded only while a coach holds push-to-talk, alongside the dictation. It's compressed and sent to the server, which relays it to watchers who are listening. It's **never stored**: no file, no log. Captions of the words and the fighter's 8-bit reply come with it.
  - Consent (designer): **on by default, with a setting to opt out**. The first time you play online, a notice says watchers can hear you and where to turn it off. An ON AIR light shows while you're heard, and "N LISTENING" shows by your name. A coach who opts out is text-only for listeners.
  - The other coach never hears you (that would hand him your plan); only watchers do.
  - Built (protocol 12): 8 kHz mono 4-bit IMA ADPCM in ~160 ms chunks, about 32 kbps per coach; the mic only runs while the button's held and someone's listening; the server drops anything faster than real time. The opt-out is "WATCHERS HEAR MY VOICE" in the online room.
- **Spectators per fight** (designer, 2026-12-17): up to 12; the coaches don't count. The 13th is told the fight's full, and the room list shows N/12.
- **Clickable everything**: bet slip, stake buttons, flash answers (the keys 1, 2 and 3 work too), and the Listen in toggle.
- **Stats**: a betting record (won, lost, biggest hit) and, signed in, a bankroll leaderboard.

### How it lands (each step checked in SimRunner before the next)
1. **Engine-free betting core**: wallet, markets, odds from sims (off-thread, deterministic per seed), and settlement for every market and flash bet. Betting never touches the fight's own state or RNG.
2. **Flash bet templates** with live pricing from the snapshot, and the "never ask a settled question" rule.
3. **Spectator mode in the viewer**: the card, the tale of the tape, the bet board and slip, flash bet prompts, results and the betting record.
4. **The bookie**: his look, voice and patter.
5. **Online**: protocol 12 for bets; the server prices, holds chips and settles; the leaderboard.
6. **Checks**:
   - Calibration: sim odds match outcomes within tolerance over many fights.
   - Every market settles correctly, including DQ, no contest and technical decision.
   - A blind bettor loses about 5%.
   - Flash questions are never already settled.
   - The wallet survives a restart.
   - Betting leaves the fight unchanged (same state hash).

### Phase 11 status (2026-12-17): done
- **Online half** (built in parallel, merged): protocol 12, the server's book and per-account wallets (`DATA/punch-wallets.json`), up to 12 watchers a fight, and live Listen in.
  - Voice is 8 kHz 4-bit ADPCM, about 32 kbps; it's relayed only to watchers who listen, never to the coaches, and never stored. Coaches can opt out.
  - Online watchers get the same betting HUD as the AI card.
- **Known gaps:**
  - Mic plus dictation together is untested on real hardware.
  - The first 100-300 ms of each listen-in transmission is probably clipped. The mic only opens while the button is held, by design; keeping it open would fix the clip but break that rule.
  - The 12-watcher check isn't atomic: two joins at the same moment could make 13.
- **Thin markets (fixed 2026-12-17 by heavy hands, below):** the method and round markets were thin because KOs were rare (about 2% in many matchups). About half of all fights now end in a stoppage.

### Phase 11 progress notes
- **Done**:
  - The betting core: wallet, markets, simulated odds, flash bets, settling. SimRunner `punch-bets` is all green; `punch-p11 [fights] [sims]` prints calibration.
  - Spectator mode offline: SPECTATE · THE BOOK on the menu runs a 5-fight AI card with the board, stakes, the slip, flash bets (click or 1-3), and THE BOOKIE (name confirmed by the designer; a wire portrait with a bowler hat and cigar, and an 8-bit voice). The wallet is saved in PlayerPrefs.
- **Calibration over 200 fights**:

  | Priced at | Won |
  |---|---|
  | 20-40% | 36% |
  | 40-60% | 47% |
  | 60-80% | 62% |

  Draws were priced at 12% and happened 14% of the time.
- **Balance finding**: a computer corner's protect-yourself plan (under 35% health) is too strong in some matchups. Oren Tull goes from 5% to win when healthy to 57% once hurt, against The Echo. It's not a betting bug (with fixed orders the prices behave), but it's worth a balance pass.
- **In progress**: the online half (protocol 12, server-held wallets and bets, the 12-watcher cap, live voice Listen in), built in parallel.

## Phase 12: a crowd worth watching (done 2026-12-17)
- **Status:** built as planned, with these numbers.
  - The lift is 5%, and only while the house surges for a fighter (65%+ behind him). A steady lift for whoever leads killed comebacks: with 10% the right advice against Mo Kettle fell from 52% to 43%.
  - Over 60 fights:
    - A full swing happens in 22.
    - The whole house turns in about 5 of 60 ordinary fights, and 9 of 16 dirty fights with a blind ref.
    - Surges settle within 30 s.
- **Showboating:**
  - LEFTY DUARTE is the showman (a default; the designer can move it).
  - Voice: "showboat", "play to the crowd", "ham it up", "stop showing off".
  - The AI has a `showboat` field.
- **The crowd's look:** seats follow the house with a ripple; angry is red with fists up, bored has arms folded; plus the slow handclap, the wave, and 1.5 s crowd cuts.
- **The crowd's sound:**
  - Chants use a rough name-to-speech reading; the player's own fighter gets "LET'S GO".
  - Boos, gasps, and the count-along.
- **The version on the title screens** is 69420.<phase>, from `BuildInfo`.

### Phase 12 plan (as agreed)
Designer's calls: surges that settle; anger from missed fouls, stalling, bad calls and showboating; a small lift for the fighter the house is behind; name chants, crowd camera cuts and the Mexican wave. No crowd meter.

- **In the sim, not the viewer** (`Punch/PunchCrowd.cs`). The lift means the crowd changes the fight, so it must be deterministic. It also rides in snapshots, so betting prices and online mirrors see the same crowd. It's an aggregate model (cheap enough for 400 pricing sims):
  - Each side has diehards (about 12% of the house, never flip) and leaners; the rest are neutrals.
  - `Support[2]` is the share of the house behind each fighter now.
  - `Temper` runs from hot to angry, and `Anger[2]` is who they're booing.
  - `Heat` is how loud it is, and `Surge` is {side, strength, seconds left}.
- **Surges:**
  - Knockdowns, big haymakers, flurries and comebacks (the hurt man landing big) start a surge.
  - A knockdown can carry everyone but the other side's diehards (about 85% of the house) for about 20 s.
  - When it fades, most go back to where they were, but about one in five converts stays.
- **Anger** (whole-house anger is reachable but rare):
  - A foul the ref missed: the crowd saw it. They boo the cheat and, if they keep missing, the ref.
  - Stalling: a low output window of about 10 s gets the slow handclap, then boos at both.
  - Bad calls: a robbery on the cards (the loser landed and hurt more), an early stoppage (the stopped man still above 40% health), or a soft deduction (a point off for holding).
  - Showboating: his fans love it, and everyone else gets livid.
- **The lift** (small): with 65%+ of the house behind him and not booing him, a fighter gets up to +5% stamina recovery while the house surges for him (a settings slider; 0 = pure spectacle). Nothing for the booed fighter: no penalty.
- **Showboating** (new): an order ("showboat", "play to the crowd", "get them going") that has him drop his hands and wave the other man in between exchanges.
  - It's a real risk, with his guard down while he does it.
  - Flashy rivals use it when they're well ahead.
  - It needs a protocol byte, voice phrases, and the AI prompts (then re-run punch-corner live).
- **The viewer** (`WireCrowd` maps the sim crowd onto 400 seats):
  - Allegiance moves seat to seat from where the moment happened, so a swing travels round the arena.
  - Angry pose: fists shaking, a red tint; dull: arms crossed.
  - Standing ovation on a full-house surge; more signs.
  - Crowd camera cuts of about 1.5 s on a full swing or a full turn, never mid-exchange.
  - The Mexican wave in a dull stretch, then the slow handclap if it stays dull.
- **Sound:**
  - 8-bit name chants ("MAR-ROW!") when a side is surging or holds most of the house.
  - Boos, gasps on a big miss, and the crowd counting along with a knockdown.
  - The roar follows Heat.
- **Checks (SimRunner `punch-crowd`):**
  - A full swing (80%+ behind one man) happens in some fights but not most.
  - A whole-house turn is reachable (a robbery, or repeated missed fouls) and rare.
  - Surges settle.
  - Stalling gets booed.
  - The lift is small (win rates move only a few points).
  - Deterministic, and snapshots round-trip.

## Heavy hands: more knockouts (done 2026-12-17)
The designer asked for knockouts well above real life ("this is a video game"): punches hurt a lot more, fighters recover less, and draws nearly never happen. Real men's pro boxing ends in a stoppage about 47% of the time (about 15% KO, 32% TKO).

**Where it landed** (480 fights, a computer corner on each side, every pairing of styles):

| Ending | Before | Now |
|---|---|---|
| Knockout | 10.8% | 45.8% |
| TKO | 1.3% | 6.7% |
| Decision | 75.8% | 47.5% |
| Draw | 12.1% | 0% |

**The numbers that changed:**
- `DamageScale` 0.15 → 0.24: head shots do 1.6 times the damage.
- Body shots do what they always did: `BodyStaminaDrain`, `BodyHealthFraction` and `RibDamagePerHit` were divided by the same 1.6. Scaled up with the head shots, "body, pressure, inside" beat nearly every opponent.
- Recovery: `RestHealth` 15 → 6 between rounds; a knocked-down fighter gets up with 30 health, not 45, less 10 for each knockdown so far (was 7); each knockdown adds 3.5 s to the count he needs (was 2.2).
- The ref: `StopStrict/Fair/Lenient` 5/6/8 → 4/5/6 clean shots, so the stoppage rule still fires now that the same punishment takes fewer punches.
- Draws: a round is 10-10 only within 2 damage (was 3), and a fight level on the cards goes to whoever dealt 4 or more damage over the fight (a split decision).
- The coaching report counts a knockdown as a fifth of a fighter's health (was a flat 6).
- The ladder, retuned so the right advice still beats each opponent and the ordinary plan still doesn't:

  | Opponent | Changed | Ordinary plan wins | Right advice wins |
  |---|---|---|---|
  | Silas Marrow | nothing | 1% | 89% |
  | Mo Kettle | nothing | 12% | 60% |
  | Oren Tull | power 1.5 → 1.45, chin 1.25 → 1.2, tell 1.6 → 1.9, gas 0.8 → 0.7 | 9% | 56% |
  | Lefty Duarte | power 1.15 → 1.0 | 16% | 66% |
  | Kit Sato | gas 1.0 → 0.9, hand speed 1.0 → 0.94 | 19% | 54% |
  | The Echo | power 1.15 → 1.05, chin 1.15 → 1.1, gas 1.05 → 1.0 | 16% | 68% |

**What it means in play:**
- Two fighters nobody coaches always finish early now (40 of 40 test fights). The corner's "tie him up" and "finish him" shouts at a stun decide fights far more than before.
- The ladder checks give the test coach those two shouts, as any coach would make them.
- Protocol 13: an older build's copy of a fight would drift from the server's, so it can't join.

**Found on the way:** a saved fight didn't carry stuns taken (which make the next stun easier), so a late watcher's copy could drift after a second stun. It carries them now, along with damage dealt.

**Tools:** `SimRunner punch-p12 kos [fights] [Field=value...]` (how fights end), `punch-tune [fights]` (the default plan and every answer against the ladder), `punch-search ID fights Field=a,b,c...` (every combination of a fighter's numbers). `PUNCH_CFG` and `PUNCH_STYLE` environment variables override numbers for a run without a rebuild. SimRunner now builds optimized (2 to 4 times faster, same results to the bit).

## Risks
- **Shouted speech** trips up recognition. The keyword fallback and the on-screen "HEARD" line keep it honest.
- **Translator latency** (about 1 s). The keyword path applies common orders instantly while the AI refines them.
- **"The AI ignored me."** Prevented by the instant stance change, the spoken acknowledgement, and replies that name the physical limit when an order can't be fully carried out.

## Still open
- Nothing on the plan itself: every phase is built. The name is settled (Punch!, with the "!").
- The designer hasn't yet reported on how the later phases feel in play.

## Fight music (2026-12-18)

The designer's calls: the music follows **your fighter's fortunes**, with real tempo changes, in the match songs' synth
style with a Rocky-style brass undertheme; the crowd ducks under the swells; a watcher hears the fighter they bet on.

- Four songs, one per fight in turn (TEN COUNT, SOUTHPAW, LATE ROUNDS, GLASS JAW, in `Audio/PunchSongs.cs`), driven by `PunchViewer.Music.cs`. Made on each PC, so online each coach
  hears their own fighter's version. Nothing goes over the wire.
- Tempo follows the action and his fortunes (about 0.6x to 1.3x of 112 BPM). Layers: brass fanfare when well ahead,
  extra drums when pressing, a lift in a round's last ten seconds, a heartbeat when hurt. Losing drops the bright
  instruments; on the canvas it is pad, kick and heartbeat.
- A haymaker landing (either man's) triggers a brass-and-crash hit on the next sixteenth, so it stays in time.
- Your fighter stunned: the music goes drunk and underwater (heavy low-pass, a pitch sway, tempo 0.62x).
- Stun visual: stars wheel round the head, the body flickers amber, and STUNNED beats large under the bars.

## Impact (2026-12-18)

The designer: "the hits land with about as much impact as a wet fart ... we desperately need to juice up Punch!" All
four offered effects were picked, at the "punchy" setting (felt on every clean shot, saved up for the big ones).

- **Hit-stop and shake:** the fight freezes 0.02 to 0.09 s on a landed punch, by damage; the camera jolts. 0.13 s for a
  haymaker, 0.16 s for a knockdown.
- **Bursts:** sparks thrown the way the punch travelled, a shock ring with spokes, sweat off the head. A small spark on
  a block or parry.
- **Slow motion and punch-in:** haymakers (0.55 s at 0.3x), stuns (0.4 s at 0.45x), knockdowns (1.1 s at 0.25x) and
  the finish, each with a camera push and a flash across the picture.
- **Body reactions:** the head snaps further and the body rocks back by damage; body shots fold him over; every hit
  shoves him back a step that springs back. The puncher's glove flashes. A deep thump under the big ones.
- Code: `PunchViewer.Juice.cs` (timing and triggers), `WireScene` (bursts, shake), `WireRig` (reactions). Offline the
  sim itself slows; online only the picture does, since the server runs the fight.
- **Then 40% more of everything** (designer, same day: "about 40% juicier ... and i mean everything"): one dial,
  `WireScene.Juice = 1.4`, scales the freezes, shake, bursts, slow motion, punch-in, flash and reactions, so the
  figures above are the 1.0 values. The camera now also tightens on any big landed punch, not only the special ones.

## Punches that connect (2026-12-18)

The designer: "the punches still don't really look like they're connecting... it's not a juice problem, it's an animation thing". It was: the fixed punch poses reached 64 cm and the fighters stood 95 to 195 cm apart, so a landed glove stopped about 86 cm short of the man it hit (measured: 0% of landed punches within a glove's width).

- The view draws the fighters closer than the sim has them (`WireRig.Shown`), and the puncher steps in with the punch.
- In the last part of the wind-up the glove is aimed at the real spot on the other fighter (head or body), and once both figures have moved for the frame the landed glove is put on that spot again (`WireRig.Connect`).
- The glove stays on the spot for a tenth of a second (less on a block) before it comes back.
- The camera sits a little closer and higher to suit the closer fighters.

Measured by `SimRunner punch-view` (three fights at 60 fps): 100% of landed punches within a glove's width, mean 10.5 cm; 99% of blocked punches on a glove.

## Combinations and single shots (2026-12-18)

The designer: "we need a way to tell the bots to throw combos or single punches. 'punches in bunches', '1-2 to the guts' stuff like that should produce workable results".

A new order, `Combo`, and a called combination, `Pattern` (up to four punches):

- **Mixed** (the default): one punch at a time, as before.
- **Single shots**: each lands 15% harder; he throws about 40% less often.
- **In bunches**: two to four punches with a third of the usual pause between them. From the second punch on the other man is 22% less likely to react. Each carries 10% less, he starts fewer attacks, and the last punch leaves him open 25% longer. A haymaker only comes as the last punch.
- **A called combination** ("one-two", "jab, cross, hook", "double jab, right hand", boxing numbers 1 to 6): thrown in that order every time. Each punch carries 20% less and, being the same every time, gets no bonus against his reactions.
- The target still decides head or body. There is no body jab or body cross in the sim, so a called combination with target body throws the same hands as body hooks: "one-two to the guts" is left to the body, right to the body.
- A combination stops when he is stunned, floored, tied up, out of range or out of gas (unless told to go all out).

Words: the keyword parser reads runs of punches by number or name before its other rules, plus "punches in bunches", "put your punches together", "one at a time", "pick your shots" and the like. Both AI prompts have the two fields and the gym talk for them. Two new replies: "Punches in bunches." and "One at a time."

Balance (`SimRunner punch-combos`, 120 fights each): against mixed, bunches win 49%, single shots 57%, the one-two 59%, jab-cross-hook 53%; bunches beat single shots 43%. A one-two to the body does about as well as plain body work (28% against 30%), which was already the slower road.

Orders and the saved state carry both fields: protocol 14.

Not done: the computer corners never order combinations or single shots (except The Echo, who copies yours).

## Review fixes (2026-12-18)

Fifteen fixes from a review of the whole mode. Protocol 16: the fight's numbers changed, so an older build can't join.

**The fight**
- **A stun's orders end with the stun.** The computer's corner shouts "tie him up" or "finish him", and 1.5 s after both heads clear calls him back to the round's plan ("Back to work!"). Those orders used to stand until the bell, so a body puncher stunned once clung on or head-hunted for the rest of the round. The Echo goes back to his copy too.
- **Circling counts.** Circling away from the other man's rear hand (right against an ordinary fighter) takes 16% off its punches, circling into it 6%, and either way he works off the ropes. Circling left against a southpaw keeps its own, bigger numbers.
- The ordinary rival's corner picks from more orders (counters, parrying, weaving, staying off the ropes).
- **Retuned**, since every opponent got better at sticking to his plan: Tull (power 1.4, hands 0.76), Sato (chin 1.06, engine 0.86), The Echo (chin 1.17). Over 800 fights, ordinary plan / right advice: Marrow 0 / 91, Kettle 14 / 64, Tull 15 / 59, Duarte 12 / 57, Sato 17 / 52, The Echo about 17 / 55. The ordinary rival loses to the ordinary plan 28% of the time.

**The picture**
- Southpaws are drawn southpaw: every pose in the mirror (`WireRig.Mirrored`).
- Feet stay where they're planted and step. Getting up goes by way of a knee (0.9 s). A body-shot knockdown folds him onto his knees and gloves. Fighters walk out from the stool. At the end the winner's gloves go up and the loser hangs his head.
- Your own fighter is still a ghost, but the arm that's punching is drawn plainly, and all of him shows for a moment when he lands one or takes one.
- A knockdown is watched first: the cut to the crowd waits for the slow motion to end and the count to reach two, and it cuts back rather than sweeping.
- The result waits about 3 seconds for the finish (a click or Enter brings it now).
- At the ropes the camera keeps its distance and the side it picked.

**The screen**
- One line of news under the clock, by importance: paused, notes, who's down, the ref, time out, commentary. "YOU'RE DOWN" and "YOUR ROUND" know which corner you're in, and watchers get names.
- The orders card shows fouls and showboating, and strikes out what his body won't do right now (no gas, no legs).
- Nothing is drawn smaller than 11 units, 13 in a small window. Crowd signs keep off the HUD.
- The career panel shows one man's scouting at a time (the next, or the one under the pointer). Champions get NEW CAREER (asks once more).
- If Windows' speech recognition is off, the talk button becomes TURN ON VOICE and opens that setting.

**Underneath**
- Everything a fight leaves behind is cleared in one place (`ResetFightState`): a pause used to carry over and freeze the next one.
- A stool answer that comes after the bell can refine an order just given, or is dropped. It no longer uses up the next shout.
- The crowd's voices are made on another thread when the fight starts, not at the first knockdown.
- An error in an online fight calls it off, gives the bets back and leaves the room open.
- The broke top-up is 500 chips (was 200), once a day, for anyone under 500.
