==============================================================
  COACHBOTS  -  READ ME FIRST
==============================================================

HOW TO START
  1. Extract (unzip) this whole zip somewhere, like your Desktop.
     Don't run it from inside the zip.
  2. Open the "Coachbots" folder.
  3. Double-click Coachbots.exe.

  Windows may say "Windows protected your PC" because the game
  isn't signed. Click "More info", then "Run anyway".

  Nothing else to install: no Unity, no .NET, no accounts to make.


PLAYING ONLINE
  Choose ONLINE and sign in with Google or Discord (it opens
  your web browser). The game already knows the server:

      {SERVER}

  If the server ever moves, change it with the server button
  (top right) on the online screens.


THE THREE GAMES
  ARENA  - robot tanks fight on their own. You coach them: write
           or rewrite their code in plain words, and give live
           orders mid-match. LOCAL is against the computer,
           ONLINE is against people.

           The menus are mostly pictures. Rest the mouse on one,
           or move to it with the arrow keys, to see what it is.

           T        type an order        V      hold to talk
           C        coach a robot        G      ghost on / off
           Space    pause                . key  one step
           Left / Right   speed
           R twice  restart              N twice  next seed
           Esc      menu (options, leave)

           Your last setup is remembered. The shelf button at the
           top right of the setup screen is your saved robots,
           where you can rename or delete them. Deleted ones move
           to a "Deleted bots" folder beside your saves, in case
           you want one back.

  SALVO  - artillery over the hills (SALVO on the title).
           Every cannon fires at once, and you don't aim: you TALK
           to your gunner. Type things like "a bit more power" or
           "lob it higher" and press Enter, or hold TAB (or the
           TALK button) and say it. Orders add up, so keep going
           until you like the aim. The volley fires when everyone
           has given an order, or when the 15-second clock runs
           out. Whatever you've typed by then is sent anyway.
           A repair kit, digout or dirt wall needs no words: pick
           it and it's used instead of a shot.
           Buried? Each shot you fire digs some of the dirt away.

           F1-F8  pick a weapon or item
           TAB    hold to talk
           F9     camera follows the shells / shows the whole map
           F10    sound on / off
           Esc    menu (how to play, options, leave)

           The computer gunners come in easy, normal and hard.
           OPTIONS has the volumes, microphone and window size.

           Online, your gunner is a real AI. Playing alone on your
           own computer, a simple stand-in gunner understands
           basic orders.


  PUNCH! - boxing (PUNCH! on the title). You're the corner, and
           your voice is the controller: hold V (or hold the TALK
           button) and shout an order like "work the body" or
           "tie him up". Between rounds, talk to your fighter on
           the stool. You can also watch fights and bet on them
           with play chips. The chips are not money and can't be
           bought or cashed out.

           Voice orders use Windows' own speech recognition. If
           the game says it's off, click TURN ON VOICE, which
           opens the setting in Windows (Settings > Privacy &
           security > Speech > Online speech recognition).
           With that on, Windows sends what you say
           to Microsoft to turn it into text.

           Online, watchers of your fight can hear your voice
           while you hold the talk button. You can turn that off
           in the game's settings.


MICROPHONE AND SPEAKERS
  The game listens and plays through Windows' default devices.
  OPTIONS has a microphone row and a headphones row to switch
  them. That changes the default for your whole PC, not only for
  this game, so those rows carry a warning sign.

  With the game's own listening turned on (the ear row in
  OPTIONS), the microphone row picks a microphone for the game
  alone and leaves Windows as it is.

VOLUME
  OPTIONS on the title has three sliders: music (a note), sound (a
  speaker) and voices (a speech bubble). Voices is the talking in Punch! (your fighter, the corners and
  the bookie) and starts at half. The sound slider does not
  change it.

WINDOW AND SCREEN SIZE
  The game opens in a 1600 x 900 window, or the biggest size that
  fits if your screen is smaller. OPTIONS on the title has two
  rows for it: the screen row switches between a window and
  fullscreen, and the arrows row under it picks the size. Fullscreen draws the game at that size
  and stretches it to fill the screen. Your choice is remembered.

UPDATES
  When there's a new version, the title screen shows
  NEW VERSION - UPDATE. Click it (or press U): the game downloads
  it, closes, and starts again updated. Your bots and sign-in stay.


WHAT'S IN THIS FOLDER
  Everything here is needed to run the game. Nothing is installed
  anywhere else on your PC.

  Coachbots.exe            the game
  Coachbots_Data           the game's code, screens and sounds
  UnityPlayer.dll,         the Unity engine (Unity Technologies)
  MonoBleedingEdge,        and the parts it needs to run the game
  D3D12, dstorage*.dll,    and draw it
  concrt140.dll
  UnityCrashHandler64.exe  Unity's crash reporter: it writes a
                           crash log to your PC if the game dies

  Inside the game:
  - The text is the Chakra Petch font, used under the SIL Open
    Font License.
  - All voices, music and sound effects are made by the game's
    own code as it runs. There are no recordings.
  - A speech engine: whisper.cpp, through the whisper.unity
    package (both open source, MIT licence). These are the
    libwhisper.dll and ggml*.dll files under Coachbots_Data. It
    is there so the game can do its own listening for voice
    orders, from the microphone you pick, without sending your
    voice anywhere. It does nothing unless you turn it on.
  - The engine's speech model does NOT ship with the game. If
    you choose the game's own listening on the ear row in
    OPTIONS, the game downloads it once: ggml-small.en.bin, 488 MB, OpenAI's
    Whisper "small" English model (MIT licence), from
    huggingface.co. It is checked against a known fingerprint
    and kept with your saves, not in this folder. It wants a
    graphics card to be quick.
  - With that off (the default), speech is turned into text by
    Windows. Either way, the AI that reads your orders runs on
    the game server.

  What the game saves on your PC: your settings, sign-in, play
  chips and bots, under your Windows user account. Updates replace
  only this folder.

IF SOMETHING'S WRONG
  "Can't reach the server": the server may be off. Try again
  later, or ask whoever sent you this.

  The game is a newer or older version than the server: update it
  from the title screen, or ask for the latest zip.
