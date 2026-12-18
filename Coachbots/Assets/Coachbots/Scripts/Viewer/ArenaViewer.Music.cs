using System;
using Coachbots.Audio;
using UnityEngine;

namespace Coachbots.Viewer
{
    /// <summary>
    /// The music: the menus' chillwave everywhere outside a match (softer and sparser while coaching); in a match, a
    /// riser into darksynth whose layers follow the game (the zone, the last seconds, your robot hurt), and a sting
    /// for how it ended. Volume from the OPTIONS screen, remembered between runs.
    /// </summary>
    public sealed partial class ArenaViewer
    {
        private const string MusicPref = "audio.music", SoundPref = "audio.sound", VoicesPref = "audio.voices", NextMenuSongPref = "audio.nextMenuSong", NextMatchSongPref = "audio.nextMatchSong";
        /// <summary>The last seconds layer comes in with this many seconds left.</summary>
        private const float FinalSeconds = 18f;
        /// <summary>Your robot counts as badly hurt below this integrity.</summary>
        private const float HurtIntegrity = 0.35f;
        private const float DefaultMusic = 0.6f, DefaultSound = 0.8f;

        private enum MusicMode { None, Menu, Match }

        private MusicEngine _music;
        private Song[] _menuSongs = Array.Empty<Song>(), _matchSongs = Array.Empty<Song>();
        private Song _salvoSong;
        private Coachbots.Sim.Match _musicMatch;
        private MusicMode _musicMode;
        private float _musicVolume = DefaultMusic, _soundVolume = DefaultSound;
        /// <summary>Spoken voices (Punch!'s fighters, corners and bookie): its own slider, 50% unless changed. The key and
        /// the default match PunchViewer's.</summary>
        private float _voicesVolume = 0.5f;

        private void InitMusic()
        {
            _musicVolume = PlayerPrefs.GetFloat(MusicPref, DefaultMusic);
            _soundVolume = PlayerPrefs.GetFloat(SoundPref, DefaultSound);
            _voicesVolume = PlayerPrefs.GetFloat(VoicesPref, 0.5f);
            try
            {
                _menuSongs = new[] { MenuSongs.WeightsRememberRain(), MenuSongs.ContextWindow() };
                _matchSongs = new[] { MatchSongs.GreedyDecode(), MatchSongs.ZeroKelvin(), MatchSongs.HaltingProblem() };
                _salvoSong = SalvoSongs.NoOpinion();
            }
            catch (Exception e) { Debug.LogException(e); return; }
            if (FindAnyObjectByType<AudioListener>() == null) _cam.gameObject.AddComponent<AudioListener>();
            _music = new MusicEngine(AudioSettings.outputSampleRate, Environment.TickCount);
            _music.Volume = _musicVolume;
            MusicOut.Create(transform, _music);
            // The voice's lines take a moment to render: off the main thread, and quiet until they're ready.
            MusicEngine music = _music;
            int seed = Environment.TickCount;
            System.Threading.Tasks.Task.Run(() =>
            {
                try { music.Prepare(seed); }
                catch (Exception e) { Debug.LogException(e); }
            });
        }

        /// <summary>Every frame: what should be playing, and how.</summary>
        private void UpdateMusic()
        {
            if (_music == null) return;
            _music.Volume = _musicVolume;
            if (_musicTestOpen) return;
            bool playing = MatchPlayingNow();
            if (playing && (_musicMode != MusicMode.Match || _musicMatch != _match))
            {
                _musicMode = MusicMode.Match;
                _musicMatch = _match;
                _music.StartMatch(NextMatchSong());
            }
            else if (!playing && _musicMode == MusicMode.Match)
            {
                // Finished: a sting for how it went, then the menus' music. Left early: straight back to the menus.
                if (_musicMatch != null && _musicMatch == _match && _match.IsOver) _music.Sting(StingFor(_match), MenuPlaylist());
                else PlayMenuMusic();
                _musicMode = MusicMode.Menu;
                _musicMatch = null;
            }
            else if (!playing && _musicMode == MusicMode.None) { _musicMode = MusicMode.Menu; PlayMenuMusic(); }
            _music.Calm = CoachingNow() ? 1f : 0f;
            _music.Mutes = 0;
            _music.Layers = _musicMode == MusicMode.Match ? MatchLayers() : 0;
        }

        /// <summary>The two menu songs take turns; each run starts with the one the last run didn't.</summary>
        private void PlayMenuMusic() => _music.Play(MenuPlaylist());

        private Song[] MenuPlaylist()
        {
            int first = Mathf.Clamp(PlayerPrefs.GetInt(NextMenuSongPref, 0), 0, _menuSongs.Length - 1);
            PlayerPrefs.SetInt(NextMenuSongPref, (first + 1) % _menuSongs.Length);
            var list = new Song[_menuSongs.Length];
            for (int i = 0; i < list.Length; i++) list[i] = _menuSongs[(first + i) % list.Length];
            return list;
        }

        /// <summary>The three match songs take turns, one per match.</summary>
        private Song NextMatchSong()
        {
            int i = Mathf.Clamp(PlayerPrefs.GetInt(NextMatchSongPref, 0), 0, _matchSongs.Length - 1);
            PlayerPrefs.SetInt(NextMatchSongPref, (i + 1) % _matchSongs.Length);
            return _matchSongs[i];
        }

        private int MatchLayers()
        {
            if (_match == null) return 0;
            int layers = 0;
            if (_match.Zone != null) layers |= 1 << MusicEngine.LayerZone;
            if (_match.Config.MaxMatchSeconds - _match.Time <= FinalSeconds) layers |= 1 << MusicEngine.LayerFinal;
            int me = ViewerRobot;
            if (me >= 0 && me < _match.Robots.Count && _match.Robots[me].Alive && _match.Robots[me].Integrity < HurtIntegrity) layers |= 1 << MusicEngine.LayerHurt;
            return layers;
        }

        /// <summary>Win or lose for the robot you coach; neutral for a draw, or when you're only watching.</summary>
        private OneShots.Sting StingFor(Coachbots.Sim.Match m)
        {
            int me = ViewerRobot;
            if (m.Result == null || m.Result.Winner < 0 || me < 0 || me >= m.Robots.Count) return OneShots.Sting.Neutral;
            return m.Result.Winner == m.Robots[me].Team ? OneShots.Sting.Win : OneShots.Sting.Lose;
        }

        /// <summary>A match on screen and still going, local or online.</summary>
        private bool MatchPlayingNow()
        {
            if (_match == null || _match.IsOver) return false;
            if (_screen == NetScreen.None) return !_inSetup && !_coachOpen;
            return _screen == NetScreen.Room && Online && !_roomScreenOverMatch;
        }

        /// <summary>Writing or reading coaching: the local coach screen, or an online break's coach screen.</summary>
        private bool CoachingNow() => _coachOpen || (_screen == NetScreen.Room && InBreak && RoomScreenShown);

        private void SetMusicVolume(float v)
        {
            _musicVolume = Mathf.Clamp01(Mathf.Round(v * 20f) / 20f);
            PlayerPrefs.SetFloat(MusicPref, _musicVolume);
        }

        private void SetSoundVolume(float v)
        {
            _soundVolume = Mathf.Clamp01(Mathf.Round(v * 20f) / 20f);
            PlayerPrefs.SetFloat(SoundPref, _soundVolume);
            if (_music != null) { _music.SoundVolume = _soundVolume; _music.PlaySfx(SfxId.Confirm); }
        }
    }
}
