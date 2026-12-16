using System.Collections.Generic;
using Coachbots.Api;
using Coachbots.Bots.Samples;
using Coachbots.Sim;
using UnityEngine;

namespace Coachbots.Viewer
{
    /// <summary>
    /// How each chassis looks: a trim outline and tag in the chassis color, Dart's arrowhead nose,
    /// Titan's twin barrels and heavy plating, Sniper's long barrel and big radar dish.
    /// </summary>
    public sealed partial class ArenaViewer
    {
        private readonly List<Vector2> _chassisPts = new List<Vector2>(8);

        /// <summary>Trim color per chassis (designer's pick): soft white, lime, violet, deep blue.</summary>
        private static Color ChassisColor(ChassisType t)
        {
            switch (t)
            {
                case ChassisType.Dart: return new Color(0.62f, 1.00f, 0.25f, 1f);
                case ChassisType.Titan: return new Color(0.66f, 0.42f, 1.00f, 1f);
                case ChassisType.Sniper: return new Color(0.20f, 0.36f, 1.00f, 1f);
                default: return new Color(0.90f, 0.92f, 0.96f, 1f);
            }
        }

        private static string ChassisTag(Robot r) => r.Loadout.Name.ToUpperInvariant();

        /// <summary>Hull outline width: Titan's plating is drawn heavier.</summary>
        private static float HullLineWidth(Robot r) => r.Chassis == ChassisType.Titan ? 3.4f : 2f;

        /// <summary>A thin outline around the whole robot in its chassis color. Call inside the robot's transform.</summary>
        private void DrawChassisTrim(Robot r, float glow)
        {
            float L = _cfg.RobotLength, W = _cfg.RobotWidth;
            Color c = NeonPalette.WithAlpha(ChassisColor(r.Chassis), r.Alive ? 0.85f : 0.35f);
            const float pad = 3f;
            _chassisPts.Clear();
            float x0 = -L * 0.5f - pad, y = W * 0.5f + pad;
            if (r.Chassis == ChassisType.Dart)
            {
                float shoulder = L * 0.5f - 14f;
                _chassisPts.Add(new Vector2(x0, -y));
                _chassisPts.Add(new Vector2(shoulder, -y));
                _chassisPts.Add(new Vector2(L * 0.5f + 8f + pad, 0f));
                _chassisPts.Add(new Vector2(shoulder, y));
                _chassisPts.Add(new Vector2(x0, y));
            }
            else
            {
                float x1 = L * 0.5f + pad;
                _chassisPts.Add(new Vector2(x0, -y));
                _chassisPts.Add(new Vector2(x1, -y));
                _chassisPts.Add(new Vector2(x1, y));
                _chassisPts.Add(new Vector2(x0, y));
            }
            _canvas.Polyline(_chassisPts, true, 1.1f, c, glow * 0.5f);
        }

        /// <summary>Dart's front hull: an arrowhead wedge instead of a box. Same hitbox as every robot.</summary>
        private void DrawDartNose(PartState p, Color team, float hy, float glow)
        {
            float L = _cfg.RobotLength;
            Color c = PartColor(p, team);
            float shoulder = L * 0.5f - 14f;
            _chassisPts.Clear();
            _chassisPts.Add(new Vector2(1.5f, -hy));
            _chassisPts.Add(new Vector2(shoulder, -hy));
            _chassisPts.Add(new Vector2(L * 0.5f + 8f, 0f));
            _chassisPts.Add(new Vector2(shoulder, hy));
            _chassisPts.Add(new Vector2(1.5f, hy));
            if (p.Destroyed)
            {
                for (int i = 0; i < _chassisPts.Count; i++)
                    _canvas.Dashed(_chassisPts[i], _chassisPts[(i + 1) % _chassisPts.Count], 3f, 3f, 1.4f, c, 0f);
                return;
            }
            _canvas.Polyline(_chassisPts, true, 2f, c, glow);
            float len = (shoulder - 3f) * p.Fraction;
            _canvas.FillRect(new Vector2(3f, -hy + 1.5f), new Vector2(3f + len, hy - 1.5f), NeonPalette.WithAlpha(c, 0.30f * c.a));
        }

        /// <summary>One heavy barrel along the turret, offset sideways by <paramref name="y"/>. Call inside the turret transform.</summary>
        private void DrawMainBarrel(PartState gun, Color team, float y, float length, float glow)
        {
            Color c = PartColor(gun, team);
            float x0 = 8.5f, x1 = x0 + length;
            if (gun.Destroyed)
            {
                _canvas.Dashed(new Vector2(x0, y), new Vector2(x1 - 4f, y), 3f, 3f, 2f, c, 0f);
                return;
            }
            float half = y == 0f ? 3f : 2.2f;
            _canvas.Rect(new Vector2(x0, y - half), new Vector2(x1, y + half), 1.8f, c, glow);
            _canvas.FillRect(new Vector2(x0, y - half + 1f), new Vector2(x0 + length * gun.Fraction, y + half - 1f), NeonPalette.WithAlpha(c, 0.4f * c.a));
        }

        private readonly Dictionary<string, ChassisType> _chassisById = new Dictionary<string, ChassisType>();
        private readonly Dictionary<ChassisType, Match> _previewByChassis = new Dictionary<ChassisType, Match>();

        /// <summary>The chassis a library bot is built on (asked once, then remembered).</summary>
        private ChassisType ChassisOf(BotRecord bot)
        {
            if (_chassisById.TryGetValue(bot.Id, out ChassisType t)) return t;
            t = ChassisType.Standard;
            try { if (bot.Make() is IChassisChoice choice) t = choice.Chassis; }
            catch (System.Exception e) { Debug.LogWarning($"Couldn't read {bot.Name}'s chassis: {e.Message}"); }
            _chassisById[bot.Id] = t;
            return t;
        }

        /// <summary>A setup-screen preview robot for one side, on the picked bot's chassis.</summary>
        private Robot PreviewRobot(int side, BotRecord bot)
        {
            ChassisType t = ChassisOf(bot);
            if (!_previewByChassis.TryGetValue(t, out Match m))
            {
                m = new Match(new ArenaConfig(), 0, new Skirmisher(), new Brawler(), "Preview", "Preview", t, t);
                _previewByChassis[t] = m;
            }
            return m.Robots[side % 2];
        }

        /// <summary>Reload status for the data panel, per chassis.</summary>
        private static string GunStatus(Robot r)
        {
            string Gun(string name, float cooldown) => cooldown > 0f ? $"{name} RELOAD {cooldown:0.0}S" : $"{name} READY";
            if (r.Loadout.HasSecondMainGun) return Gun("MAIN", r.MainGunCooldown) + " · " + Gun("MAIN2", r.SecondMainGunCooldown);
            if (!r.Loadout.HasMainGun) return "MG ONLY · " + (r.MachineGunCooldown > 0f ? "FIRING" : "READY");
            return Gun("MAIN", r.MainGunCooldown);
        }
    }
}
