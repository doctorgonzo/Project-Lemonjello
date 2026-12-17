# Black Box: design proposal

*Status: proposal, parked 2026-12-17. Nothing is built. Every item under "Open calls" is the designer's to make.*

A crew of robot pilots keeps a failing space station alive through hands-on piloting challenges. One of them is a saboteur.
After every shift an AI **Warden** interrogates everyone by voice and checks their stories against the flight recorder.

It's a board-game-like mode: social deduction, dexterity rounds, and an AI that runs the table. It's built for groups on
voice chat (Discord), and aims for big moments: lies caught live, a replay clip the whole lobby watches together,
innocent players with bad aim looking guilty.

## Players and roles
- **4-6 players**, all on voice (Discord or the in-game mic).
- **Crew:** everyone but the saboteur. They win by repairing **4 of the station's 6 rooms**, or by ejecting the saboteur.
- **Saboteur:** one player (maybe two at 6 players). They win if **station integrity reaches 0**, or by surviving to the end of shift 5.
- Roles are dealt secretly at the start. Only the saboteur knows their own role.

## The board
- A station map of 6 rooms: Reactor, Hangar, Comms, Vents, Armory, Bridge. Each room is one of the existing arenas with a task built on top.
- **Integrity track**, starting at 10. Failed tasks, core hits and friendly kills tick it down.
- A match is **5 shifts** of about 4-5 minutes each, so 20-25 minutes total.

## One shift

### 1. Briefing (20 s)
The Warden announces the room and the task in its TTS voice, and the board zooms in. The saboteur privately gets a
**sabotage card**: a specific bonus objective ("make the core take 2 hits", "get Ana below half health"). That gives the
saboteur a reason to act, and gives the crew patterns to spot.

### 2. The task (60-90 s): the dexterity part
Every player **pilots their own robot by hand**. That's new for Coachbots: direct driving and aiming instead of coached AI.
Tasks are built on systems the game already has:
- **Reactor:** a destructible wall shields a glowing core. Shoot out the marked chunks without clipping the core.
- **Hangar:** escort a slow cargo drone through Switchback while hostile drones fire at it.
- **Comms:** hold radar beams on moving dishes at the same time. Cover blocks radar, so pilots must reposition.
- **Vents:** drive in convoy through Scrapyard's gaps without bumping anyone.
- **Armory:** clear targets in a called-out order against a timer.

Friendly fire is **on**, so "accidents" are deniable. Each player sees **only inside their own radar cone**: nobody sees
everything, so testimony matters. Everyone's blind spots overlap, and the saboteur works inside them.

### 3. Interrogation (~90 s): the AI part
The Warden goes round the table and asks each player **1-2 specific questions**, written from that shift's replay:

> "Mike. At 0:42 the core took a hit. Where were you, and what were you shooting at?"

Players answer **out loud** (push-to-talk, about 15 s each). The Warden compares the answer with the flight recorder and gives a finding:
- ✅ *"Consistent. Telemetry confirms Mike was escorting the cargo."*
- ⚠️ *"Partly true. Mike was near the cargo, but he fired 4 shots toward the core."*
- ❌ *"Mike says he was in the north corridor. Mike never left the south half."*

The evidence is real but **ambiguous on purpose**: "fired toward the core" could mean aiming at a drone in front of it.
Clumsy innocents look guilty; careful saboteurs look clean.

### 4. The black box clip
Before the vote the crew **votes on one moment** to replay (or the Warden picks the most suspicious one). Everyone
watches the **same 5-second clip** together, in the ghost-replay style. This is the mode's signature moment: the whole
lobby finds out at once whether that shot was a mistake or murder.

### 5. Debate and vote (60 s)
Open voice argument, then a vote: eject someone, or skip. The Warden reveals the ejected player's role with a dramatic
line. An ejected innocent becomes a **ghost** with a small helper drone, so they stay in the game.

## The saboteur's toolkit
- **Deniable sabotage:** friendly fire, rams, body-blocking, "missed" shots, slacking on the task.
- **Sabotage cards:** bonus objectives that pay off in extra integrity damage.
- **Frame (once per game):** plant a fake log entry pointing at another player, which the Warden reads out as evidence.
  It lets the saboteur turn the AI against the crew, so "the Warden said so" is never final.

## What the AI does
- **Speech-to-text** for every answer.
- **Fact sheet:** the deterministic replay boiled down to per-player facts (positions over time, shots and their
  targets, hits, bumps, cover destroyed). The Warden may only state facts from the sheet and **never invents anything**,
  so its findings can be trusted, apart from the saboteur's one Frame.
- **Question writer:** picks the moments that most need explaining (core hits, friendly fire, long idle stretches, odd positions).
- **Consistency judge:** compares each spoken answer with the facts and words the finding.
- **Warden voice:** TTS with a personality (see Open calls).

## Reuse vs. new work
**Already in the game:** deterministic sim with exact replays, the ghost replay view, destructible cover, drones,
10 arenas, rooms and lobby, the game server, the voice coaching pipeline, the local AI client.

**New:**
- Hands-on piloting: direct human driving and aiming of a robot.
- Task objectives per room, and the integrity track.
- Roles, secret sabotage cards, the Frame ability.
- The fact-sheet builder (replay to per-player facts).
- The interrogation flow and UI, and TTS for the Warden.
- Clip voting, the eject vote, the ghost role.

## Moments it's built for
- The Warden catching a confident lie, and the lobby losing it.
- The clip showing the "obvious" saboteur was trying to help, and it was a teammate's stray shot.
- The saboteur using Frame, the crew trusting the Warden, and ejecting an innocent.
- An honest player stumbling through an alibi because their aim really was that bad.

## Open calls (the designer's)
1. Player count: 4-6, and two saboteurs at 6?
2. Does **Frame** exist? Spicier, but the Warden becomes less trustworthy.
3. Ghost role for ejected players: helper drone, or spectator only?
4. Hands-on controls: twin-stick style (WASD to drive, mouse to aim) or tank controls?
5. Name: "Black Box" is a working title.
6. The Warden's personality: deadpan, unhinged, or petty?
