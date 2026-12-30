using System;
using System.Collections.Generic;
using RimWorld;
using Verse;

namespace OldWounds
{
    /// <summary>
    /// The actions a wound can happen during (DESIGN.md, "Action contexts"), such as an operation, exposure to cold, a
    /// ritual, a quest or a blast reaching a pawn, each with its <see cref="WoundContext"/>; and the hits the game is
    /// applying to a pawn that name who or what dealt them. A patch pushes a frame for its patient as the action starts
    /// and pops it, in a Harmony finalizer, as the action ends, whether it returned or threw. The capture takes the
    /// innermost frame for the wounded pawn. The prefix gives the finalizer a token, the frame's place counted from 1,
    /// as Harmony skips the prefix when another mod's prefix before it skips the method, but runs the finalizer, which
    /// then gets 0: nothing to pop. Frames are structs in an array, as the exposure frames are pushed for every pawn at
    /// every health interval, and a hit's for every hit: pushing and popping one allocates nothing.
    /// </summary>
    internal static class ActionContexts
    {
        internal struct Frame
        {
            public WoundContext context;
            public Pawn patient;
            public Pawn doctor;
            public SavedOperation operation;
            public bool failed;
            /// <summary>The animal whose quills they are, or the pawn performing an action.</summary>
            public Thing source;
            public Building_HoldingPlatform platform;
            public Map origin;
            public IntVec3 cell;
            public string skyfallerDef;
            /// <summary>What a blast that names its attacker came from, on its frame and on that of its hit.</summary>
            public BlastSource blast;
            public BodyPartRecord part;
            public PsychicRitualDef ritual;
            public List<Pawn> questTargets;
            /// <summary>The wound is from before the game adds it, at a time and place it doesn't say.</summary>
            public bool undated;
            /// <summary>
            /// A hit being applied to the patient, with no context of its own: the damage it deals names who or what dealt
            /// it, which damage that names no one, dealt inside it, takes (<see cref="TryFind"/>).
            /// </summary>
            public bool hit;
            public DamageInfo damage;
            /// <summary>
            /// With <see cref="hit"/>: what Combat Extended's armor let through as a blow of the hit around it, whose weapon
            /// or trap it leaves out (<see cref="CombatExtended.IsArmorBlow"/>). The damage above has them.
            /// </summary>
            public bool armorBlow;
            /// <summary>
            /// The action's own hit on the patient (<see cref="IsActionHit"/>), or, with no context, one that something else
            /// deals them inside it. An action beyond it applies to no damage dealt within.
            /// </summary>
            public bool struck;
        }

        // One stack per thread: the game adds hediffs on its main thread, but a frame must never leak to another.
        [ThreadStatic] private static Frame[] stack;
        [ThreadStatic] private static int depth;

        /// <summary>Pushes a frame and returns its token, which the finalizer gives back to <see cref="PopTo"/>.</summary>
        internal static int Push(WoundContext context, Pawn patient, Pawn doctor = null, SavedOperation operation = null, Thing source = null, BodyPartRecord part = null) =>
            Push(new Frame { context = context, patient = patient, doctor = doctor, operation = operation, source = source, part = part });

        // This frame has no patient and cannot claim wounds. Check the occupant and power only
        // when the platform deals damage, not on every tick of every platform.
        internal static int BeginPlatformAction(WoundContext context, Building_HoldingPlatform platform, Pawn performer = null) =>
            Push(new Frame { context = context, platform = platform, source = performer });

