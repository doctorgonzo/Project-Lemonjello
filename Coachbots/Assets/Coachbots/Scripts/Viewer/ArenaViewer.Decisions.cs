using Coachbots.Api;
using Coachbots.Sim;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Coachbots.Viewer
{
    /// <summary>
    /// The second row of the order bar (designer 2026-12-16): ENERGY presets (own 8 s cooldown), REPAIR priority (own 5 s
    /// cooldown), ZONE policy (an order: shares the 5 s order cooldown), DROP MINE (3 per round) and CALL DRONE (once per
    /// round, costs energy). Every press goes through Match.PressButton offline and NetClient.SendPressButton online, like
    /// the first row. Presses are hidden from everyone else; only their effects show.
    /// </summary>
    public sealed partial class ArenaViewer
    {
        private enum DecisionKind { Energy, Repair, Zone, Mine, Drone }

        private sealed class DecisionButton
        {
            public string Label;
            public OrderButton Order;
            public string Key;
            public DecisionKind Kind;
        }

        // Hotkeys (my call, flagged): Y U I O energy, H J K L repair, Z X zone, M mine, D drone. None are bound during a
        // match (offline: Space arrows = - . R N Esc Enter C G T V Tab; online: T V Esc; bar row 1: 1-0 Q W E F), and like
        // row 1 they're read only while the order line is closed, so they still type into it.
        private readonly DecisionButton[] _decisionButtons =
        {
            new DecisionButton { Label = "EVEN", Order = OrderButton.EnergyEven, Key = "Y", Kind = DecisionKind.Energy },
            new DecisionButton { Label = "GUNS", Order = OrderButton.EnergyGuns, Key = "U", Kind = DecisionKind.Energy },
            new DecisionButton { Label = "ENGINE", Order = OrderButton.EnergyEngine, Key = "I", Kind = DecisionKind.Energy },
            new DecisionButton { Label = "ARMOR", Order = OrderButton.EnergyArmor, Key = "O", Kind = DecisionKind.Energy },
            new DecisionButton { Label = "TREADS", Order = OrderButton.RepairTreads, Key = "H", Kind = DecisionKind.Repair },
            new DecisionButton { Label = "HULL", Order = OrderButton.RepairHull, Key = "J", Kind = DecisionKind.Repair },
            new DecisionButton { Label = "GUNS", Order = OrderButton.RepairGuns, Key = "K", Kind = DecisionKind.Repair },
            new DecisionButton { Label = "BOT DECIDES", Order = OrderButton.RepairBotDecides, Key = "L", Kind = DecisionKind.Repair },
            new DecisionButton { Label = "CONTEST", Order = OrderButton.ZoneContest, Key = "Z", Kind = DecisionKind.Zone },
            new DecisionButton { Label = "IGNORE", Order = OrderButton.ZoneIgnore, Key = "X", Kind = DecisionKind.Zone },
            new DecisionButton { Label = "DROP MINE", Order = OrderButton.DropMine, Key = "M", Kind = DecisionKind.Mine },
            new DecisionButton { Label = "CALL DRONE", Order = OrderButton.CallDrone, Key = "D", Kind = DecisionKind.Drone },
        };

        /// <summary>Every bar key in one line, for the setup screen.</summary>
        private const string BarKeyLegend =
            "IN THE MATCH:  ORDERS 1-0 Q W E  ·  ABILITY F  ·  ENERGY Y U I O  ·  REPAIR H J K L  ·  ZONE Z X  ·  MINE M  ·  DRONE D  ·  T TYPE ORDERS";

        private static readonly string[] DecisionGroups ={ "ENERGY", "REPAIR FIRST", "ZONE", "MINES", "DRONE" };

        private readonly float[] _decisionPressedAt = { -99f, -99f, -99f, -99f, -99f, -99f, -99f, -99f, -99f, -99f, -99f, -99f };
        /// <summary>Online: local guesses of the energy / repair cooldowns until the server's state catches up (match time).</summary>
        private float _onlineEnergyUntil = -1f, _onlineRepairUntil = -1f;

        private static bool DecisionKeyPressed(Keyboard k, int i)
        {
            switch (i)
            {
                case 0: return k.yKey.wasPressedThisFrame;
                case 1: return k.uKey.wasPressedThisFrame;
                case 2: return k.iKey.wasPressedThisFrame;
                case 3: return k.oKey.wasPressedThisFrame;
                case 4: return k.hKey.wasPressedThisFrame;
                case 5: return k.jKey.wasPressedThisFrame;
                case 6: return k.kKey.wasPressedThisFrame;
                case 7: return k.lKey.wasPressedThisFrame;
                case 8: return k.zKey.wasPressedThisFrame;
                case 9: return k.xKey.wasPressedThisFrame;
                case 10: return k.mKey.wasPressedThisFrame;
                case 11: return k.dKey.wasPressedThisFrame;
                default: return false;
            }
        }

        /// <summary>Row 2 hotkeys (called from UpdateBar while the order line is closed).</summary>
        private void UpdateDecisionKeys(Keyboard k)
        {
            for (int i = 0; i < _decisionButtons.Length; i++)
                if (DecisionKeyPressed(k, i)) PressDecision(i);
        }

        private void ResetDecisionState()
        {
            _onlineEnergyUntil = _onlineRepairUntil = -1f;
            for (int i = 0; i < _decisionPressedAt.Length; i++) _decisionPressedAt[i] = -99f;
        }

        private void PressDecision(int index)
        {
            int robot = BarRobot;
            if (robot < 0 || _match == null || _match.IsOver) return;
            DecisionButton d = _decisionButtons[index];
            if (_tutOn) { TutorPress(d.Order, () => _decisionPressedAt[index] = Time.unscaledTime); return; }
            float wait = DecisionCooldownLeft(robot, d.Kind);
            if (wait > 0f) { Flash($"{CooldownName(d.Kind)} IN {wait:0.0} S"); return; }
            if (d.Kind == DecisionKind.Mine && MinesLeftOf(robot) <= 0) { Flash("NO MINES LEFT THIS ROUND"); return; }
            if (d.Kind == DecisionKind.Drone)
            {
                if (DroneCalledOf(robot)) { Flash(DroneActiveLeft(robot) > 0f ? "YOUR DRONE IS ALREADY OUT" : "DRONE ALREADY USED THIS ROUND"); return; }
                if (_match.Robots[robot].Energy < DroneCost) { Flash($"CALLING A DRONE NEEDS {DroneCost:0} ENERGY"); return; }
            }
            float sincePress = Time.unscaledTime - _decisionPressedAt[index];
            if (Online)
            {
                if (!CanOrderOnline || _net == null) return;
                // The mine count and drone flag arrive with the next frames: don't send twice meanwhile.
                if ((d.Kind == DecisionKind.Drone && sincePress < 1f) || (d.Kind == DecisionKind.Mine && sincePress < 0.3f)) return;
                _net.SendPressButton(d.Order);
                // Grey the group straight away; the server's state sets the exact cooldown.
                if (d.Kind == DecisionKind.Zone) _onlineCooldownUntil = _match.Time + _match.Config.OrderCooldownSeconds;
                else if (d.Kind == DecisionKind.Energy) _onlineEnergyUntil = _match.Time + EnergyCooldownTotal;
                else if (d.Kind == DecisionKind.Repair) _onlineRepairUntil = _match.Time + RepairCooldownTotal;
            }
            else if (!_match.PressButton(robot, d.Order, out wait))
            {
                string why = _match.LastRefusal(robot);
                Flash(wait > 0f ? $"{CooldownName(d.Kind)} IN {wait:0.0} S" : string.IsNullOrEmpty(why) ? "NOT POSSIBLE RIGHT NOW" : why.ToUpperInvariant());
                return;
            }
            _decisionPressedAt[index] = Time.unscaledTime;
        }

        private static string CooldownName(DecisionKind k) =>
            k == DecisionKind.Energy ? "NEXT ENERGY CHANGE" : k == DecisionKind.Repair ? "NEXT REPAIR CHANGE" : "NEXT ORDER";

        // ------------------------------------------------------------ state (everything the sim exposes, in one place)

        private float EnergyCooldownTotal => Mathf.Max(0.01f, _match.Config.EnergyCooldownSeconds);
        private float RepairCooldownTotal => Mathf.Max(0.01f, _match.Config.RepairOrderCooldownSeconds);
        private float DroneCost => _match.Config.CallDroneEnergy;
        private int MinesPerRound => Mathf.Max(1, _match.Config.MinesPerRound);

        private float DecisionCooldownLeft(int robot, DecisionKind k)
        {
            switch (k)
            {
                case DecisionKind.Energy:
                {
                    float cd = _match.EnergyCooldownLeft(robot);
                    return Online ? Mathf.Max(cd, _onlineEnergyUntil - _match.Time) : cd;
                }
                case DecisionKind.Repair:
                {
                    float cd = _match.RepairCooldownLeft(robot);
                    return Online ? Mathf.Max(cd, _onlineRepairUntil - _match.Time) : cd;
                }
                case DecisionKind.Zone: return BarCooldownLeft(robot);
                default: return 0f;
            }
        }

        private float DecisionCooldownTotal(DecisionKind k) =>
            k == DecisionKind.Energy ? EnergyCooldownTotal : k == DecisionKind.Repair ? RepairCooldownTotal : Mathf.Max(0.01f, _match.Config.OrderCooldownSeconds);

        private EnergyMode EnergyModeOf(int robot) => _match.Robots[robot].EnergyMode;

        /// <summary>True if the robot's current state already carries what this button sets (highlight on the bar).</summary>
        private bool IsDecisionActive(int robot, OrderButton b)
        {
            ButtonKind k = OrderButtons.KindOf(b);
            return k != ButtonKind.Mine && k != ButtonKind.Drone && OrderButtons.IsActive(_match.Robots[robot], b);
        }

        private int MinesLeftOf(int robot) => _match.MinesLeft(robot);

        private bool DroneCalledOf(int robot) => _match.DroneCalled(robot);

        /// <summary>Seconds left on this robot's own drone, or 0 when it has none out.</summary>
        private float DroneActiveLeft(int robot)
        {
            foreach (Drone d in _match.Drones)
                if (d.Alive && d.Owner == robot) return Mathf.Max(0.01f, CalledDroneLeft(d));
            return 0f;
        }

        /// <summary>Seconds until a called drone leaves (0 for hostile drones).</summary>
        private float CalledDroneLeft(Drone d) => d.Called ? Mathf.Max(0f, (d.ExpireTick - _match.Tick) * _match.Config.Dt) : 0f;

        private float DroneLifetime => Mathf.Max(0.1f, _match.Config.CalledDroneSeconds);

        // ------------------------------------------------------------ drawing

        /// <summary>Row 2 of the bar, between <paramref name="x0"/> and the bar's right edge.</summary>
        private void DrawDecisionRow(int robot, float x0, float w, Color team, bool live)
        {
            const float pad = 8f, inner = 6f, groupGap = 16f;
            // Widths: 4 energy + 4 repair + 2 zone buttons, mine and drone 1.5 wide each.
            float avail = w - pad - x0 - groupGap * 4f - inner * 7f;
            float bw = avail / 13f;
            float top = Bar2ButtonTop, bottom = Bar2ButtonBottom;
            Robot r = _match.Robots[robot];

            float x = x0;
            int i = 0;
            for (int g = 0; g < 3; g++)
            {
                DecisionKind kind = (DecisionKind)g;
                float gx0 = x;
                float cd = live ? DecisionCooldownLeft(robot, kind) : 0f;
                bool on = live && cd <= 0f;
                for (; i < _decisionButtons.Length && _decisionButtons[i].Kind == kind; i++)
                {
                    DecisionButton b = _decisionButtons[i];
                    Rect rc = new Rect(x, bottom, bw, top - bottom);
                    NoteTutorRect(b.Order, rc);
                    DrawBarButton(rc, b.Label, b.Key, team, IsDecisionActive(robot, b.Order), on, Time.unscaledTime - _decisionPressedAt[i]);
                    if (live)
                    {
                        int index = i;
                        _barHits.Add((rc, () => PressDecision(index)));
                    }
                    x += bw + inner;
                }
                float gx1 = x - inner;
                DrawGroupHeader(DecisionGroups[g], gx0, gx1, top + 9f, cd > 0f ? $"{cd:0.0} S" : null);
                if (cd > 0f)
                {
                    float frac = Mathf.Clamp01(cd / DecisionCooldownTotal(kind));
                    _canvas.Line(new Vector2(gx0, top + 2.5f), new Vector2(gx0 + (gx1 - gx0) * frac, top + 2.5f), 2f, NeonPalette.WithAlpha(NeonPalette.Amber, 0.8f), 0.6f);
                }
                x += groupGap - inner;
            }

            // Mine: no cooldown, 3 per round.
            Rect mr = new Rect(x, bottom, bw * 1.5f, top - bottom);
            NoteTutorRect(OrderButton.DropMine, mr);
            DrawGroupHeader(DecisionGroups[3], mr.xMin, mr.xMax, top + 9f, null);
            DrawMineButton(mr, robot, team, live);
            if (live) _barHits.Add((mr, () => PressDecision(10)));
            x = mr.xMax + groupGap;

            // Drone: once per round, costs energy.
            Rect dr = new Rect(x, bottom, w - pad - x, top - bottom);
            NoteTutorRect(OrderButton.CallDrone, dr);
            DrawGroupHeader(DecisionGroups[4], dr.xMin, dr.xMax, top + 9f, null);
            DrawDroneButton(dr, robot, r, team, live);
            if (live) _barHits.Add((dr, () => PressDecision(11)));
        }

        /// <summary>A group label with side rules; an amber countdown after it while the group cools down.</summary>
        private void DrawGroupHeader(string label, float x0, float x1, float y, string countdown)
        {
            string text = countdown == null ? label : label + "  " + countdown;
            Color c = countdown == null ? NeonPalette.TextDim : NeonPalette.Amber;
            float cx = (x0 + x1) * 0.5f;
            _canvas.Text(text, new Vector2(cx, y), 7.5f, c, TextAlign.Center, countdown == null ? 0.1f : 0.4f);
            float tw = StrokeFont.Measure(text, 7.5f) * 0.5f + 6f, ly = y + 3.5f;
            Color lc = NeonPalette.WithAlpha(NeonPalette.Border, 0.5f);
            if (cx - tw > x0 + 2f) _canvas.Line(new Vector2(x0 + 2f, ly), new Vector2(cx - tw, ly), 1f, lc, 0f);
            if (cx + tw < x1 - 2f) _canvas.Line(new Vector2(cx + tw, ly), new Vector2(x1 - 2f, ly), 1f, lc, 0f);
        }

        private void DrawMineButton(Rect rc, int robot, Color team, bool live)
        {
            int left = MinesLeftOf(robot), total = MinesPerRound;
            bool ready = live && left > 0;
            Color c = ready ? team : NeonPalette.Dead;
            float flash = Mathf.Clamp01(1f - (Time.unscaledTime - _decisionPressedAt[10]) / 0.35f);
            _canvas.FillRect(rc.min, rc.max, NeonPalette.WithAlpha(c, (ready ? 0.06f : 0.03f) + 0.25f * flash));
            _canvas.Rect(rc.min, rc.max, ready ? 1.8f : 1.3f, NeonPalette.WithAlpha(c, ready ? 0.85f : 0.5f), ready ? 0.6f : 0.2f);
            _canvas.Text("M", new Vector2(rc.xMin + 6f, rc.yMax - 12f), 7.5f, NeonPalette.WithAlpha(c, 0.8f), TextAlign.Left, 0.2f);
            _canvas.Text("DROP MINE", new Vector2(rc.center.x, rc.center.y + 1f), 10f, ready ? NeonPalette.Bright : NeonPalette.Dead, TextAlign.Center, ready ? 0.6f : 0.2f);
            // One pip per mine: filled while still in hand.
            float pip = 9f, gap = 6f, px = rc.center.x - (total * pip + (total - 1) * gap) * 0.5f;
            for (int k = 0; k < total; k++)
            {
                Vector2 pc = new Vector2(px + k * (pip + gap) + pip * 0.5f, rc.yMin + 11f);
                bool have = k < left;
                if (have) _canvas.FillCircle(pc, pip * 0.5f, NeonPalette.WithAlpha(c, 0.8f), 10);
                _canvas.Circle(pc, pip * 0.5f, 1.2f, NeonPalette.WithAlpha(have ? c : NeonPalette.Dead, have ? 1f : 0.6f), have ? 0.6f : 0f, 10);
            }
            _canvas.Text(left > 0 ? $"{left} LEFT" : "NONE LEFT", new Vector2(rc.xMax - 6f, rc.yMax - 12f), 6.5f, c, TextAlign.Right, 0.2f);
        }

        private void DrawDroneButton(Rect rc, int robot, Robot r, Color team, bool live)
        {
            float activeLeft = DroneActiveLeft(robot);
            bool called = DroneCalledOf(robot);
            bool rich = r.Energy >= DroneCost;
            string state;
            Color c;
            if (activeLeft > 0f) { state = $"ACTIVE {activeLeft:0.0} S"; c = team; }
            else if (called) { state = "USED"; c = NeonPalette.Dead; }
            else if (!rich) { state = "NEED ENERGY"; c = NeonPalette.Amber; }
            else { state = "READY"; c = live ? NeonPalette.Energy : NeonPalette.Dead; }
            bool ready = live && !called && rich;
            float pulse = activeLeft > 0f ? 0.6f + 0.4f * Mathf.Sin(Time.unscaledTime * 8f) : 1f;
            float flash = Mathf.Clamp01(1f - (Time.unscaledTime - _decisionPressedAt[11]) / 0.35f);
            _canvas.FillRect(rc.min, rc.max, NeonPalette.WithAlpha(c, (ready ? 0.10f : activeLeft > 0f ? 0.14f * pulse : 0.03f) + 0.25f * flash));
            _canvas.Rect(rc.min, rc.max, ready || activeLeft > 0f ? 2.2f : 1.3f, NeonPalette.WithAlpha(c, (ready ? 0.95f : 0.6f) * pulse), ready ? 1f : 0.3f);
            _canvas.Text("D", new Vector2(rc.xMin + 6f, rc.yMax - 12f), 7.5f, NeonPalette.WithAlpha(c, 0.8f), TextAlign.Left, 0.2f);
            _canvas.Text($"{DroneCost:0} NRG", new Vector2(rc.xMax - 6f, rc.yMax - 12f), 6.5f, rich || called ? NeonPalette.TextDim : NeonPalette.Amber, TextAlign.Right, 0.1f);
            _canvas.Text("CALL DRONE", new Vector2(rc.center.x, rc.center.y + 1f), 10f, ready || activeLeft > 0f ? NeonPalette.Bright : NeonPalette.Dead, TextAlign.Center, ready ? 0.8f : 0.3f);
            _canvas.Text(state, new Vector2(rc.center.x, rc.yMin + 8f), 7.5f, c, TextAlign.Center, 0.4f);
            if (activeLeft > 0f)
            {
                float frac = Mathf.Clamp01(activeLeft / DroneLifetime);
                _canvas.FillRect(new Vector2(rc.xMin + 4f, rc.yMin + 3f), new Vector2(rc.xMin + 4f + (rc.width - 8f) * frac, rc.yMin + 5.5f), NeonPalette.WithAlpha(team, 0.9f));
            }
        }

        // ------------------------------------------------------------ energy preset on the HUD

        private static string EnergyModeName(EnergyMode m) =>
            m == EnergyMode.Guns ? "GUNS" : m == EnergyMode.Engine ? "ENGINE" : m == EnergyMode.Armor ? "ARMOR" : "EVEN";

        // Colors (my call, flagged): guns spark yellow, engine energy green, armor amber, even plain text.
        private static Color EnergyModeColor(EnergyMode m) =>
            m == EnergyMode.Guns ? NeonPalette.Spark : m == EnergyMode.Engine ? NeonPalette.Energy : m == EnergyMode.Armor ? NeonPalette.Amber : NeonPalette.Text;

        /// <summary>
        /// Whose energy preset this client may show: your own robot only (offline the cyan one, online your seat). The
        /// computer coaches' and other players' presses stay hidden (my call, flagged).
        /// </summary>
        private bool EnergyModeKnown(int robot) => Online ? robot == _myRobot : _screen == NetScreen.None && robot == HumanRobot && BarRobot >= 0;

        /// <summary>A small tag after the energy bar of a HUD panel: the preset as a coloured chip.</summary>
        private void DrawEnergyModeTag(Robot r, Vector2 at, float size)
        {
            if (!r.Alive || !EnergyModeKnown(r.Index)) return;
            EnergyMode m = EnergyModeOf(r.Index);
            Color c = EnergyModeColor(m);
            string text = "PWR " + EnergyModeName(m);
            float tw = StrokeFont.Measure(text, size);
            _canvas.FillRect(at + new Vector2(-3f, -3f), at + new Vector2(tw + 3f, size + 3f), NeonPalette.WithAlpha(c, m == EnergyMode.Even ? 0.04f : 0.14f));
            _canvas.Rect(at + new Vector2(-3f, -3f), at + new Vector2(tw + 3f, size + 3f), 1f, NeonPalette.WithAlpha(c, 0.7f), 0.3f);
            _canvas.Text(text, at, size, c, TextAlign.Left, 0.4f);
        }
    }
}
