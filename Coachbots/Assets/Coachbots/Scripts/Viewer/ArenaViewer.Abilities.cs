using Coachbots.Api;
using Coachbots.Net;
using Coachbots.Sim;
using UnityEngine;

namespace Coachbots.Viewer
{
    /// <summary>
    /// Abilities (designer 2026-12-16): each coach picks one before the match (offline on the setup screen, online in
    /// the room next to the bot pick) and uses it once per match. Everyone sees the effects:
    /// Overdrive (speed streaks and a glow ring), Emergency repair (a flash on the repaired part), Smoke (a cloud
    /// around the robot, drawn dimmer inside). A feed line names the robot and the ability when it's used.
    /// </summary>
    public sealed partial class ArenaViewer
    {
        /// <summary>Offline picks per robot (only the human robot's is shown and used; computer robots get theirs from the CPU coach).</summary>
        private readonly AbilityType[] _abilitySel = { AbilityType.None, AbilityType.None, AbilityType.None, AbilityType.None };
        /// <summary>Online: your pick, as last sent / echoed by the server.</summary>
        private AbilityType _myAbility = AbilityType.None;

        private static readonly AbilityType[] AbilityChoices = { AbilityType.None, AbilityType.Overdrive, AbilityType.EmergencyRepair, AbilityType.Smoke };

        private static AbilityType CycleAbility(AbilityType a, int delta)
        {
            int i = System.Array.IndexOf(AbilityChoices, a);
            if (i < 0) i = 0;
            return AbilityChoices[Wrap(i + delta, AbilityChoices.Length)];
        }

        private static string AbilityName(AbilityType a)
        {
            switch (a)
            {
                case AbilityType.Overdrive: return "OVERDRIVE";
                case AbilityType.EmergencyRepair: return "REPAIR";
                case AbilityType.Smoke: return "SMOKE";
                default: return "NONE";
            }
        }

        private static string AbilityLongName(AbilityType a) => a == AbilityType.EmergencyRepair ? "EMERGENCY REPAIR" : AbilityName(a);

        private static string AbilityBlurb(AbilityType a)
        {
            switch (a)
            {
                case AbilityType.Overdrive: return "5 S OF +60% SPEED AND FIRE RATE";
                case AbilityType.EmergencyRepair: return "FULLY RESTORES THE MOST DAMAGED PART";
                case AbilityType.Smoke: return "6 S HIDDEN FROM ENEMY RADAR AND AIM";
                default: return "NO ABILITY THIS MATCH";
            }
        }

        // Colors (my call, flagged): overdrive spark yellow, repair energy green, smoke grey-blue.
        private static Color AbilityColor(AbilityType a) =>
            a == AbilityType.Overdrive ? NeonPalette.Spark : a == AbilityType.EmergencyRepair ? NeonPalette.Energy : a == AbilityType.Smoke ? NeonPalette.Text : NeonPalette.Dead;

        private float AbilityDuration(AbilityType a) =>
            a == AbilityType.Overdrive ? _match.Config.OverdriveSeconds : a == AbilityType.Smoke ? _match.Config.SmokeSeconds : 0f;

        /// <summary>Offline: who's coached by whom, and the human's ability, before the first tick.</summary>
        private void ApplyLocalCoaching(Match m)
        {
            for (int i = 0; i < m.Robots.Count; i++) m.SetCpuCoached(i, i != HumanRobot);
            m.SetAbility(HumanRobot, _abilitySel[HumanRobot]);
        }

        // ------------------------------------------------------------ events

        /// <summary>Feed line and effects when a robot uses its ability (called from ProcessEvents).</summary>
        private void OnAbilityEvent(SimEvent e)
        {
            if (e.Type != SimEventType.AbilityUsed || e.Robot < 0 || e.Robot >= _match.Robots.Count) return;
            var a = (AbilityType)(int)e.Value;
            Robot r = _match.Robots[e.Robot];
            Color c = AbilityColor(a);
            AddFeed(e, $"{Name(e.Robot)} USES {AbilityLongName(a)}", c);
            Vector2 pos = V(r.Position);
            switch (a)
            {
                case AbilityType.Overdrive:
                    _fx.Add(new Fx(FxType.Ring, pos, Now, 0.6f) { Color = c });
                    break;
                case AbilityType.Smoke:
                    _particles.Burst(pos, 40f, 30, NeonPalette.WithAlpha(NeonPalette.Text, 0.6f));
                    for (int k = 0; k < 10; k++) _particles.Smoke(pos + Random.insideUnitCircle * 40f, 1.6f);
                    break;
                case AbilityType.EmergencyRepair:
                {
                    Vector2 at = r.Part(e.Part).Mounted ? PartWorldPosition(r, e.Part) : pos;
                    _fx.Add(new Fx(FxType.Ring, at, Now, 0.7f) { Color = c });
                    _fx.Add(new Fx(FxType.Ring, pos, Now, 1.0f) { Color = c });
                    _particles.Burst(at, 18f, 26, c);
                    for (int k = 0; k < 8; k++) _particles.RepairSpark(at);
                    Popup card = _popups.Push(e.Robot, "ability", 2.2f, Now, 3);
                    if (card != null)
                    {
                        card.Boxed = true;
                        card.Accent = c;
                        card.Lines.Clear();
                        card.Lines.Add(new PopupLine("EMERGENCY REPAIR", 11f, c));
                        if (r.Part(e.Part).Mounted) card.Lines.Add(new PopupLine($"{PartName(e.Part)} RESTORED", 8.5f, NeonPalette.Bright));
                    }
                    break;
                }
            }
        }