        /// <summary>
        /// Pushes a frame for a hit that names its attacker, an action's own anonymous hit, or another anonymous hit dealt
        /// inside one of those, which must not take its cause.
        /// </summary>
        internal static int PushHit(Pawn patient, DamageInfo dinfo)
        {
            // The blast's own hit names no one where the game lost the attacker (BlastSource.OnDamage).
            bool blastHit = depth > 0 && IsBlastHit(in stack[depth - 1], patient, dinfo);
            // A reconstructed EMP shell names nobody. Keep the hit until its electrical damage has been applied.
            if (blastHit || Capture.NamesAttacker(dinfo) || dinfo.Def == DamageDefOf.EMP && CombatExtended.shellHit.patient == patient)
            {
                Frame hit = new Frame { patient = patient, hit = true, damage = dinfo };
                if (blastHit)
                {
                    hit.blast = stack[depth - 1].blast;
                    hit.source = stack[depth - 1].source;
                }
                else if (CombatExtended.ArmorPatient == patient && HitOn(patient) is >= 0 and int around && CombatExtended.IsArmorBlow(stack[around].damage, dinfo))
                {
                    hit.damage = Within(stack[around].damage, dinfo);
                    hit.blast = stack[around].blast;
                    hit.source = stack[around].source;
                    hit.armorBlow = true;
                }
                return Push(hit);
            }
            // Matches allocates even when it finds nothing, so ask it only during a fishing job's last action.
            if (FishingInjury.Active && FishingInjury.Matches(patient, dinfo))
            {
                return Push(new Frame { context = WoundContext.Fishing, patient = patient, damage = dinfo, struck = true });
            }
            if (depth == 0)
            {
                return 0;
            }
            int token = PushActionHit(patient, dinfo);
            return token == 0 && InActionHit(patient) ? Push(new Frame { patient = patient, struck = true }) : token;
        }

        /// <summary>The blast's own hit, or the electrical damage CE deals inside that hit.</summary>
        private static bool IsBlastHit(in Frame caller, Pawn patient, DamageInfo dinfo) =>
            caller.blast != null && caller.patient == patient && caller.source is Explosion blast
            && (caller.hit ? CombatExtended.IsEmpBurn(caller.damage, dinfo) : dinfo.Def == blast.damType)
            && IsBy(dinfo, blast.instigator, blast.weapon);

        // The anonymous burn has no hit frame of its own. Only its enclosing EMP can identify it.
        internal static bool FromEmp(Pawn patient, DamageInfo damage) =>
            depth > 0 && stack[depth - 1].hit && stack[depth - 1].patient == patient
            && CombatExtended.IsEmpBurn(stack[depth - 1].damage, damage);

        private static bool IsBy(DamageInfo dinfo, Thing attacker, ThingDef weapon = null) =>
            dinfo.Instigator == attacker && dinfo.Weapon == weapon && dinfo.WeaponLinkedHediff == null;

        /// <summary>
        /// What the blast came from whose hit on this pawn dealt this damage, and the blast, or null: for damage of any other
        /// hit, one dealt inside the blast's among them.
        /// </summary>
        internal static BlastSource BlastOf(Pawn patient, DamageInfo dinfo, out Thing explosion)
        {
            int hit = HitOn(patient);
            explosion = hit >= 0 ? stack[hit].source : null;
            // A matching EMP burn gets its own frame. An unrelated anonymous hit must not inherit the EMP blast.
            return hit >= 0 && stack[hit].blast != null && (stack[hit].damage.Def != DamageDefOf.EMP || dinfo.Def == DamageDefOf.EMP)
                && IsBy(dinfo, stack[hit].damage.Instigator, stack[hit].damage.Weapon) ? stack[hit].blast : null;
        }

        /// <summary>The innermost hit being applied to this pawn, by its place in the stack, or -1.</summary>
        private static int HitOn(Pawn patient)
        {
            for (int i = depth - 1; i >= 0; i--)
            {
                if (stack[i].patient == patient && stack[i].hit)
                {
                    return i;
                }
            }
            return -1;
        }

        /// <summary>The contexts that apply only to the one hit the action deals.</summary>
        private static bool IsActionHit(WoundContext context) =>
            context is WoundContext.RoofCollapse or WoundContext.VoidAwakening or WoundContext.UnnaturalDarkness or WoundContext.Fishing or WoundContext.Prometheum
                or WoundContext.BioferriteExtraction or WoundContext.Electroharvester || BlastSource.IsBlast(context);

