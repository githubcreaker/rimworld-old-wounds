using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using Verse;

namespace OldWounds
{
    /// <summary>How a cause is known (DESIGN.md, principle 2).</summary>
    public enum Evidence
    {
        /// <summary>From the damage itself: its attacker, weapon and kind.</summary>
        Observed,
        /// <summary>From an action the wound happened during, such as an operation or exposure to cold.</summary>
        Contextual,
        /// <summary>The pawn already had it when made, found or brought back. Where and when it happened is unknown.</summary>
        PreExisting,
        /// <summary>The wound was added with nothing that says why.</summary>
        Unrecorded,
        /// <summary>
        /// The condition was hidden from the player when it was added. Nothing is recorded or shown for it, and the
        /// marker keeps the display from falling back to the game's own fields, which could date the hidden onset.
        /// </summary>
        Hidden,
        /// <summary>
        /// The wound was there before the mod was, so nothing is known of its cause: the display falls back to the
        /// game's own fields, as for a wound with no cause. Later injuries merged into it are recorded. A lost part whose
        /// condition the game has replaced since has this with none (<see cref="LostParts"/>).
        /// </summary>
        BeforeMod,
        /// <summary>A visible condition could destroy this part at the time it was lost. The cause is uncertain.</summary>
        Inferred,
    }

    /// <summary>The action a wound happened during, where it wasn't plain damage.</summary>
    public enum WoundContext
    {
        None,
        Operation,
        Cold,
        Heat,
        BurningGround,
        Vacuum,
        /// <summary>A metalhorror bursting out of its host (Anomaly), during an operation or not.</summary>
        Emergence,
        /// <summary>
        /// The brain the game destroyed as the pawn was downed, as it does to a pawn that can't die otherwise. The
        /// attacker fields say what downed them.
        /// </summary>
        Downed,
        /// <summary>
        /// A quill a porcupine's defense left in a pawn it took damage from (Odyssey), who may not have been near it, as
        /// with a fire they started. The weapon fields name the animal's race, whose quills they are, unless it was
        /// hidden from the player then: <see cref="unseen"/>, with no race.
        /// </summary>
        PorcupineDefense,
        Blinding,
        Scarification,
        FoundWounded,
        Quest,
        Disease,
        PsychicRitual,
        BioferriteExtraction,
        Electroharvester,
        OrganDecay,
        CasketDestroyed,
        Fishing,
        CorpseEaten,
        Luciferium,
        SkullExtraction,
        Ripscanner,
        PowerCellDepleted,
        DeathAcidifier,
        HarbingerTree,
        VoidAwakening,
        RoofCollapse,
        Lightning,
        ShortCircuit,
        BatteryExplosion,
        SkyfallerImpact,
        /// <summary>The wound on a lost body part that grew back (Anomaly).</summary>
        Regrowth,
        /// <summary>A blast from the scenario rule that characters explode on death.</summary>
        DeathExplosion,
        UnnaturalDarkness,
        /// <summary>The tutorial downed the raider to end its fight.</summary>
        Tutorial,
        /// <summary>Combat Extended replays shelling from before the map existed.</summary>
        EarlierShelling,
        /// <summary>A mechanoid burning inside while soaked in prometheum.</summary>
        Prometheum,
    }

    /// <summary>
    /// What caused one wound, kept with the wound itself (see <see cref="WoundCauses"/>). Everything is a copy taken when
    /// the wound happened: names and labels as text, and defs by their <c>defName</c> with the label beside it, so the cause
    /// still reads the same after the attacker is gone or a mod that added a weapon is removed. Saved inside the hediff's
    /// own save node, as the child node <c>oldWounds</c>.
    /// </summary>
    public class WoundCause
    {
        private const int CurrentVersion = 1;

        internal Evidence evidence = Evidence.Unrecorded;
        internal WoundContext context = WoundContext.None;
        internal string? contextDef;
        internal string? contextLabel;
        internal string? performer;
        internal bool performerNamed;
        internal SavedLabel? performerIs;

        // When: the game tick, the absolute tick and the longitude of the place, for the date there, and the pawn's
        // biological age. tick is -1 where unknown.
        internal int tick = -1;
        internal long absTick = -1;
        internal bool hasLongitude;
        internal float longitude;
        internal int age = -1;

