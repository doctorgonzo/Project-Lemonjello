using System;
using Coachbots.Audio;
using Coachbots.Net;
using Coachbots.Viewer;
using UnityEngine;

namespace Coachbots.SalvoViewer
{
    /// <summary>
    /// SALVO's sound, from the same synth as the arena: the chillwave in the menus, its own tense groove in play (a riser
    /// in, quieter while you talk to your gunner, more when shells fly, more again in the shot clock's last seconds, a
    /// heartbeat when your cannon is nearly gone), a sting at the end, and its effects. Volumes are the arena's OPTIONS
    /// settings; F10 mutes, remembered between runs.
    /// </summary>
    public sealed partial class SalvoViewer
    {
        private const string MutePref = "salvo.mute";
        // The arena's OPTIONS settings (ArenaViewer.Music).
        private const string MusicPref = "audio.music", SoundPref = "audio.sound";
        private const float FinalSeconds = 5f, HurtHealth = 0.35f;

        private enum Sfx { Launch, BlastSmall, BlastBig, BlastHuge, Thud, Pop, Tick, Buzzer, Blip, Click, Cash }

        private static readonly SfxId[] SfxMap =
            { SfxId.Launch, SfxId.BlastSmall, SfxId.BlastBig, SfxId.BlastHuge, SfxId.Thud, SfxId.Split, SfxId.ClockTick, SfxId.Buzzer, SfxId.Radio, SfxId.Confirm, SfxId.Cash };

        private MusicEngine _music;
        private Song[] _menuSongs = Array.Empty<Song>();
        private Song _salvoSong;
        private bool _muted;
        private float _musicVolume = 0.6f, _soundVolume = 0.8f;
        private enum Tune { None, Menu, Play }
        private Tune _tune;
        private SalvoGame _tuneGame;

        // What the sound has already reacted to.
        private SalvoGame _soundGame;
        private SalvoRoomPhase _soundPhase;
        private int _soundTick = -1, _soundReplies, _soundMoney = -1;

        private void InitSound()
        {
            if (FindAnyObjectByType<AudioListener>() == null) _cam.gameObject.AddComponent<AudioListener>();
            _muted = PlayerPrefs.GetInt(MutePref, 0) == 1;
            _musicVolume = PlayerPrefs.GetFloat(MusicPref, 0.6f);
            _soundVolume = PlayerPrefs.GetFloat(SoundPref, 0.8f);
            try
            {
                _menuSongs = new[] { MenuSongs.WeightsRememberRain(), MenuSongs.ContextWindow() };
                _salvoSong = SalvoSongs.NoOpinion();
            }
            catch (Exception e) { Debug.LogException(e); return; }
            _music = new MusicEngine(AudioSettings.outputSampleRate, Environment.TickCount);
            ApplyVolumes();
            MusicOut.Create(transform, _music);
            MusicEngine music = _music;
            int seed = Environment.TickCount;
            System.Threading.Tasks.Task.Run(() =>
            {
                try { music.Prepare(seed); }
                catch (Exception e) { Debug.LogException(e); }
            });
        }

        private void ApplyVolumes()
        {
            if (_music == null) return;
            _music.Volume = _muted ? 0f : _musicVolume;
            _music.SoundVolume = _muted ? 0f : _soundVolume;
        }

        private void ToggleMute()
        {
            _muted = !_muted;
            PlayerPrefs.SetInt(MutePref, _muted ? 1 : 0);
            ApplyVolumes();
            Hint(_muted ? "SOUND OFF (F10)" : "SOUND ON (F10)");
        }

        private void Play(Sfx s, float volume = 1f) => _music?.PlaySfx(SfxMap[(int)s], volume);

        /// <summary>A blast's sound, by its radius (basic and bomblets small, heavy big, nuke huge).</summary>
        private void PlayBlast(float radius)
        {
            if (radius < 50f) Play(Sfx.BlastSmall, 0.8f);
            else if (radius < 120f) Play(Sfx.BlastBig, 0.9f);
            else Play(Sfx.BlastHuge);
        }