        /// <summary>Whether an action's own hit is being applied to this pawn, with no other hit inside it yet.</summary>
        private static bool InActionHit(Pawn patient)
        {
            for (int i = depth - 1; i >= 0; i--)
            {
                if (stack[i].patient == patient && (stack[i].struck || IsActionHit(stack[i].context)))
                {
                    return stack[i].context != WoundContext.None;
                }
            }
            return false;
        }

        private static int PushActionHit(Pawn patient, DamageInfo dinfo)
        {
            ref Frame caller = ref stack[depth - 1];
            // The blast's frame is pushed as it reaches the pawn, just before its hit.
            if (caller.patient == patient && !caller.struck && BlastSource.IsBlast(caller.context)
                && caller.source is Explosion blast && dinfo.Def == blast.damType)
            {
                Frame own = caller;
                own.struck = true;
                return Push(own);
            }
            // A failed relocation under a landing object also uses the collapse category.
            // Only a roof falling in this cell can start this action.
            if (caller.context == WoundContext.RoofCollapse && caller.patient == null
                && patient.Map == caller.origin && patient.Position == caller.cell && RoofHit(dinfo))
            {
                return Push(new Frame { context = WoundContext.RoofCollapse, patient = patient, struck = true });
            }
            if (dinfo.HitPart != null)
            {
                if (caller.context == WoundContext.Prometheum && caller.patient == null && caller.source == patient
                    && dinfo.Def?.defName == "Flame_Secondary" && dinfo.HitPart.depth == BodyPartDepth.Inside)
                {
                    return Push(new Frame { context = WoundContext.Prometheum, patient = patient, part = dinfo.HitPart, damage = dinfo, struck = true });
                }
                // PawnsInFaction includes carried entities. Check their map and
                // platform before the hit can drop the pawn or remove its brain.
                if (caller.context == WoundContext.VoidAwakening && caller.patient == null
                    && dinfo.Def == DamageDefOf.Burn && caller.origin != null && patient.MapHeld == caller.origin
                    && patient.IsEntity && patient.Faction == Faction.OfEntities
                    && patient.TryGetComp<CompHoldingPlatformTarget>()?.CurrentlyHeldOnPlatform != true
                    && dinfo.HitPart == patient.health.hediffSet.GetBrain())
                {
                    return Push(new Frame { context = WoundContext.VoidAwakening, patient = patient, part = dinfo.HitPart, struck = true });
                }
                return 0;
            }
            if (caller.context == WoundContext.UnnaturalDarkness && caller.patient == null && caller.source == patient
                && DarknessDamage(dinfo.Def))
            {
                return Push(new Frame { context = WoundContext.UnnaturalDarkness, patient = patient, damage = dinfo, struck = true });
            }
            // Both platform actions let the game choose the part. By AddDirect the damage
            // already names a part, so check here, before applying the hit.
            if (caller.platform == null || !PlatformDamage(caller.context, dinfo.Def)
                || caller.platform.HeldPawn != patient
                || caller.context == WoundContext.Electroharvester && !caller.platform.HasAttachedElectroharvester)
            {
                return 0;
            }
            return Push(new Frame { context = caller.context, patient = patient, source = caller.source, struck = true });
        }

        private static bool PlatformDamage(WoundContext context, DamageDef damage) =>
            context == WoundContext.BioferriteExtraction && damage == DamageDefOf.SurgicalCut
            || context == WoundContext.Electroharvester && damage == DamageDefOf.ElectricalBurn;

        internal static int PushRitual(WoundContext context, Pawn patient, BodyPartRecord part, Pawn performer = null, PsychicRitualDef ritual = null) =>
            Push(new Frame { context = context, patient = patient, part = part, source = performer, ritual = ritual });

