using Coachbots.Api;

namespace Coachbots.Salvo
{
    public enum SalvoEventType
    {
        /// <summary>A volley started. Value = wind.</summary>
        VolleyBegan,
        /// <summary>A cannon skipped the volley (no order).</summary>
        Skipped,
        /// <summary>An order couldn't be carried out (out of that item). Item = what was asked for. Nothing fired.</summary>
        OrderRejected,
        /// <summary>A shell left the barrel. Value = angle, Value2 = power, Shell = its id, Position = barrel tip.</summary>
        Launched,
        /// <summary>A buried cannon's shot burst in the dirt over it: no damage, but it blows some of the dirt off. Item = the shot, Value = how deep.</summary>
        Smothered,
        /// <summary>A cluster split. Shell = the cluster's id, Value = bomblets made, Position = where.</summary>
        Split,
        /// <summary>A shell went off. Position = centre, Value = radius, Value2 = centre damage, Cannon = the cannon it struck directly (or -1).</summary>
        Blast,
        /// <summary>A blast dug the ground. Position = centre, Value = radius.</summary>
        Crater,
        /// <summary>A dirt ball piled a mound. Position = centre, Value = radius.</summary>
        Mound,
        /// <summary>A cannon raised a dirt wall. Position = the wall's base centre, Value = its top height.</summary>
        Wall,
        /// <summary>A cannon used a repair kit. Value = health restored.</summary>
        Repaired,
        /// <summary>A cannon used a digout. Value = 1 if it cleared any dirt.</summary>
        Digout,
        /// <summary>Cannon took damage. Source = who caused it, Value = health lost, Value2 = shield absorbed, Text = "blast" or "fall".</summary>
        Damage,
        /// <summary>Cannon's shield ran out. Source = who broke it.</summary>
        ShieldBroken,
        /// <summary>Cannon dropped to lower ground. Value = distance, Value2 = 1 if a parachute saved it, Source = whose blast dug it out.</summary>
        Fell,
        /// <summary>Cannon is now buried. Source = whose dirt.</summary>
        Buried,
        /// <summary>Cannon is no longer buried.</summary>
        DugOut,
        /// <summary>Cannon is out of the round. Source = who finished it (or -1).</summary>
        CannonOut,
        /// <summary>A shell left the side of the map (or timed out: Text = "timeout").</summary>
        OffMap,
        /// <summary>All shells of the volley are down. Value = the next volley's wind (if the round goes on).</summary>
        VolleyEnded,
        /// <summary>The round ended. Text = the result.</summary>
        RoundOver,
    }

    /// <summary>Something that happened in a SALVO round. The viewer, money and summaries will be built from these.</summary>
    public sealed class SalvoEvent
    {
        /// <summary>Ticks since the round began (across volleys).</summary>
        public int Tick;
        /// <summary>The volley number, from 1.</summary>
        public int Turn;
        public SalvoEventType Type;
        /// <summary>The cannon it happened to, or -1.</summary>
        public int Cannon = -1;
        /// <summary>The cannon that caused it (damage, falls, burying), or -1.</summary>
        public int Source = -1;
        public SalvoItem Item;
        /// <summary>The shell involved, or -1.</summary>
        public int Shell = -1;
        /// <summary>The launched shell this came from (a bomblet's cluster), or -1.</summary>
        public int Origin = -1;
        public float Value;
        public float Value2;
        public Vec2 Position;
        public string Text;

        public override string ToString()
        {
            string t = $"T{Turn,2} {Tick,5}";
            switch (Type)
            {
                case SalvoEventType.VolleyBegan: return $"{t} volley {Turn}, wind {Value:+0.0;-0.0;0}";
                case SalvoEventType.Skipped: return $"{t} C{Cannon} skipped";
                case SalvoEventType.OrderRejected: return $"{t} C{Cannon} has no {Item}";
                case SalvoEventType.Launched: return $"{t} C{Cannon} fired {Item} #{Shell} at {Value:0.#}deg {Value2:0.#}%";
                case SalvoEventType.Smothered: return $"{t} C{Cannon} {Item} smothered (buried)";
                case SalvoEventType.Split: return $"{t} #{Shell} split into {Value:0} at {Position}";
                case SalvoEventType.Blast: return $"{t} C{Source} {Item} #{Shell} blast at {Position} r{Value:0}{(Cannon >= 0 ? $" direct hit C{Cannon}" : "")}";
                case SalvoEventType.Crater: return $"{t} crater at {Position} r{Value:0}";
                case SalvoEventType.Mound: return $"{t} mound at {Position} r{Value:0}";
                case SalvoEventType.Wall: return $"{t} C{Cannon} dirt wall at {Position}";
                case SalvoEventType.Repaired: return $"{t} C{Cannon} repaired +{Value:0.#}";
                case SalvoEventType.Digout: return $"{t} C{Cannon} dug out";
                case SalvoEventType.Damage: return $"{t} C{Cannon} -{Value:0.#} hp, -{Value2:0.#} shield ({Text} by C{Source})";
                case SalvoEventType.ShieldBroken: return $"{t} C{Cannon} shield broken by C{Source}";
                case SalvoEventType.Fell: return $"{t} C{Cannon} fell {Value:0.#}{(Value2 > 0 ? " (parachute)" : "")}";
                case SalvoEventType.Buried: return $"{t} C{Cannon} BURIED by C{Source}";
                case SalvoEventType.DugOut: return $"{t} C{Cannon} free of dirt";
                case SalvoEventType.CannonOut: return $"{t} C{Cannon} OUT (by C{Source})";
                case SalvoEventType.OffMap: return $"{t} #{Shell} {(Text == "timeout" ? "timed out" : "off the map")}";
                case SalvoEventType.VolleyEnded: return $"{t} volley over";
                case SalvoEventType.RoundOver: return $"{t} ROUND OVER: {Text}";
                default: return $"{t} {Type}";
            }
        }
    }
}