        // Where: the place's name, and its world tile as PlanetTile writes it ("tile,layer").
        internal string? place;
        internal string? tile;

        // Who: `attacker` is its name, "Vex", or the number the game gives a colony's animal, "Warg 3", and null for one
        // with neither, as a wild animal or a turret. `attackerNamed`: a name, not a number. `attackerIs`: what it was,
        // "warg" or "pirate gunner", with no article, which is for the translation to add. `attackerFaction`: its faction's
        // name then. `unseen`: the player couldn't see it, and nothing else about it is kept.
        internal string? attacker;
        internal bool attackerNamed;
        internal SavedLabel? attackerIs;
        internal string? attackerFaction;
        internal bool unseen;

        // With what: a weapon def and its quality (-1 where it has none), or what a natural attack used. `bodyWeapon` is
        // the label of the attacker's own weapon as it was then: an implant's, as a power claw, whose def is
        // `bodyWeaponHediff`; a tool's, as teeth, which the game itself keeps only as text; or, with no tool, a body
        // part group's, whose def is `bodyWeaponGroup`. Where its def is still loaded, the def's label is shown, in the
        // game's language now.
        internal string? weaponDef;
        internal string? weaponLabel;
        internal int quality = -1;
        internal string? bodyWeapon;
        internal string? bodyWeaponHediff;
        internal string? bodyWeaponGroup;
        internal string? damageDef;
        internal string? damageLabel;

        // A blast that names its attacker, but not where it came from (BlastSource). `explodedIs`: the thing that exploded,
        // as an IED trap the attacker stepped on. `blastWeapon`: the weapon above is one the damage left out, as a hellcat
        // rifle's burner, so that neither the wound's label nor the game's sentence names it.
        internal SavedLabel? explodedIs;
        internal bool blastWeapon;

        // Who or what dealt it, by the game's ID for the attacker, doctor, animal or explosion.
        // -1 for none. Never saved or shown. It tells apart, within the moment, two sources the cause line
        // describes the same, as two mini-turrets or two fires (SameEventAs).
        internal int sourceId = -1;

        // The event this cause records, by the game's ID for the injury that began it, or the ID a wound given a later
        // piece of it noted (Capture.AfterAdd); -1 where unknown. Never saved, as `sourceId`: an event's pieces all
        // come within the moment it happens. Its noted ID is saved, in `sharedMerges`.
        internal int eventId = -1;

        // An operation: as the bill named it, who did it, and whether it failed. For an emergence, the operation it
        // happened during. The doctor's fields are as the attacker's: a name, "Mara", or a number, "Paramedic 1", or null;
        // whether it is a name; and what they were, "paramedic". `doctorNamed` is true when not saved: before it was, every
        // doctor was taken for a name.
        internal SavedOperation? operation;
        internal string? doctor;
        internal bool doctorNamed = true;
        internal SavedLabel? doctorIs;
        internal bool failed;

        // Burning ground: the terrain.
        internal string? terrainDef;
        internal string? terrainLabel;

        // Later injuries the game merged into this wound: how many, and the cause of the latest. `sharedMerges`: the
        // events that merged into another wound too, as one can where another mod keeps two wounds on a part apart, each
        // by one ID, the game's for an injury of it (`eventId`), so that where duplication merges the two wounds' copies,
        // each counts once (CombineCopies). Null for none, as for nearly every wound, and saved only when there are some.
        internal int merges;
        internal WoundCause? last;
        internal List<int>? sharedMerges;

        // The cause line and the date, built once per language: neither changes. The elapsed time does, so it isn't kept.
        // `cachedNames`: whether the cause line has its names highlighted, which the settings can change. `cachedQuality`:
        // the weapon quality's label it was built with, which a mod can recolor. `cachedLabelNames`: whether the wound's
        // label named the weapon then, which leaves it out of the line.
        internal string? cachedDescription;
        internal string? cachedDate;
        internal LoadedLanguage? cachedLanguage;
        internal bool cachedNames;
        internal string? cachedQuality;
        internal bool cachedLabelNames;

        public Evidence Evidence => evidence;

        public WoundContext Context => context;