        /// <summary>A scar a pawn the game brings back got while away.</summary>
        internal static int PushOldScar(Pawn patient, BodyPartRecord part) =>
            Push(new Frame { context = WoundContext.Scarification, patient = patient, part = part, undated = true });

        internal static int BeginVoidAwakening(Map map) => Push(new Frame { context = WoundContext.VoidAwakening, origin = map });

        internal static int BeginRoof(Map map, IntVec3 cell) =>
            Push(new Frame { context = WoundContext.RoofCollapse, origin = map, cell = cell });

        internal static int BeginDarkness(Pawn pawn) => Push(new Frame { context = WoundContext.UnnaturalDarkness, source = pawn });

        // The three kinds Hediff_DarknessExposure picks from.
        private static bool DarknessDamage(DamageDef damage) =>
            damage == DamageDefOf.Scratch || damage == DamageDefOf.Bite || damage == DamageDefOf.Cut;

        internal static int BeginTutorial() => Push(new Frame { context = WoundContext.Tutorial });

        /// <summary>
        /// Whether a wound's damage is what its hit was dealt with. Armor that takes only part of sharp damage makes it blunt
        /// before the wound is added, but never damage that ignores armor.
        /// </summary>
        private static bool AsDealt(DamageDef dealt, DamageInfo wound) => wound.Def == dealt
            || wound.Def == DamageDefOf.Blunt && !wound.IgnoreArmor && !wound.InstantPermanentInjury
                && dealt?.armorCategory != null && dealt.armorCategory == DamageArmorCategoryDefOf.Sharp;

        private static bool RoofHit(DamageInfo hit) =>
            hit.Def == DamageDefOf.Crush && hit.Category == DamageInfo.SourceCategory.Collapse;

        internal static int PushBlast(Pawn pawn, Explosion explosion, BlastSource source) =>
            Push(new Frame { context = source.Context, patient = pawn, source = explosion, skyfallerDef = source.SkyfallerDef,
                blast = source.HasAttacker ? source : null });

        // A refugee generator doesn't know its pawn yet. This outer frame has no patient and cannot claim wounds.
        // Only the two injury helpers below it can enter a frame for a particular pawn.
        internal static int BeginRescue() => Push(new Frame { context = WoundContext.FoundWounded });

        internal static int BeginQuest(List<Pawn> targets) => Push(new Frame { context = WoundContext.Quest, questTargets = targets });

        internal static int BeginCasket(Building_CryptosleepCasket casket) =>
            Push(new Frame { context = WoundContext.CasketDestroyed, source = casket, origin = casket.MapHeld });

        internal static int PushInjuries(Pawn pawn, bool downing = true)
        {
            if (depth == 0 || pawn == null)
            {
                return 0;
            }
            Frame caller = stack[depth - 1];
            if (caller.patient != null)
            {
                return 0;
            }
            if (caller.context == WoundContext.CasketDestroyed && downing
                && caller.source is Building_CryptosleepCasket casket && casket.GetDirectlyHeldThings().Contains(pawn))
            {
                return Push(new Frame { context = caller.context, patient = pawn, origin = caller.origin });
            }
            if (caller.context == WoundContext.FoundWounded && !pawn.Spawned)
            {
                return Push(WoundContext.FoundWounded, pawn);
            }
            if (caller.context == WoundContext.Tutorial && downing && pawn.HostileTo(Faction.OfPlayer))
            {
                return Push(WoundContext.Tutorial, pawn);
            }
            return caller.context == WoundContext.Quest && caller.questTargets?.Contains(pawn) == true
                ? Push(WoundContext.Quest, pawn) : 0;
        }

        private static int Push(Frame frame)
        {
            if (stack == null)
            {
                stack = new Frame[8];
            }
            else if (depth == stack.Length)
            {
                Array.Resize(ref stack, depth * 2);
            }
            stack[depth] = frame;
            return ++depth;
        }