        /// <summary>The sounds that come from the game's state rather than its events: clock, radio, shop, the music.</summary>
        private void UpdateSound()
        {
            UpdateTune();
            if (_game != _soundGame)
            {
                _soundGame = _game;
                _soundPhase = _game?.State.Phase ?? SalvoRoomPhase.Waiting;
                _soundTick = -1; _soundReplies = _game?.RadioReplies ?? 0; _soundMoney = -1;
            }
            if (_game == null || _screen != Screen.Play) return;
            SalvoStateInfo s = _game.State;
            if (s.Phase == SalvoRoomPhase.Clock)
            {
                int left = Mathf.CeilToInt(ClockLeft);
                if (left != _soundTick && left >= 1 && left <= 3 && _soundPhase == SalvoRoomPhase.Clock) Play(Sfx.Tick, 0.9f);
                _soundTick = left;
            }
            if (s.Phase != _soundPhase)
            {
                if (_soundPhase == SalvoRoomPhase.Clock && (s.Phase == SalvoRoomPhase.Grace || s.Phase == SalvoRoomPhase.Flying)) Play(Sfx.Buzzer, 0.8f);
                _soundPhase = s.Phase;
            }
            if (_game.RadioReplies > _soundReplies) { Play(Sfx.Blip, 0.9f); _soundReplies = _game.RadioReplies; }
            int money = s.Me >= 0 && s.Me < s.Players.Length ? s.Players[s.Me].Money : -1;
            if (s.Phase == SalvoRoomPhase.Shop && _soundMoney >= 0 && money >= 0 && money < _soundMoney) Play(Sfx.Cash, 0.8f);
            _soundMoney = money;
        }

        /// <summary>What should be playing: the menu music, the groove (with its layers and calm), or a sting at the end.</summary>
        private void UpdateTune()
        {
            if (_music == null) return;
            bool inPlay = _screen == Screen.Play && _game != null && _game.State.Phase != SalvoRoomPhase.Waiting;
            bool over = inPlay && _game.State.Phase == SalvoRoomPhase.Over;

            if (inPlay && !over && (_tune != Tune.Play || _tuneGame != _game))
            {
                _tune = Tune.Play; _tuneGame = _game;
                _music.StartMatch(_salvoSong);
            }
            else if (over && _tune == Tune.Play)
            {
                _tune = Tune.Menu;
                _music.Sting(StingFor(_game.State), _menuSongs);
            }
            else if (!inPlay && _tune != Tune.Menu)
            {
                _tune = Tune.Menu;
                _music.Play(_menuSongs);
            }

            int layers = 0;
            bool calm = false;
            if (_tune == Tune.Play && _game != null)
            {
                SalvoStateInfo s = _game.State;
                if (s.Phase == SalvoRoomPhase.Flying) layers |= 1 << MusicEngine.LayerZone;
                if (s.Phase == SalvoRoomPhase.Clock && ClockLeft <= FinalSeconds) layers |= 1 << MusicEngine.LayerFinal;
                if (MyCannonHurt()) layers |= 1 << MusicEngine.LayerHurt;
                calm = s.Phase == SalvoRoomPhase.Clock && ClockLeft > FinalSeconds;
            }
            _music.Layers = layers;
            _music.Calm = calm ? 1f : 0f;
        }

        private bool MyCannonHurt()
        {
            int me = _game.Me;
            if (me < 0 || _game.Mirror == null || me >= _game.Mirror.Match.Cannons.Count) return false;
            var c = _game.Mirror.Match.Cannons[me];
            return c.Alive && c.MaxHealth > 0f && c.Health / c.MaxHealth < HurtHealth;
        }

        private static OneShots.Sting StingFor(SalvoStateInfo s)
        {
            if (s.Me < 0 || s.Me >= s.Players.Length || s.Winner < 0) return OneShots.Sting.Neutral;
            int mine = s.Players[s.Me].Team < 0 ? s.Me : s.Players[s.Me].Team;
            return s.Winner == mine ? OneShots.Sting.Win : OneShots.Sting.Lose;
        }
    }
}
