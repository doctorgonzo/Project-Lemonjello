using System;
using Coachbots.Audio;
using Coachbots.Punch;
using Coachbots.Viewer;
using UnityEngine;

namespace Coachbots.PunchViewer
{
    /// <summary>
    /// The fight's music, which follows one fighter's fortunes (designer 2026-12-18: "the music would ebb and fade and
    /// swell along with your own boxer's performance"). It is made on this PC from what this player sees, so in an
    /// online fight each coach hears their own fighter's version, and a watcher hears the fighter they bet on.
    ///
    /// What moves: the tempo (faster with the action and when he's on top, slower when he's losing or spent, slowest
    /// while he's on the canvas), the layers (the brass fanfare when he's well ahead, more drums when he's pressing,
    /// the last-seconds lift, a heartbeat when he's hurt), a brass hit with every haymaker that lands, the whole mix
    /// going drunk and underwater while he's stunned, instruments dropping out when it's going badly, and a calmer
    /// mix on the stool. The crowd ducks under the swells (<see cref="CrowdDuck"/>).
    /// </summary>
    public sealed partial class PunchViewer
    {
        private MusicEngine _music;
        private Song[] _fightSongs = Array.Empty<Song>();
        private const string NextFightSongPref = "audio.nextPunchSong";
        private PunchMatch _musicMatch;
        private bool _musicEnded, _glory;
        private int _musicLandedMine, _musicLandedTheirs, _musicEventsSeen;
        private float _musicMomentum, _musicActivity, _musicFortune, _musicSwell;

        /// <summary>What the crowd's volume is multiplied by: it gives way when the music swells.</summary>
        private float CrowdDuck => 1f - 0.45f * _musicSwell;

        private void SetUpMusic()
        {
            try { _fightSongs = PunchSongs.All(); }
            catch (Exception e) { Debug.LogException(e); return; }
            _music = new MusicEngine(AudioSettings.outputSampleRate, Environment.TickCount);
            _music.Volume = 0f;
            _music.Mutes = MusicEngine.VoiceBit; // the menu songs' spoken lines don't belong ringside
            MusicOut.Create(transform, _music);
            // The win and lose stings take a moment to render: off the main thread.
            MusicEngine music = _music;
            int seed = Environment.TickCount;
            System.Threading.Tasks.Task.Run(() => { try { music.Prepare(seed); } catch (Exception e) { Debug.LogException(e); } });
        }

        /// <summary>Whose fight the music tells: the coach's own fighter, or the one a watcher has money on (-1: nobody's).</summary>
        private int MusicFighter()
        {
            if (!_spectating && !(Online && _watching)) return _me;
            IPunchBetDesk desk = Desk;
            if (desk != null)
                for (int i = desk.Bets.Count - 1; i >= 0; i--)
                    if (desk.Bets[i].Market == BetMarket.Winner && desk.Bets[i].Option >= 0 && desk.Bets[i].Option < 2) return desk.Bets[i].Option;
            return -1;
        }