        /// <summary>
        /// Pops the frame <see cref="Push"/> gave this token for and any pushed after it, which only a missing finalizer
        /// would leave. A token of 0 or less, from a prefix that didn't run or pushed nothing, pops nothing.
        /// </summary>
        internal static void PopTo(int token)
        {
            int index = token - 1;
            if (index < 0 || stack == null)
            {
                return;
            }
            for (int i = index; i < depth; i++)
            {
                stack[i] = default;
            }
            if (index < depth)
            {
                depth = index;
            }
        }

        /// <summary>
        /// The innermost frame for this pawn that applies to this wound, if any. A <see cref="WoundContext.Downed"/>
        /// frame applies only to the brain going missing, which the game does there in place of a death: a missing part
        /// that is a source of consciousness, as the game picks the brain, whatever a race calls it. Anything else added
        /// while the game checks whether the pawn is downed, as a part another mod removes then, belongs to the frame
        /// around it. A <see cref="WoundContext.PorcupineDefense"/> frame applies only to the quill the game adds there:
        /// its own quill def, on the core part, as the torso, with no damage. A quill another mod's patch adds there with
        /// damage of its own, elsewhere, or of its own def, even of the quill's class, is not the defense's. An exposure
        /// frame, of cold, heat, burning ground or vacuum, applies only to damage that names no attacker and no weapon, as
        /// the game's own exposure deals, and to the parts it destroys, which carry that damage: a hit another mod deals
        /// there names its attacker, and a wound added with no damage at all is not the exposure's. An operation or a
        /// metalhorror's emergence applies to a wound added with no damage and to damage that names no one, as the game's
        /// own there, neither an attacker nor a weapon; an operation also to damage naming its doctor as the attacker, as
        /// a surgical mod's may, whatever it names as the weapon. Damage naming anyone or anything else, as a trap's, a
        /// pawn's, or a weapon's with no attacker, that another mod deals there, is not the procedure's, nor the
        /// operation's around an emergence.
        /// <para>
        /// A hit frame is no context: damage that names no one, dealt to its pawn inside it, as the second hit another
        /// mod's damage deals the pawn it strikes, takes the hit's attacker, weapon and what it hit with, keeping its own
        /// kind of damage, in <paramref name="dinfo"/>; each frame around the hit then sees it as the hit's. A frame
        /// inside the hit sees it as it was dealt, as an emergence the hit sets off that wounds the host. The damage a
        /// frame inside the hit applies to, as what downed a pawn there, still becomes the hit's beyond it.
        /// </para>
        /// <para>
        /// An action known by its own hit, as a blast or an attack in unnatural darkness, applies to that hit's damage
        /// alone, not to that of another hit dealt inside it, which its own frame marks as <see cref="Frame.struck"/>.
        /// </para>
        /// </summary>
        internal static bool TryFind(Pawn patient, Hediff hediff, ref DamageInfo? dinfo, out Frame frame)
        {
            frame = default;
            bool found = false;
            bool struck = false;
            for (int i = depth - 1; i >= 0; i--)
            {
                if (stack[i].patient != patient)
                {
                    continue;
                }
                if (stack[i].hit)
                {
                    if (IsAnonymous(dinfo) || stack[i].armorBlow && dinfo.HasValue && IsBy(dinfo.Value, stack[i].damage.Instigator))
                    {
                        dinfo = Within(stack[i].damage, dinfo.Value);
                    }
                }
                else if (!found && stack[i].context != WoundContext.None && !(struck && IsActionHit(stack[i].context))
                    && MatchesAction(in stack[i], hediff, dinfo)
                    && (stack[i].context != WoundContext.Downed || IsBrainLost(hediff))
                    && (stack[i].context != WoundContext.PorcupineDefense || IsDefenseQuill(patient, hediff, dinfo))
                    && (!IsExposure(stack[i].context) || IsAnonymous(dinfo))
                    && (!IsProcedure(stack[i].context) || IsProcedureDamage(dinfo, stack[i].context, stack[i].doctor)))
                {
                    frame = stack[i];
                    found = true;
                }
                struck |= stack[i].struck;
            }
            return found;
        }