        /// <summary>The disease, psychic ritual, fishing outcome or recognized incoming object's <c>defName</c>, where known.</summary>
        public string? ContextDef => contextDef;

        /// <summary>Who ate a body part, extracted a skull or bioferrite, blinded or scarified a pawn, if known and visible.</summary>
        public string? Performer => performer ?? performerIs?.Now;

        /// <summary>Whether <see cref="Performer"/> is a pawn's name; false for no performer.</summary>
        public bool PerformerNamed => performerNamed && performer != null;

        /// <summary>The game tick the wound happened at, or -1 where that isn't known.</summary>
        public int Tick => tick;

        /// <summary>The attacker's name or number, or what it was where it had neither, "warg"; null for none.</summary>
        public string? Attacker => attacker ?? attackerIs?.Now;

        /// <summary>Whether <see cref="Attacker"/> is a pawn's name.</summary>
        public bool AttackerNamed => attackerNamed;

        public bool Unseen => unseen;

        public string? WeaponDef => weaponDef;

        /// <summary>
        /// What exploded, such as "IED trap", when someone set it off or the game lost the attacker on reload.
        /// Null while <see cref="Attacker"/> already names the explosive, and for other wounds.
        /// </summary>
        public string? Exploded => explodedIs?.Now;

        /// <summary>The operation in the current language when possible, otherwise the bill's original wording.</summary>
        public string? Operation => operation?.Now;

        /// <summary>The doctor's name or number, or what they were where they had neither; null for none.</summary>
        public string? Doctor => doctor ?? doctorIs?.Now;

        /// <summary>Whether <see cref="Doctor"/> is a pawn's name; false for no doctor.</summary>
        public bool DoctorNamed => doctorNamed && doctor != null;

        public bool Failed => failed;

        public string? Place => place;

        public int Merges => merges;

        public WoundCause? Last => last;

        internal static WoundCause HiddenMarker() => new WoundCause { evidence = Evidence.Hidden };

        internal static WoundCause BeforeModMarker() => new WoundCause { evidence = Evidence.BeforeMod };

        /// <summary>
        /// The same cause as its own object, for a copy of the wound, as on a duplicated pawn: its time, place and
        /// merges, and the latest merged cause copied too, so later merges into one wound leave the other alone.
        /// </summary>
        internal WoundCause Copy()
        {
            WoundCause copy = (WoundCause)MemberwiseClone();
            copy.last = last?.Copy();
            copy.sharedMerges = sharedMerges == null ? null : new List<int>(sharedMerges);
            copy.cachedDescription = null;
            copy.cachedDate = null;
            copy.cachedLanguage = null;
            copy.cachedQuality = null;
            return copy;
        }

        /// <summary>
        /// Whether this cause knows when its own event happened: not for a wound from before the mod or one made with the
        /// pawn, which came before anything recorded of the pawn, nor for one added hidden.
        /// </summary>
        internal bool OwnRecorded => evidence != Evidence.BeforeMod && evidence != Evidence.PreExisting && evidence != Evidence.Hidden;

        /// <summary>
        /// Whether this cause and another tell of the same event: both recorded at the same moment, from the same source,
        /// with all that the cause line and the date would show the same. Several injuries from one event can merge into one
        /// wound, as the pieces of a blast that land on one part do (DamageWorker_AddInjury splits an explosion's damage
        /// between parts, and a part can be picked twice), or the crush wounds a failed operation leaves on one organ
        /// (HealthUtility.GiveRandomSurgeryInjuries can pick one part twice).
        /// </summary>
        internal bool SameEventAs(WoundCause? other) =>
            other != null && OwnRecorded && other.OwnRecorded && absTick == other.absTick && tick == other.tick
            && sourceId == other.sourceId && evidence == other.evidence && context == other.context && damageDef == other.damageDef
            && attacker == other.attacker && attackerNamed == other.attackerNamed && SavedLabel.Same(attackerIs, other.attackerIs)
            && attackerFaction == other.attackerFaction
            && unseen == other.unseen && weaponDef == other.weaponDef && quality == other.quality && bodyWeapon == other.bodyWeapon
            && bodyWeaponHediff == other.bodyWeaponHediff && bodyWeaponGroup == other.bodyWeaponGroup
            && SavedLabel.Same(explodedIs, other.explodedIs) && blastWeapon == other.blastWeapon
            && operation == other.operation && doctor == other.doctor && doctorNamed == other.doctorNamed
            && SavedLabel.Same(doctorIs, other.doctorIs) && failed == other.failed
            && terrainDef == other.terrainDef && contextDef == other.contextDef
            && performer == other.performer && performerNamed == other.performerNamed && SavedLabel.Same(performerIs, other.performerIs);

