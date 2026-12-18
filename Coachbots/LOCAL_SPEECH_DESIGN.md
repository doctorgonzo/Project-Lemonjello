# Local speech: design

Decided by the designer on 2026-12-17: the game does its own listening, with the **Small** Whisper speech model running on the player's PC. This replaces Windows dictation for voice orders where the PC is fast enough.

**Why:** Windows dictation can't be pointed at a microphone (it always uses Windows' default), needs a Windows privacy setting turned on, and sends the player's voice to Microsoft. With its own listener the game can have a real microphone picker, works offline, and keeps the voice on the PC.

## Where it stands (2026-12-17)

Built: the engine in the project (whisper.unity 1.4.0, Vulkan), the game's own recording with a lead-in, Punch! voice orders through it, listen-in sharing the recording, the VOICE ORDERS row in OPTIONS with the model download, and the README. Off by default.

- **In Unity on the designer's RTX 2060:** the 15 test clips, 13 right, 0.40 s average. One garbled clip took 2.9 s.
- **Choices made so far:** no fallback for slow PCs beyond leaving it off (designer: friends all have good cards). The model is downloaded once from huggingface.co, not the game server, and checked by SHA-256. The MICROPHONE row is the game's own choice while this is on.
- **Not done:** an order spoken live in a fight hasn't been tested. The arena's voice orders still use Windows dictation. The two missed test orders haven't been re-recorded.

## What was measured

15 shouted orders recorded by the designer on their laptop (Ryzen 7 4800HS, RTX 2060 6 GB), 2026-12-17.

| Model | On the graphics card | On the processor only | Orders right |
|---|---|---|---|
| Small (about 470 MB) | 0.20 s (slowest 0.26) | 2.2 s to 4.1 s, by engine | 13 of 15 |
| Medium (about 1.5 GB) | 0.41 s (slowest 0.48) | 6.4 s to 14.3 s, by engine | 13 of 15 |

- Medium was no more accurate than Small on these clips, so Small it is.
- Both missed the same two orders, each time losing the first word ("slip and counter", "slow down and breathe"). The test recorder may have clipped the start of those. To be re-checked in step 1.
- The graphics card numbers came from a different engine (faster-whisper on NVIDIA's libraries) than the one that goes into Unity (whisper.cpp). Expect the same range, not the same figures.
- A setting that shortens the model's listening window made Small unstable on the processor (repeated phrases, 15 s stalls). Not to be used without testing.

## How it works

1. **Hold V (or the TALK button): the game records** from the chosen microphone, through Unity's own microphone support, into memory. Recording starts a moment before the key by keeping a short rolling buffer, so the first word isn't lost.
2. **Release: the clip goes to the model** on a background thread. The game doesn't pause.
3. **The words come back** and go down the path that exists today: keyword reading at once, then the AI's reading from the server. Nothing after "the words" changes.
4. **One microphone stream.** Listen-in for watchers takes its audio from the same recording, which removes today's untested worry about dictation and the listen-in microphone both opening the device.

The model is given a hint list of the game's words (punch names, guards, "tie him up", fighter names), which is how the test was run.

## Pieces

- **The engine:** whisper.cpp, open source (MIT licence), built as a Windows library the game loads. There is a community Unity wrapper for it (whisper.unity). To check in step 1: that it builds for Unity 6 and has a graphics-card build.
- **The graphics card build:** Vulkan is the first choice, since one build covers NVIDIA and AMD cards and ships no vendor libraries. The CUDA route (NVIDIA only, about 1 GB of extra libraries) is the fallback if Vulkan is slow. Only NVIDIA was measured.
- **The model file:** `ggml-small.en.bin`, 488 MB, English only, MIT licence. See your call 2 for how it reaches players.
- **Arena and SALVO:** the arena's voice orders use the same dictation code and would move over too. SALVO is typed.

## Your calls

**1. PCs without a fast graphics card.** Small takes 2 to 4 seconds there, which is too slow mid-fight.
- **A. Fall back to Windows dictation** on those PCs (what everyone has today). The game times one test clip at start-up and picks. Recommended.
- **B. A smaller model** (Base, about 140 MB) on those PCs. Faster, less accurate, and not measured yet.
- **C. Local speech only.** Slow PCs just get slow orders.

**2. How the model reaches players.** The friend build is 41 MB today, and every update downloads the whole zip.
- **A. Downloaded once, on first use,** from your server, checked against its SHA-256, kept outside the game folder so updates stay 41 MB. Recommended.
- **B. Inside the zip.** Simple, but every update becomes about 530 MB.

**3. The microphone row in OPTIONS.** It switches Windows' default today.
- **A. It becomes the game's own choice** and stops touching Windows. Recommended, since that was the point.
- **B. Keep switching Windows' default too,** so other apps follow.

The SPEAKERS row has to keep switching Windows' default either way: Unity can't send sound to a chosen device.

**4. Who gets it first.** Behind a setting that's off by default until you've played with it, or on for everyone once it works on your PC.

## Build order

1. **Prove it in Unity.** The engine and Small model loaded in the editor, the 15 test clips run through it on the graphics card, timings and accuracy compared with the table above. Re-record the two missed orders with a proper lead-in. Stop here if the numbers are bad.
2. **Recording.** The game's own microphone capture with the rolling buffer, the microphone picker (call 3), and listen-in moved onto the same stream.
3. **Voice orders through it.** Punch! first, then the arena. The speed test at start-up and the fallback (call 1).
4. **Getting the model to players** (call 2), with a progress bar and a clear message if the download fails.
5. **The friend build.** The engine's library in the build; the README's "what's in this folder" section updated with the engine, the model, their licences and why they're there (the line saying no speech model ships comes out).
6. **Checks.** The 15 clips kept as a test set (`SimRunner` can't run Unity code, so this is an in-editor check), plus the existing voice checks.

## Risks

- **The Unity engine build is unproven.** Step 1 exists to find out before anything else is built on it.
- **AMD and Intel graphics are unmeasured.** Friends on those may land on the fallback.
- **Memory.** Small needs roughly 1 GB of graphics memory while loaded. On a 4 GB card that's shared with the game. The game itself is light, so this should fit, but it's untested.
- **English only.** The `.en` model doesn't understand other languages. The multilingual Small is the same size and slightly less accurate in English.
- **The web build can't use this.** A browser on an Xbox won't run the model at a usable speed, so the web copy still needs its own answer for orders (see WEB_BUILD_DESIGN.md, call 2).
- **Swearing and shouting.** The test clips were plain orders. The AI reading already ignores rough language; whether the model transcribes shouted, sweary orders as well as calm ones is untested.

## Where the test files are

Kept in the scratch folder for step 1 (a reboot may clear it; the model can be downloaded again): the Small model, the 15 recordings, the phrase list and the two timing scripts, at `C:\Users\ishma\AppData\Local\Temp\claude\s\281249480830\scratchpad\speech`.