        private static bool MatchesAction(in Frame frame, Hediff hediff, DamageInfo? dinfo)
        {
            switch (frame.context)
            {
                case WoundContext.Prometheum:
                    return IsAnonymous(dinfo) && dinfo.Value.Def == frame.damage.Def && dinfo.Value.HitPart == frame.part;
                case WoundContext.RoofCollapse:
                    return IsAnonymous(dinfo) && RoofHit(dinfo.Value);
                case WoundContext.UnnaturalDarkness:
                case WoundContext.Fishing:
                    return IsAnonymous(dinfo) && AsDealt(frame.damage.Def, dinfo.Value);
                case WoundContext.Lightning:
                case WoundContext.ShortCircuit:
                case WoundContext.BatteryExplosion:
                case WoundContext.SkyfallerImpact:
                case WoundContext.DeathExplosion:
                    return IsAnonymous(dinfo) && frame.source is Explosion explosion && AsDealt(explosion.damType, dinfo.Value);
                case WoundContext.CorpseEaten:
                    return DirectLoss(hediff, dinfo, HediffDefOf.Bite);
                case WoundContext.HarbingerTree:
                    return HediffDefOf.Digested != null && DirectLoss(hediff, dinfo, HediffDefOf.Digested);
                case WoundContext.SkullExtraction:
                    return DirectLoss(hediff, dinfo) && hediff.Part.def == BodyPartDefOf.Head;
                case WoundContext.Luciferium:
                    return DirectLoss(hediff, dinfo) && frame.patient.Dead && hediff.Part == frame.part;
                case WoundContext.PowerCellDepleted:
                    return DirectLoss(hediff, dinfo) && hediff.Part.def.tags.Contains(BodyPartTagDefOf.BloodPumpingSource);
                case WoundContext.DeathAcidifier:
                    // A burn that uses up the last of a part's health leaves a missing
                    // part in its place. AddDirect supplies the burn as its last injury.
                    return !dinfo.HasValue && hediff?.Part != null && InjuryOf(hediff)?.defName == "ChemicalBurn";
                case WoundContext.Ripscanner:
                    return BrainHit(frame, hediff, dinfo, DamageDefOf.ExecutionCut) && !dinfo.Value.AllowDamagePropagation;
                case WoundContext.VoidAwakening:
                    return BrainHit(frame, hediff, dinfo, DamageDefOf.Burn);
                case WoundContext.BioferriteExtraction:
                case WoundContext.Electroharvester:
                    return IsAnonymous(dinfo) && PlatformDamage(frame.context, dinfo.Value.Def);
                case WoundContext.OrganDecay:
                    if (hediff?.Part != frame.part)
                    {
                        return false;
                    }
                    // The game damages a living pawn's organ. On a body it adds the decayed organ itself, with no damage.
                    return frame.patient.Dead
                        ? !dinfo.HasValue && InjuryOf(hediff) == HediffDefOf.Decayed
                        : hediff is Hediff_MissingPart && IsAnonymous(dinfo) && dinfo.Value.HitPart == frame.part
                            && !dinfo.Value.AllowDamagePropagation && dinfo.Value.Def?.defName == "Decayed";
                case WoundContext.Blinding:
                    return IsAnonymous(dinfo) && dinfo.Value.Def == DamageDefOf.SurgicalCut
                        && hediff?.Part?.def == BodyPartDefOf.Eye && dinfo.Value.HitPart == hediff.Part;
                case WoundContext.Scarification:
                    return !dinfo.HasValue && hediff?.def == HediffDefOf.Scarification && hediff.Part == frame.part;
                case WoundContext.PsychicRitual:
                    return IsAnonymous(dinfo) && dinfo.Value.Def == DamageDefOf.Psychic && frame.part != null
                        && hediff?.Part == frame.part && dinfo.Value.HitPart == frame.part;
                case WoundContext.FoundWounded:
                case WoundContext.Quest:
                case WoundContext.CasketDestroyed:
                case WoundContext.Tutorial:
                    return IsAnonymous(dinfo) && !dinfo.Value.AllowDamagePropagation && dinfo.Value.HitPart != null;
                default:
                    return true;
            }
        }