        /// <summary>The events this cause recorded: its own, if it knows it, and its merges.</summary>
        internal int RecordedEvents => (OwnRecorded ? 1 : 0) + merges;

        /// <summary>
        /// The cause of two copied wounds that merge, as when duplication merges wounds the original kept apart, such as
        /// two burns on a part, one tended (Hediff_Injury.TryMergeWith; Hediff.CopyFrom doesn't copy tending). Unlike a
        /// new injury (<see cref="AddMerge"/>), each may hold several events, and the order the game copies them in, the
        /// pawn's list, which another mod could reorder, says nothing of which came first. So by time: the earlier
        /// wound's cause is the first, with one from before the mod or made with the pawn before anything recorded; all
        /// the other's recorded events are its merges; and the latest of all their events is shown. Of one from before
        /// the mod and one made with the pawn, the one made with the pawn: it is recorded only as the pawn is made with
        /// the mod there, so a wound with no cause came later. An injury that merged into both, before they were copied,
        /// counts once. Returns the cause the merged wound keeps, one of the two.
        /// </summary>
        internal static WoundCause CombineCopies(WoundCause kept, WoundCause copy)
        {
            WoundCause first = kept;
            WoundCause other = copy;
            if (copy.OwnRecorded ? kept.OwnRecorded && copy.tick < kept.tick
                : kept.OwnRecorded || copy.evidence == Evidence.PreExisting && kept.evidence != Evidence.PreExisting)
            {
                first = copy;
                other = kept;
            }
            int events = other.RecordedEvents - SharedWith(first, other);
            if (events == 0)
            {
                return first;
            }
            if (other.sharedMerges != null)
            {
                foreach (int id in other.sharedMerges)
                {
                    first.NoteShared(id);
                }
            }
            WoundCause? newest = Later(first.last, Later(other.last, other.OwnRecorded ? other : null));
            // Now one of the merges, if not dropped: as a merge, it holds none of its own.
            other.merges = 0;
            other.last = null;
            other.sharedMerges = null;
            first.merges += events;
            first.last = newest;
            first.cachedLanguage = null;
            return first;
        }

        private static WoundCause? Later(WoundCause? a, WoundCause? b) => a == null ? b : b == null || b.tick <= a.tick ? a : b;

        /// <summary>How many of the events merged into <paramref name="b"/> merged into <paramref name="a"/> too.</summary>
        private static int SharedWith(WoundCause a, WoundCause b)
        {
            if (a.sharedMerges == null || b.sharedMerges == null)
            {
                return 0;
            }
            int shared = 0;
            foreach (int id in b.sharedMerges)
            {
                if (a.sharedMerges.Contains(id))
                {
                    shared++;
                }
            }
            return shared;
        }

        /// <summary>
        /// Notes that the event with this ID, merged into this wound, merged into another wound too. An event whose injury
        /// the game didn't make, with no ID, can't be told from another, so it isn't noted.
        /// </summary>
        internal void NoteShared(int id)
        {
            if (id < 0)
            {
                return;
            }
            if (sharedMerges == null)
            {
                sharedMerges = new List<int>(1);
            }
            if (!sharedMerges.Contains(id))
            {
                sharedMerges.Add(id);
            }
        }

        /// <summary>
        /// Gives the events with any of the IDs <paramref name="from"/> the ID <paramref name="to"/>: the cause's own
        /// event, that of its latest merge, and those noted as shared, each noted once. They are one event
        /// (Capture.AfterAdd).
        /// </summary>
        internal void RenameEvent(List<int> from, int to)
        {
            if (from.Contains(eventId))
            {
                eventId = to;
            }
            if (last != null && from.Contains(last.eventId))
            {
                last.eventId = to;
            }
            if (sharedMerges != null && sharedMerges.RemoveAll(from.Contains) > 0)
            {
                NoteShared(to);
            }
        }