        private void UpdateMusic()
        {
            if (_music == null) return;
            float dt = Time.unscaledDeltaTime;
            bool inFight = _screen == Screen.Fight && _match != null;
            if (!inFight)
            {
                if (_musicMatch != null) { _music.Stop(); _musicMatch = null; }
                _musicSwell = Mathf.MoveTowards(_musicSwell, 0f, dt);
                return;
            }
            float volume = PlayerPrefs.GetFloat("audio.music", 0.6f);
            if (_musicMatch != _match)
            {
                // A new fight: the song from the top, everything level.
                _musicMatch = _match; _musicEnded = false; _glory = false;
                _musicMomentum = 0f; _musicActivity = 0f; _musicFortune = 0f;
                _musicLandedMine = 0; _musicLandedTheirs = 0;
                _musicEventsSeen = _match.Events.Count;
                _music.Tempo = 1f; _music.Layers = 0; _music.Calm = 0f; _music.Daze = 0f; _music.Mutes = MusicEngine.VoiceBit;
                // The next song in turn, remembered between sessions, so no two fights in a row share one.
                int next = PlayerPrefs.GetInt(NextFightSongPref, 0);
                PlayerPrefs.SetInt(NextFightSongPref, next + 1);
                _music.Play(_fightSongs[(next % _fightSongs.Length + _fightSongs.Length) % _fightSongs.Length]);
            }
            int who = MusicFighter();
            // A haymaker lands (either man's): the band hits with it, on the next sixteenth.
            if (_musicEventsSeen > _match.Events.Count) _musicEventsSeen = _match.Events.Count;
            for (; _musicEventsSeen < _match.Events.Count; _musicEventsSeen++)
                if (_match.Events[_musicEventsSeen].Type == PunchEventType.HaymakerLanded) _music.Hit();
            if (_match.IsOver)
            {
                if (!_musicEnded)
                {
                    _musicEnded = true;
                    _music.Daze = 0f;
                    int winner = _match.Result != null ? _match.Result.Winner : -1;
                    _music.Sting(who < 0 || winner < 0 ? OneShots.Sting.Neutral : winner == who ? OneShots.Sting.Win : OneShots.Sting.Lose);
                }
                _music.Volume = volume;
                _musicSwell = Mathf.MoveTowards(_musicSwell, 0f, dt);
                return;
            }

            PunchFighter a = _match.Fighters[who < 0 ? 0 : who], b = _match.Fighters[who < 0 ? 1 : 1 - who];
            // What just happened: punches landed each way since last frame.
            int mine = a.Stats.Landed, theirs = b.Stats.Landed;
            int dMine = Mathf.Max(0, mine - _musicLandedMine), dTheirs = Mathf.Max(0, theirs - _musicLandedTheirs);
            _musicLandedMine = mine; _musicLandedTheirs = theirs;
            _musicMomentum = Mathf.Clamp(_musicMomentum * Mathf.Exp(-dt / 4f) + (dMine - dTheirs) * 0.22f, -1f, 1f);
            _musicActivity = Mathf.Clamp01(_musicActivity * Mathf.Exp(-dt / 3f) + (dMine + dTheirs) * 0.16f);

            float max = _match.Config.MaxHealth;
            float edge = (a.Health - b.Health) / max;
            float fortune = who < 0 ? 0f : Mathf.Clamp(edge * 1.1f + _musicMomentum * 0.6f, -1f, 1f);
            _musicFortune = Mathf.MoveTowards(_musicFortune, fortune, dt * 0.5f);
            bool fighting = _match.Phase == PunchPhase.Fighting && _introLeft <= 0f;
            bool down = a.Down, spent = a.Stamina < 25f;
            bool hurt = who >= 0 && (down || a.Stunned || a.Health < 0.35f * max);

            // Tempo: the action sets the pace, his fortunes lean on it.
            float tempo = 0.92f + 0.22f * _musicActivity + 0.10f * Mathf.Max(0f, _musicFortune) - 0.14f * Mathf.Max(0f, -_musicFortune) - (spent ? 0.05f : 0f);
            if (down && who >= 0) tempo = 0.72f;
            if (!fighting) tempo = 0.86f;
            // Stunned (designer 2026-12-18): drunken, underwater and slowed right down.
            bool dazed = who >= 0 && fighting && a.Stunned && !down;
            if (dazed) tempo = 0.62f;
            _music.Daze = dazed ? 1f : 0f;
            _music.Tempo = Mathf.Clamp(tempo, 0.6f, 1.3f);

            // Layers, with a little stickiness so the fanfare doesn't flicker.
            if (_musicFortune > 0.35f) _glory = true; else if (_musicFortune < 0.15f) _glory = false;
            bool pressing = fighting && (_musicMomentum > 0.25f || _musicActivity > 0.6f);
            float secondsLeft = _match.Config.RoundSeconds - _match.RoundTick / (float)_match.Config.TickRate;
            int layers = 0;
            if (fighting && _glory && !hurt) layers |= 1 << MusicEngine.LayerGlory;
            if (pressing && !down) layers |= 1 << MusicEngine.LayerZone;
            if (fighting && secondsLeft <= 10f) layers |= 1 << MusicEngine.LayerFinal;
            if (hurt) layers |= 1 << MusicEngine.LayerHurt;
            _music.Layers = layers;

            // Going badly: the bright instruments drop out. On the canvas: pad, kick and heartbeat only.
            int mutes = MusicEngine.VoiceBit;
            if (who >= 0 && _musicFortune < -0.45f) mutes |= 1 << (int)Bus.Arp | 1 << (int)Bus.Lead;
            if (who >= 0 && down) mutes |= 1 << (int)Bus.Arp | 1 << (int)Bus.Lead | 1 << (int)Bus.Bell | 1 << (int)Bus.Hats | 1 << (int)Bus.Snare | 1 << (int)Bus.Bass;
            _music.Mutes = mutes;

            _music.Calm = fighting ? 0f : 1f; // the stool: room to talk
            _music.Volume = volume * (_paused ? 0.4f : fighting ? 1f : 0.6f);

            float swell = !fighting ? 0f : (layers & (1 << MusicEngine.LayerGlory)) != 0 ? 1f : pressing ? 0.5f : 0f;
            _musicSwell = Mathf.MoveTowards(_musicSwell, swell, dt * 0.7f);
        }
    }
}