        /// <summary>
        /// Damage dealt inside a hit, as that hit's: the hit's attacker, weapon, what it hit with and the weapon's
        /// quality, with the damage's own kind, amount and part.
        /// </summary>
        private static DamageInfo Within(DamageInfo hit, DamageInfo inner)
        {
            DamageInfo within = hit;
            within.Def = inner.Def;
            within.SetAmount(inner.Amount);
            within.SetHitPart(inner.HitPart);
            return within;
        }

        // A missing part keeps the injury that used up the last of its health.
        private static HediffDef InjuryOf(Hediff hediff) =>
            hediff is Hediff_Injury ? hediff.def : (hediff as Hediff_MissingPart)?.lastInjury;

        private static bool DirectLoss(Hediff hediff, DamageInfo? dinfo, HediffDef injury = null) =>
            !dinfo.HasValue && hediff is Hediff_MissingPart lost && lost.def == HediffDefOf.MissingBodyPart
            && lost.Part != null && lost.lastInjury == injury;

        private static bool BrainHit(in Frame frame, Hediff hediff, DamageInfo? dinfo, DamageDef kind) =>
            IsAnonymous(dinfo) && dinfo.Value.Def == kind && frame.part != null
            && dinfo.Value.HitPart == frame.part && hediff?.Part == frame.part;

        private static bool IsDefenseQuill(Pawn patient, Hediff hediff, DamageInfo? dinfo) =>
            hediff != null && HediffDefOf.PorcupineQuill != null && hediff.def == HediffDefOf.PorcupineQuill && !dinfo.HasValue && hediff.Part != null && hediff.Part == patient.RaceProps?.body?.corePart;

        private static bool IsExposure(WoundContext context) =>
            context == WoundContext.Cold || context == WoundContext.Heat || context == WoundContext.BurningGround || context == WoundContext.Vacuum;

        private static bool IsAnonymous(DamageInfo? dinfo) => dinfo.HasValue && !Capture.NamesAttacker(dinfo.Value);

        private static bool IsProcedure(WoundContext context) => context == WoundContext.Operation || context == WoundContext.Emergence;

        private static bool IsProcedureDamage(DamageInfo? dinfo, WoundContext context, Pawn doctor) =>
            !dinfo.HasValue || !Capture.NamesAttacker(dinfo.Value)
            || context == WoundContext.Operation && doctor != null && dinfo.Value.Instigator == doctor;

        private static bool IsBrainLost(Hediff hediff) =>
            hediff is Hediff_MissingPart && hediff.Part?.def.tags?.Contains(BodyPartTagDefOf.ConsciousnessSource) == true;

        /// <summary>The innermost operation under way on this patient, or null for none.</summary>
        internal static SavedOperation Operation(Pawn patient)
        {
            for (int i = depth - 1; i >= 0; i--)
            {
                if (stack[i].patient == patient && stack[i].context == WoundContext.Operation)
                {
                    return stack[i].operation;
                }
            }
            return null;
        }

        /// <summary>Marks the innermost operation on this patient as failed, for the injuries its failure adds.</summary>
        internal static void MarkFailed(Pawn patient)
        {
            for (int i = depth - 1; i >= 0; i--)
            {
                if (stack[i].patient == patient && stack[i].context == WoundContext.Operation)
                {
                    stack[i].failed = true;
                    return;
                }
            }
        }

        internal static int Depth => depth;
    }
}