        [MemberNotNull(nameof(last))]
        internal void AddMerge(WoundCause cause)
        {
            merges++;
            cause.merges = 0;
            cause.last = null;
            cause.sharedMerges = null;
            last = cause;
            cachedLanguage = null;
        }

        /// <summary>Reads or writes the cause in the current save node, as the game's own ExposeData methods do.</summary>
        internal void ExposeData()
        {
            int version = CurrentVersion;
            Scribe_Values.Look(ref version, "v");
            // The default here is Observed, not the field's Unrecorded: the most common kind is left out of the save, and
            // every save since the first relies on that. Changing it needs a new version.
            Scribe_Values.Look(ref evidence, "evidence");
            Scribe_Values.Look(ref context, "context");
            Scribe_Values.Look(ref contextDef, "contextDef");
            Scribe_Values.Look(ref contextLabel, "contextLabel");
            Scribe_Values.Look(ref performer, "performer");
            Scribe_Values.Look(ref performerNamed, "performerNamed");
            SavedLabel.Look(ref performerIs, "performerIs");
            Scribe_Values.Look(ref tick, "tick", -1);
            Scribe_Values.Look(ref absTick, "absTick", -1);
            Scribe_Values.Look(ref hasLongitude, "hasLongitude");
            Scribe_Values.Look(ref longitude, "longitude");
            Scribe_Values.Look(ref age, "age", -1);
            Scribe_Values.Look(ref place, "place");
            Scribe_Values.Look(ref tile, "tile");
            Scribe_Values.Look(ref attacker, "attacker");
            Scribe_Values.Look(ref attackerNamed, "attackerNamed");
            SavedLabel.Look(ref attackerIs, "attackerIs");
            Scribe_Values.Look(ref attackerFaction, "attackerFaction");
            if (Scribe.mode == LoadSaveMode.LoadingVars && attackerIs == null && attackerFaction == null)
            {
                // From before the attacker's kind was saved by itself: its kind and faction as one text, which reads the same
                // in the faction's place. An attacker or a doctor without a name was saved with its article then, "a warg",
                // and reads as it is.
                Scribe_Values.Look(ref attackerFaction, "attackerDetails");
            }
            Scribe_Values.Look(ref unseen, "unseen");
            Scribe_Values.Look(ref weaponDef, "weaponDef");
            Scribe_Values.Look(ref weaponLabel, "weaponLabel");
            Scribe_Values.Look(ref quality, "quality", -1);
            Scribe_Values.Look(ref bodyWeapon, "bodyWeapon");
            Scribe_Values.Look(ref bodyWeaponHediff, "bodyWeaponHediff");
            Scribe_Values.Look(ref bodyWeaponGroup, "bodyWeaponGroup");
            Scribe_Values.Look(ref damageDef, "damageDef");
            Scribe_Values.Look(ref damageLabel, "damageLabel");
            SavedLabel.Look(ref explodedIs, "explodedIs");
            Scribe_Values.Look(ref blastWeapon, "blastWeapon");
            SavedOperation.Look(ref operation);
            Scribe_Values.Look(ref doctor, "doctor");
            Scribe_Values.Look(ref doctorNamed, "doctorNamed", true);
            SavedLabel.Look(ref doctorIs, "doctorIs");
            Scribe_Values.Look(ref failed, "failed");
            Scribe_Values.Look(ref terrainDef, "terrainDef");
            Scribe_Values.Look(ref terrainLabel, "terrainLabel");
            Scribe_Values.Look(ref merges, "merges");
            if (Scribe.mode != LoadSaveMode.Saving || sharedMerges != null && sharedMerges.Count > 0)
            {
                Scribe_Collections.Look(ref sharedMerges, "sharedMerges", LookMode.Value);
            }
            // The latest merged cause, in a node of its own, written only when there is one.
            if (Scribe.mode != LoadSaveMode.Saving || last != null)
            {
                if (Scribe.EnterNode("last"))
                {
                    try
                    {
                        if (Scribe.mode == LoadSaveMode.LoadingVars)
                        {
                            last = new WoundCause();
                        }
                        last?.ExposeData();
                    }
                    finally
                    {
                        Scribe.ExitNode();
                    }
                }
            }
        }
    }
}