        // ------------------------------------------------------------ continuous effects

        /// <summary>Smoke keeps puffing while it lasts; overdrive throws extra tread dust.</summary>
        private void EmitAbilityContinuous(float dt)
        {
            for (int i = 0; i < _match.Robots.Count; i++)
            {
                Robot r = _match.Robots[i];
                if (!r.Alive || _match.AbilityActiveLeft(i) <= 0f) continue;
                AbilityType a = _match.AbilityOf(i);
                Vector2 pos = V(r.Position);
                if (a == AbilityType.Smoke && Random.value < 14f * dt) _particles.Smoke(pos + Random.insideUnitCircle * 45f, 1.4f);
                if (a == AbilityType.Overdrive && Mathf.Abs(r.Speed) > 5f && Random.value < 30f * dt)
                    _particles.TreadDust(pos - NeonCanvas.Dir(r.Heading) * (_cfg.RobotLength * 0.5f), V(r.Velocity), NeonPalette.Spark);
            }
        }

        /// <summary>Overdrive streaks and ring, drawn under the robot.</summary>
        private void DrawAbilityUnder(Robot r)
        {
            if (!r.Alive) return;
            float left = _match.AbilityActiveLeft(r.Index);
            if (left <= 0f || _match.AbilityOf(r.Index) != AbilityType.Overdrive) return;
            Vector2 pos = V(r.Position);
            Color c = NeonPalette.Spark;
            float fade = Mathf.Clamp01(left / 0.6f);
            float pulse = 0.65f + 0.35f * Mathf.Sin(Time.unscaledTime * 14f);
            _canvas.Circle(pos, 36f, 2f, NeonPalette.WithAlpha(c, 0.7f * pulse * fade), 1.4f, 36);
            Vector2 back = -NeonCanvas.Dir(r.Heading), side = new Vector2(-back.y, back.x);
            float len = 26f + Mathf.Abs(r.Speed) * 0.35f;
            for (int s = -1; s <= 1; s++)
            {
                Vector2 a0 = pos + back * 26f + side * (s * 10f);
                _canvas.Line(a0, a0 + back * len * (s == 0 ? 1.3f : 1f), 2f, NeonPalette.WithAlpha(c, 0.55f * fade), 1.2f);
            }
            _labels.Add("ab" + r.Index, $"OVERDRIVE {left:0.0}S", pos + new Vector2(0f, 44f), 8f, NeonPalette.WithAlpha(c, 0.9f), TextAlign.Center, 0.5f, 4, pos);
        }

        /// <summary>True while the robot is inside its smoke (draw it dimmer).</summary>
        private bool InSmoke(Robot r) => r.Alive && _match.AbilityActiveLeft(r.Index) > 0f && _match.AbilityOf(r.Index) == AbilityType.Smoke;

        /// <summary>The smoke cloud, drawn over the robot.</summary>
        private void DrawAbilityOver(Robot r)
        {
            if (!InSmoke(r)) return;
            float left = _match.AbilityActiveLeft(r.Index);
            float total = Mathf.Max(0.1f, AbilityDuration(AbilityType.Smoke));
            float fade = Mathf.Clamp01(left / 0.8f) * Mathf.Clamp01((total - left) / 0.3f + 0.2f);
            Vector2 pos = V(r.Position);
            float t = Time.unscaledTime;
            Color c = NeonPalette.Text;
            for (int k = 0; k < 11; k++)
            {
                float ang = k * 32.7f + t * (k % 2 == 0 ? 14f : -11f);
                float dist = 18f + 26f * Mathf.Abs(Mathf.Sin(k * 1.7f + t * 0.6f));
                float rad = 20f + 7f * Mathf.Sin(k * 2.3f + t * 1.1f);
                Vector2 p = pos + NeonCanvas.Dir(ang) * dist;
                _canvas.FillCircle(p, rad, NeonPalette.WithAlpha(c, 0.07f * fade), 16);
                _canvas.Circle(p, rad, 1f, NeonPalette.WithAlpha(c, 0.18f * fade), 0.2f, 16);
            }
            _labels.Add("ab" + r.Index, $"SMOKE {left:0.0}S", pos + new Vector2(0f, 58f), 8f, NeonPalette.WithAlpha(c, 0.85f), TextAlign.Center, 0.4f, 4, pos);
        }

        // ------------------------------------------------------------ online

        /// <summary>Your seat's ability in the room (shown only to you until the match starts).</summary>
        private void SendAbilityPick(int delta)
        {
            if (_net == null || _room == null || _room.State != 0) return;
            _myAbility = CycleAbility(_myAbility, delta);
            _net.SendPickAbility(_myAbility);
        }
    }
}
