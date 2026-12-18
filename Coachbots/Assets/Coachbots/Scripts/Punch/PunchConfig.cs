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

        // --- Counters (phase 9) ---
        /// <summary>Added to the chance of reacting to the punch a counter focus waits on.</summary>
        public float CounterFocusReact = 0.3f;
        /// <summary>A step back that makes him miss opens a counter window this often.</summary>
        public float StepBackCounterChance = 0.5f;
        /// <summary>An adapting fighter's punch weight is divided by 1 + this x how often that punch was countered lately.</summary>
        public float CounterAdaptation = 0.6f;

        // --- Parry (phase 9) ---
        /// <summary>The chance a successful block at the right height is perfect (fresh, both eyes open).</summary>
        public float ParryChance = 0.4f;
        /// <summary>The "parry" focus multiplies that chance by 1 + this.</summary>
        public float ParryFocusBonus = 1.5f;
        /// <summary>...but holds the guard late: its active block chance is multiplied by this.</summary>
        public float ParryFocusBlockFactor = 0.92f;
        /// <summary>Extra recovery ticks for a fighter whose punch was parried.</summary>
        public int ParryRecoverTicks = 10;

        // --- Weaving (phase 9) ---
        /// <summary>Head "still" (planted, shelled up) adds this to the passive block chance.</summary>
        public float StillBlockBonus = 0.06f;
        /// <summary>Head "still": punch rate multiplier (shelled up, not punching much).</summary>
        public float StillPunchRate = 0.85f;
        /// <summary>Weaving: chance a head hook the fighter didn't react to misses anyway.</summary>
        public float WeaveVsHook = 0.3f;
        /// <summary>...and a straight.</summary>
        public float WeaveVsStraight = 0.12f;
        /// <summary>Weaving: an uppercut does this much more (the head is low and forward).</summary>
        public float WeaveUppercutBonus = 1.25f;
        /// <summary>Weaving: a body shot does this much more.</summary>
        public float WeaveBodyBonus = 1.15f;
        /// <summary>Weaving costs this much stamina a second.</summary>
        public float WeaveStaminaPerSecond = 0.8f;
        /// <summary>Below this stamina the legs can't keep weaving: back to ordinary head movement.</summary>
        public float WeaveMinStamina = 15f;
        /// <summary>Weaving: punch rate multiplier (busy moving).</summary>
        public float WeavePunchRate = 0.95f;

        // --- Stun (phase 9) ---
        /// <summary>A head shot's chance to stun is (damage / this) squared: a shot this big (after DamageScale) always stuns a fresh fighter.</summary>
        public float StunDamage = 20f;
        /// <summary>Head damage piling up this fast stuns too (recent damage, fading: StunBurstHalfLifeTicks).</summary>
        public float StunBurst = 17f;
        public int StunBurstHalfLifeTicks = 40;
        /// <summary>Each stun already taken in the fight lowers the thresholds by this share (at most three times).</summary>
        public float StunEasier = 0.1f;
        /// <summary>A fighter at zero health stuns from this share less than a fresh one (in between: in proportion).</summary>
        public float StunHurtFactor = 0.25f;
        /// <summary>After a stun wears off, no new one for this long (he's hurt, not helpless: a stunned fighter can still be dropped).</summary>
        public float StunCooldownSeconds = 6f;
        /// <summary>A stun lasts this long (seconds), longer the more the shot was over the threshold.</summary>
        public float StunSecondsMin = 2f, StunSecondsMax = 3f;
        /// <summary>Stunned: reaction chance multiplier, extra reaction ticks, footwork multiplier, passive guard multiplier.</summary>
        public float StunReactFactor = 0.35f;
        public float StunReactionTicks = 6f;
        public float StunMoveFactor = 0.6f;
        public float StunPassiveBlock = 0.6f;
        /// <summary>Stunned: punch rate multiplier (unless told to fire back: all out).</summary>
        public float StunPunchRate = 0.5f;
        /// <summary>A clean head shot on a stunned fighter drops him this often (scaled by how big it was).</summary>
        public float StunKnockdownChance = 0.5f;
        /// <summary>...the full chance for a shot this big (after DamageScale), less for smaller ones.</summary>
        public float StunKnockdownDamage = 2.5f;
        /// <summary>In a clinch a stun wears off this many times faster.</summary>
        public int StunClinchRecovery = 3;
        /// <summary>Stunned: the chance an order is only half heard (one change of it is taken).</summary>
        public float StunMishearChance = 0.35f;

        // --- Haymakers (designer, 2026-12-17) ---
        /// <summary>Base chance a punch is thrown as a haymaker (orders and the moment scale it).</summary>
        public float HaymakerChance = 0.04f;
        public float HaymakerDamage = 1.6f;
        public float HaymakerStamina = 1.8f;
        public float HaymakerWindUp = 1.3f;
        /// <summary>Active and passive block chance multipliers against a haymaker, and the chip through a block.</summary>
        public float HaymakerBlockFactor = 0.6f;
        public float HaymakerPassiveBlockFactor = 0.5f;
        public float HaymakerChip = 2f;
        /// <summary>No second haymaker for this long.</summary>
        public float HaymakerCooldownSeconds = 2.5f;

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
