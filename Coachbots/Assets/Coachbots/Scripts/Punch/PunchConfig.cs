using System;

namespace Coachbots.Punch
{
    /// <summary>
    /// Every tunable number in a Punch! fight. Plain public fields so a settings file can load it.
    /// Numbers are first guesses (2026-12-17), to be tuned once fights can be watched.
    /// </summary>
    [Serializable]
    public class PunchConfig
    {
        /// <summary>Starts from the code's defaults, then takes the settings in force (the Punch! Settings asset).</summary>
        public PunchConfig() { Coachbots.Settings.GameSettings.Punch.ApplyTo(this); }

        // --- Fight ---
        public int TickRate = 60;
        public float RoundSeconds = 90f;
        public int Rounds = 3;
        /// <summary>Title fights are longer (designer, 2026-12-17).</summary>
        public int TitleRounds = 5;
        /// <summary>The ring is a square this many units across.</summary>
        public float RingSize = 640f;
        /// <summary>Within this distance of the ropes a fighter counts as on the ropes.</summary>
        public float RopesMargin = 45f;
        /// <summary>Knockdowns in one round that end the fight.</summary>
        public int KnockdownsForTko = 3;

        // --- Body ---
        /// <summary>Health: drained mostly by head shots. At 0 the fighter goes down.</summary>
        public float MaxHealth = 100f;
        public float MaxStamina = 100f;
        /// <summary>Stamina regained per second when not punching.</summary>
        public float StaminaRegen = 9f;
        /// <summary>Stamina regen multiplier while moving.</summary>
        public float StaminaRegenMoving = 0.65f;
        /// <summary>Punch wind-up multiplier at 0 stamina (scales linearly from 1 at full stamina).</summary>
        public float TiredWindUpMultiplier = 1.35f;
        /// <summary>Wind-up and damage multipliers for a punch thrown without the stamina to pay for it.</summary>
        public float EmptyWindUpMultiplier = 1.6f;
        public float EmptyDamageMultiplier = 0.55f;

        // --- Eyes and cheeks (designer, 2026-12-17) ---
        /// <summary>Eye damage per point of head damage landed on that side (damage after DamageScale, as all of these).</summary>
        public float EyeDamagePerHit = 0.005f;
        /// <summary>Extra reaction ticks against punches from the side of a fully damaged eye.</summary>
        public float EyeReactionPenaltyTicks = 14f;
        /// <summary>A fully damaged eye also loses this share of the chance to react at all to punches from its side.</summary>
        public float EyeReactChancePenalty = 0.5f;
        /// <summary>Cheek damage per point of head damage landed on that cheek.</summary>
        public float CheekDamagePerHit = 0.008f;
        /// <summary>Stamina regen lost per fully damaged cheek (two busted cheeks = half speed).</summary>
        public float CheekRegenPenalty = 0.25f;
        /// <summary>Extra damage to a fully damaged cheek (scales with how hurt it is).</summary>
        public float CheekDamageBonus = 0.5f;

        // --- Ribs: body work hurts stamina, head work hurts health, mostly (designer, 2026-12-17) ---
        /// <summary>Rib damage per point of body damage landed on that side.</summary>
        public float RibDamagePerHit = 0.02f;
        /// <summary>Stamina regen lost per fully damaged side of ribs (both sides gone = 80% slower). Stacks with cheeks.</summary>
        public float RibRegenPenalty = 0.4f;
        /// <summary>Regen never drops below this fraction, however hurt.</summary>
        public float MinRegenFraction = 0.1f;
        /// <summary>A landed body shot drains this much stamina per point of damage.</summary>
        public float BodyStaminaDrain = 2.5f;
        /// <summary>...and takes only this fraction of its damage from health.</summary>
        public float BodyHealthFraction = 0.25f;
        /// <summary>Body-shot knockdown: a body shot landing on a fighter below this stamina...</summary>
        public float BodyKnockdownStamina = 3f;
        /// <summary>...whose ribs on that side are at least this hurt.</summary>
        public float BodyKnockdownRibs = 0.8f;
        /// <summary>...with this chance (a big moment, not a routine).</summary>
        public float BodyKnockdownChance = 0.35f;

