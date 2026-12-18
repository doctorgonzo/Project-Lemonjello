using System;
using System.Collections.Generic;
using Coachbots.Api;
using Coachbots.Audio;
using Coachbots.Sim;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Coachbots.Viewer
{
    /// <summary>
    /// Sound effects: the menus' subtle blips (focus, confirm, back, typing, a soft "no" for errors), and the match's
    /// quiet digital effects, softer for what happens further from the robot you coach. Volume: OPTIONS, SOUND.
    /// </summary>
    public sealed partial class ArenaViewer
    {
        private int _hoverKey;
        private Vector2 _lastMouse;

        private void Sfx(SfxId id, float gain = 1f, float pan = 0f) => _music?.PlaySfx(id, gain, pan);

        /// <summary>The clickable rects of whatever screen is up (each screen keeps its own list).</summary>
        private List<(Rect rect, Action action)> ActiveHits() =>
            _menuOpen || _optionsOpen || _serverEditOpen ? _netHits
            : _tutOn ? (TutorialFullScreen ? _netHits : _barHits)
            : _coachOpen || (_diffOpen && _screen == NetScreen.Room) ? _coachHits
            : _screen == NetScreen.Room && Online && !_roomScreenOverMatch ? _barHits
            : _screen != NetScreen.None ? _netHits
            : _inSetup ? (_libraryOpen ? _netHits : _hits) : _barHits;

        /// <summary>Every frame, before the screens handle input: blips for hovering, clicking and the menu keys.</summary>
        private void UpdateUiSounds()
        {
            if (_music == null) return;
            _music.SoundVolume = _soundVolume;
            bool inMatch = MatchPlayingNow();

            Mouse m = Mouse.current;
            if (m != null)
            {
                Vector2 screen = m.position.ReadValue();
                Vector2 at = _cam.ScreenToWorldPoint(screen);
                int hover = 0;
                foreach ((Rect rect, Action _) in ActiveHits())
                    if (rect.Contains(at)) { hover = rect.GetHashCode() | 1; break; }
                if (hover != _hoverKey)
                {
                    // A tick when the pointer moves onto a new button (not when a button appears under a still pointer).
                    if (hover != 0 && (screen - _lastMouse).sqrMagnitude > 0.5f) Sfx(SfxId.Focus);
                    _hoverKey = hover;
                }
                if (m.leftButton.wasPressedThisFrame && hover != 0) Sfx(SfxId.Confirm);
                _lastMouse = screen;
            }

            Keyboard k = Keyboard.current;
            if (k == null) return;
            if (k.escapeKey.wasPressedThisFrame && !inMatch) Sfx(SfxId.Back);
            // Arrow-key menus: the title, OPTIONS and the match setup.
            bool keyMenu = _optionsOpen ? !_musicTestOpen : _menuOpen || (_screen == NetScreen.Title && !_serverEditOpen) || (_screen == NetScreen.None && _inSetup && !_coachOpen);
            if (!keyMenu) return;
            if (k.upArrowKey.wasPressedThisFrame || k.downArrowKey.wasPressedThisFrame || k.tabKey.wasPressedThisFrame
                || k.leftArrowKey.wasPressedThisFrame || k.rightArrowKey.wasPressedThisFrame) Sfx(SfxId.Focus);
            if (k.enterKey.wasPressedThisFrame || k.numpadEnterKey.wasPressedThisFrame) Sfx(SfxId.Confirm);
        }

        /// <summary>A keystroke went into a text box.</summary>
        private void TypeSound(char ch)
        {
            if (ch == '\b' || !char.IsControl(ch)) Sfx(SfxId.Type);
        }

        // ============================================================ the match

        /// <summary>One match event's sound, if it has one, softer and panned by where it happened.</summary>
        private void MatchSound(SimEvent e)
        {
            if (_music == null || !MatchPlayingNow()) return;
            SfxId id;
            switch (e.Type)
            {
                case SimEventType.Fired: id = e.Weapon == WeaponType.MainGun ? SfxId.MainGun : SfxId.MachineGun; break;
                case SimEventType.Hit: id = e.Weapon == WeaponType.Ram ? SfxId.Bump : e.Weapon == WeaponType.Mine ? SfxId.MineBlast : SfxId.Hit; break;
                case SimEventType.Ricochet: id = SfxId.Ricochet; break;
                case SimEventType.PartDestroyed: id = SfxId.PartBroken; break;
                case SimEventType.RobotOut: id = SfxId.RobotOut; break;
                case SimEventType.Bump: id = SfxId.Bump; break;
                case SimEventType.CoverHit: id = SfxId.CoverHit; break;
                case SimEventType.CoverDestroyed: id = SfxId.CoverBroken; break;
                case SimEventType.MineDropped: id = SfxId.MineDropped; break;
                case SimEventType.MineTriggered: id = SfxId.MineBlast; break;
                case SimEventType.AbilityUsed: id = SfxId.Ability; break;
                case SimEventType.DroneCalled: id = SfxId.DroneCalled; break;
                case SimEventType.DroneFired: id = SfxId.DroneFired; break;
                case SimEventType.DroneDestroyed: id = SfxId.DroneDown; break;
                case SimEventType.EnergyModeChanged: id = SfxId.EnergyMode; break;
                case SimEventType.PickupCollected: id = SfxId.Pickup; break;
                case SimEventType.RepairStarted: id = SfxId.Repair; break;
                case SimEventType.ZoneAppeared: id = SfxId.ZoneAppeared; break;
                case SimEventType.ZoneMoved: id = SfxId.ZoneMoved; break;
                case SimEventType.SittingDuck: id = SfxId.SittingDuck; break;
                default: return;
            }

            // Where it happened: a robot's own event at the robot, others at their position (the zone everywhere).
            Vector2 where = V(e.Position);
            bool positional = e.Type != SimEventType.ZoneAppeared && e.Type != SimEventType.ZoneMoved;
            if ((e.Type == SimEventType.Fired || e.Type == SimEventType.AbilityUsed || e.Type == SimEventType.EnergyModeChanged || e.Type == SimEventType.RepairStarted)
                && e.Robot >= 0 && e.Robot < _match.Robots.Count) where = V(_match.Robots[e.Robot].Position);
            if (where == Vector2.zero) positional = false;

            float gain = 1f, pan = 0f;
            int me = ViewerRobot;
            if (positional)
            {
                pan = Mathf.Clamp((where.x / _cfg.ArenaWidth) * 2f - 1f, -1f, 1f) * 0.6f;
                if (me >= 0 && me < _match.Robots.Count)
                {
                    float d = Vector2.Distance(where, V(_match.Robots[me].Position));
                    gain = Mathf.Lerp(1f, 0.35f, Mathf.Clamp01(d / 1200f));
                }
                else gain = 0.8f;
            }
            // Your own robot's switches and abilities are yours alone: full level.
            if ((e.Type == SimEventType.EnergyModeChanged || e.Type == SimEventType.AbilityUsed) && e.Robot == me) gain = 1f;
            Sfx(id, gain, pan);
        }
    }
}