        // --- Defence ---
        /// <summary>Base ticks between seeing a wind-up and reacting.</summary>
        public float BaseReactionTicks = 6f;
        /// <summary>Fraction of a punch's damage that still gets through a block.</summary>
        public float BlockChip = 0.15f;
        public float BlockStaminaCost = 1.2f;
        public float ActiveBlockChance = 0.9f;
        public float SlipVsStraight = 0.75f, SlipVsHook = 0.45f;
        public float DuckVsHook = 0.75f, DuckVsStraight = 0.4f;
        /// <summary>A step back moves this far; it only works off the ropes.</summary>
        public float StepBackDistance = 100f;
        /// <summary>Ticks after a slip or duck in which a counter is primed.</summary>
        public int CounterWindowTicks = 24;
        /// <summary>Wind-up multiplier for a primed counter.</summary>
        public float CounterWindUpMultiplier = 0.6f;
        /// <summary>Damage multiplier for a punch landing on someone winding up or recovering.</summary>
        public float CounterMultiplier = 1.5f;
        /// <summary>An uppercut into a ducking fighter does this much more.</summary>
        public float UppercutVsDuck = 1.3f;

        // --- Footwork ---
        public float WalkSpeed = 150f;
        public float InsideDistance = 95f, MidDistance = 140f, OutsideDistance = 195f;
        /// <summary>Fighters never get closer than this.</summary>
        public float MinDistance = 70f;
        public float StartDistance = 260f;

        // --- Clinch ---
        public int ClinchTicks = 120;
        public float ClinchStamina = 8f;
        public float ClinchHealth = 3f;
        /// <summary>"Clinch when hurt" kicks in below this health fraction.</summary>
        public float ClinchBelowHealth = 0.35f;

        // --- Knockdowns ---
        public int TicksPerCount = 60;

        // --- Between rounds ---
        public float RestStamina = 45f;
        public float RestHealth = 15f;
        /// <summary>Eye, cheek and rib damage healed between rounds (each).</summary>
        public float RestInjury = 0.06f;
        /// <summary>Seconds in the corner between rounds (design: 40). The bell waits for the last word.</summary>
        public float BreakSeconds = 40f;

        // --- Orders (designer, 2026-12-17) ---
        public float OrderCooldownSeconds = 3f;
        public float OrderAckSeconds = 0.5f;
        /// <summary>How much faster than the shared voice the fighter talks (designer: at least 50% faster).</summary>
        public float FighterVoiceSpeed = 1.6f;

        /// <summary>Every punch's damage is scaled by this (one knob for how long fights last).</summary>
        public float DamageScale = 0.15f;

        // --- Punches (orthodox: left hand leads) ---
        public PunchSpec[] Punches =
        {
            new PunchSpec(PunchType.Jab, Side.Left, Zone.Head, 7, 8, 4f, 2f, 165f, 40f, true),
            new PunchSpec(PunchType.Cross, Side.Right, Zone.Head, 13, 14, 9f, 4.5f, 170f, 35f, true),
            new PunchSpec(PunchType.LeadHook, Side.Left, Zone.Head, 16, 16, 10f, 5.5f, 125f, 35f, false),
            new PunchSpec(PunchType.RearHook, Side.Right, Zone.Head, 19, 18, 12f, 6.5f, 125f, 35f, false),
            new PunchSpec(PunchType.Uppercut, Side.Right, Zone.Head, 19, 20, 13f, 7f, 105f, 35f, false),
            new PunchSpec(PunchType.LeadBodyHook, Side.Left, Zone.Body, 15, 16, 9f, 5f, 120f, 35f, false),
            new PunchSpec(PunchType.RearBodyHook, Side.Right, Zone.Body, 17, 17, 10f, 5.5f, 120f, 35f, false),
        };

        public PunchSpec Punch(PunchType t) => Punches[(int)t];

        public float Dt => 1f / TickRate;
        public int RoundTicks => (int)MathF.Round(RoundSeconds * TickRate);
    }
}
