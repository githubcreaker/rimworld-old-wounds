using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;
using RimWorld;
using RimWorld.Planet;
using UnityEngine;
using Verse;

namespace OldWounds
{
    /// <summary>
    /// Records a wound's cause as the game adds it (DESIGN.md, section 4.4), from the postfix on
    /// <see cref="HediffSet.AddDirect"/>, which every normal addition passes through.
    /// </summary>
    internal static class Capture
    {
        /// <summary>The call sites a dev-mode message has named already, so each is named once.</summary>
        private static readonly HashSet<string> reportedSites = new HashSet<string>();

        /// <summary>
        /// The wounds that get a cause: injuries, temporary or permanent (vacuum burns among them), missing parts, and
        /// Odyssey's porcupine quills, which don't heal on their own and usually take surgery to remove. Not implants,
        /// prosthetics, psylinks, diseases, drugs or pregnancies, nor any of those of a kind the game doesn't count as bad
        /// (<see cref="HediffDef.isBad"/>), as the injury another mod puts on a part growing back, which no one dealt.
        /// </summary>
        internal static bool Eligible(Hediff hediff) => hediff != null && EligibleClass(hediff.GetType()) && (hediff.def == null || hediff.def.isBad);

        /// <summary>
        /// Whether conditions of this def get a cause, as <see cref="Eligible"/> decides it for one: the game makes each
        /// condition of a def as its <see cref="HediffDef.hediffClass"/>. The in-game tests read every def's handling
        /// through it, so the two can't differ.
        /// </summary>
        internal static bool EligibleDef(HediffDef def) => def != null && EligibleClass(def.hediffClass) && def.isBad;

        /// <summary>Whether conditions of this class can get a cause: injuries, missing parts and quills.</summary>
        private static bool EligibleClass(Type hediffClass) => hediffClass != null && (typeof(Hediff_Injury).IsAssignableFrom(hediffClass)
            || typeof(Hediff_MissingPart).IsAssignableFrom(hediffClass) || typeof(Hediff_PorcupineQuill).IsAssignableFrom(hediffClass));

        // The game replaces its defs on a language change. Keep the result only as long as the def itself lives.
        private sealed record Visibility(bool CanBeHidden);
        private static readonly ConditionalWeakTable<HediffDef, Visibility> visibility = new();

        /// <summary>
        /// Whether a condition that isn't a wound gets the game's sentence (section 4.5): one that is visible, has a
        /// sentence and can never be hidden. A condition that can be hidden may have been when the sentence was written,
        /// and nothing is saved for these to tell, so a sentence naming a hidden source would reveal it once the
        /// condition shows (section 4.6).
        /// </summary>
        internal static bool ShowsSentence(Hediff hediff) =>
            hediff.Visible && !string.IsNullOrWhiteSpace(hediff.combatLogText) && hediff.def != null && !CanBeHidden(hediff.def);

        /// <summary>
        /// Whether a condition of this def can be hidden, as the game decides it: a stage that doesn't make it visible, a
        /// class that overrides <see cref="Hediff.Visible"/> beyond <see cref="HediffWithComps"/>, or a comp that
        /// overrides <see cref="HediffComp.CompDisallowVisible"/>. None of the game's conditions with a sentence can. Read
        /// from the def, once: a comp that hides a condition added to it at runtime, a def another mod changes after this
        /// first reads it, or a patch on Visible is not seen (DESIGN.md, section 4.6, item 6).
        /// </summary>
        internal static bool CanBeHidden(HediffDef def) => visibility.GetValue(def, InspectVisibility).CanBeHidden;

        private static Visibility InspectVisibility(HediffDef def)
        {
            bool hidden = false;
            if (def.stages != null)
            {
                foreach (HediffStage stage in def.stages)
                {
                    hidden |= stage != null && !stage.becomeVisible;
                }
            }
            try
            {
                Type? visibleBy = def.hediffClass?.GetProperty(nameof(Hediff.Visible), Type.EmptyTypes)?.GetGetMethod()?.DeclaringType;
                hidden |= visibleBy != typeof(Hediff) && visibleBy != typeof(HediffWithComps);
                if (def.comps != null)
                {
                    foreach (HediffCompProperties comp in def.comps)
                    {
                        Type? disallowBy = comp?.compClass?.GetMethod(nameof(HediffComp.CompDisallowVisible), Type.EmptyTypes)?.DeclaringType;
                        hidden |= comp?.compClass != null && disallowBy != typeof(HediffComp);
                    }
                }
            }
            catch (Exception)
            {
                // A class reflection can't read, as one that hides Visible with a new property: assume it can hide.
                hidden = true;
            }
            return new Visibility(hidden);
        }

        // MissingPart.PostAdd removes the condition. Take only an unambiguous, visible candidate on this
        // exact part before then. A current stage can explain a loss but cannot prove what removed the part.
        internal static HediffDef? PossibleDisease(HediffSet set, BodyPartRecord part)
        {
            HediffDef? candidate = null;
            foreach (Hediff h in set.hediffs)
            {
                if (h.Part != part || h.CurStage?.destroyPart != true || !h.Visible)
                {
                    continue;
                }
                if (candidate != null)
                {
                    return null;
                }
                candidate = h.def;
            }
            return candidate;
        }

        /// <summary>
        /// After <see cref="HediffSet.AddDirect"/>: records the cause of the hediff it added. <paramref name="earlier"/> are
        /// what was known of the parts already missing under a part being lost (<see cref="LostParts"/>).
        /// </summary>
        internal static void AfterAdd(HediffSet set, Hediff hediff, DamageInfo? dinfo, HediffDef? disease = null,
            List<LostParts.EarlierLoss>? earlier = null)
        {
            if (hediff == null || !Eligible(hediff))
            {
                return;
            }
            Pawn pawn = set.pawn;
            if (pawn == null)
            {
                return;
            }
            // A copy of a wound, as on a pawn Anomaly duplicates: the source's cause, with its own date and place, not
            // one dated now; and none if the source had none, as a wound from before the mod.
            bool isCopy = WoundCauses.TakeCopy(hediff, out WoundCause? copiedCause, out var copiedUnder);
            // Merged into a wound the pawn had: that wound keeps its first cause and gains this one as the latest. A
            // merge while the pawn is being made is part of the old wound, so it isn't counted. Nor is one where either
            // wound is hidden (section 4.6): the visible wound's tooltip would tell of the hidden one. Where it merged
            // into more than one, each gets it, as its own copy, and notes it as shared, by an ID for its event.
            if (WoundCauses.TakeMerge(hediff, out List<Hediff>? receivers))
            {
                if (!hediff.Visible)
                {
                    return;
                }
                WoundCause? latest = null;
                // The wounds given it, each with the cause it keeps and the event of its own that this is part of, if any.
                List<(WoundCause first, WoundCause? sameEvent)>? given = null;
                foreach (Hediff receiver in receivers)
                {
                    if (!receiver.Visible || !set.hediffs.Contains(receiver))
                    {
                        continue;
                    }
                    WoundCauses.TryGet(receiver, out WoundCause? first);
                    if (first?.evidence == Evidence.Hidden)
                    {
                        continue;
                    }
                    // A copy that merges, as duplication can merge wounds the original kept apart: the two histories are
                    // combined by time. A copy of a wound from before the mod has no cause, but is one all the same. Into
                    // a wound with no cause, only a copy that knows more: one with events, or one the pawn was made with,
                    // which comes first whichever the game copies first.
                    if (isCopy)
                    {
                        WoundCause copy = copiedCause?.Copy() ?? WoundCause.BeforeModMarker();
                        if (copy.evidence != Evidence.Hidden && (first != null || copy.evidence == Evidence.PreExisting || copy.RecordedEvents > 0))
                        {
                            WoundCauses.Set(receiver, WoundCause.CombineCopies(first ?? WoundCause.BeforeModMarker(), copy));
                        }
                        continue;
                    }
                    latest = latest ?? Record(pawn, hediff, dinfo, report: false);
                    if (latest == null || latest.evidence == Evidence.PreExisting || latest.evidence == Evidence.Hidden)
                    {
                        return;
                    }
                    // The same event as the wound's latest, at the same moment from the same source, as the pieces of one
                    // blast that land on one part, or two crush wounds a failed operation leaves on one organ: it didn't
                    // make the wound worse since, and is no event of its own. Not for a quill, which is counted as one.
                    WoundCause? previous = first?.merges > 0 ? first.last : first;
                    WoundCause? sameEvent = first != null && !(receiver is Hediff_PorcupineQuill) && latest.SameEventAs(previous) ? previous : null;
                    // A wound from before the mod has no cause to add to: it gets one that knows nothing of the wound
                    // itself, only of what merges into it from now on (section 4.7).
                    if (first == null)
                    {
                        first = WoundCause.BeforeModMarker();
                        WoundCauses.Set(receiver, first);
                    }
                    (given ??= new List<(WoundCause, WoundCause?)>()).Add((first, sameEvent));
                }
                if (given == null || latest == null)
                {
                    return;
                }
                // One ID for the event this injury is part of, which every wound given it notes where it merged into more
                // than one: the ID of a wound's event it is part of already, else the injury's own. The events it is part
                // of all take that one, so that each event is noted once, however many pieces it came in, and duplication,
                // merging the wounds' copies, counts it once (WoundCause.CombineCopies).
                int eventId = hediff.loadID;
                foreach ((WoundCause _, WoundCause? sameEvent) in given)
                {
                    if (sameEvent != null && sameEvent.eventId >= 0)
                    {
                        eventId = sameEvent.eventId;
                        break;
                    }
                }
                // The event may have taken other IDs in wounds given its pieces apart, as where another mod changes which
                // wounds can merge between them: every wound on the pawn that has one, as its event's or noted as shared,
                // takes the one chosen, so that the event is still one ID.
                List<int>? others = null;
                foreach ((WoundCause _, WoundCause? sameEvent) in given)
                {
                    if (sameEvent != null && sameEvent.eventId >= 0 && sameEvent.eventId != eventId)
                    {
                        (others ?? (others = new List<int>())).Add(sameEvent.eventId);
                    }
                }
                if (others != null)
                {
                    foreach (Hediff wound in set.hediffs)
                    {
                        if (WoundCauses.TryGet(wound, out WoundCause? known))
                        {
                            known.RenameEvent(others, eventId);
                        }
                    }
                }
                latest.eventId = eventId;
                bool used = false;
                foreach ((WoundCause first, WoundCause? sameEvent) in given)
                {
                    if (sameEvent != null)
                    {
                        sameEvent.eventId = eventId;
                    }
                    else
                    {
                        first.AddMerge(used ? latest.Copy() : latest);
                        FishingInjury.Note(first.last);
                        used = true;
                    }
                    if (given.Count > 1)
                    {
                        first.NoteShared(eventId);
                    }
                }
                return;
            }
            // Not in the list after the call: rejected, or removed at once, as the injury that destroyed a part is,
            // when the part's own missing part takes its place.
            if (!set.hediffs.Contains(hediff))
            {
                return;
            }
            LostParts.Restore(set, earlier, copiedUnder);
            // Missing parts the health tab never shows get nothing of their own. The game adds them with no damage: the
            // hand and fingers under a missing arm, and the parts under an added part, such as the arm under a bionic arm,
            // which goes on the shoulder. The tab's own list of the missing parts it shows decides, as a mod can change
            // it: Medical System Expansion 2 keeps the parts under a prosthesis, and shows one when it is shot off. The
            // game makes that list again at the end of each addition, so it is up to date here.
            if (hediff is Hediff_MissingPart && !TabShowsMissing(set, hediff.Part))
            {
                return;
            }
            // A condition the player isn't shown gets nothing (section 4.6), only a marker that keeps the display
            // from dating it from the game's own fields once it shows: a copy hidden on its new pawn too, whatever
            // its original's cause.
            if (!hediff.Visible)
            {
                WoundCauses.Set(hediff, WoundCause.HiddenMarker());
                return;
            }
            // A copy gets its original's cause, which is a hidden marker if the original was hidden when added.
            if (isCopy)
            {
                if (copiedCause != null)
                {
                    WoundCauses.Set(hediff, copiedCause);
                }
                return;
            }
            WoundCause cause = Record(pawn, hediff, dinfo, report: true, disease: disease);
            cause.eventId = hediff.loadID;
            WoundCauses.Set(hediff, cause);
            FishingInjury.Note(cause);
        }

        /// <summary>
        /// Whether the health tab lists the part as missing: the game's <see cref="HediffSet.GetMissingPartsCommonAncestors"/>,
        /// which leaves out the parts under a missing part and, in the game alone, those under an added part.
        /// </summary>
        internal static bool TabShowsMissing(HediffSet set, BodyPartRecord part)
        {
            List<Hediff_MissingPart> shown = set.GetMissingPartsCommonAncestors();
            for (int i = 0; i < shown.Count; i++)
            {
                if (shown[i].Part == part)
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// The pawns whose wounds another mod is adding again from a copy that holds none of Old Wounds' records, as
        /// Character Editor does as it loads a preset, which it also clones and imports pawns through: each wound comes
        /// back now, with no damage, and its time and cause are as unknown as those of a wound a pawn is made with. Damage
        /// dealt meanwhile, as by another mod, is new, and recorded as any other.
        /// </summary>
        [ThreadStatic] private static List<Pawn>? rebuilding;

        /// <summary>Marks the pawn's wounds as being added again, until <see cref="EndRebuild"/> with the token given.</summary>
        internal static int BeginRebuild(Pawn pawn)
        {
            (rebuilding ??= new List<Pawn>()).Add(pawn);
            return rebuilding.Count;
        }

        /// <summary>Ends the mark this token is for and any made after it; a token of 0 or less ends nothing.</summary>
        internal static void EndRebuild(int token)
        {
            if (token > 0 && rebuilding != null && rebuilding.Count >= token)
            {
                rebuilding.RemoveRange(token - 1, rebuilding.Count - token + 1);
            }
        }

        private static bool Rebuilding(Pawn pawn) => rebuilding != null && rebuilding.Count > 0 && rebuilding.Contains(pawn);

        /// <summary>The cause of a wound being added now.</summary>
        internal static WoundCause Record(Pawn pawn, Hediff hediff, DamageInfo? dinfo, bool report, HediffDef? disease = null)
        {
            if (CombatExtended.EarlierShelling(pawn, dinfo))
            {
                return new WoundCause { evidence = Evidence.PreExisting, context = WoundContext.EarlierShelling };
            }
            WoundCause cause = new WoundCause();
            bool inAction = ActionContexts.TryFind(pawn, hediff, ref dinfo, out ActionContexts.Frame frame);
            bool undated = inAction && frame.undated;
            // Made with the pawn, or added again to it, with no damage, from a copy that holds no record: an old wound,
            // whose time and place are unknown. Only a returning pawn's scars say more, also as the game makes a map and
            // brings the pawn back to live there.
            if (!undated && (Current.ProgramState != ProgramState.Playing || PawnGenerator.IsBeingGenerated(pawn) || !dinfo.HasValue && Rebuilding(pawn)))
            {
                cause.evidence = Evidence.PreExisting;
                return cause;
            }
            if (undated || inAction && frame.context == WoundContext.FoundWounded)
            {
                cause.evidence = Evidence.PreExisting;
                cause.context = frame.context;
                return cause;
            }
            StampTimeAndPlace(cause, pawn, frame.origin);
            // A quest can prepare a guest before arrival or hurt a pawn already in play. With no
            // location for a guest yet to arrive, the quest setup time isn't a reliable injury date.
            if (inAction && frame.context == WoundContext.Quest && !pawn.Spawned && pawn.Faction != Faction.OfPlayer
                && cause.place == null && cause.tile == null)
            {
                return new WoundCause { evidence = Evidence.PreExisting, context = WoundContext.Quest };
            }
            if (dinfo.HasValue)
            {
                cause.damageDef = dinfo.Value.Def?.defName;
                cause.damageLabel = dinfo.Value.Def?.label;
            }
            // The innermost action under way on this pawn wins over the damage it dealt, which names no attacker. Damage
            // that names no one, dealt inside a hit on the pawn that names its attacker, comes back as that hit's.
            if (inAction)
            {
                cause.evidence = Evidence.Contextual;
                cause.context = frame.context;
                switch (frame.context)
                {
                    case WoundContext.Lightning:
                    case WoundContext.ShortCircuit:
                    case WoundContext.BatteryExplosion:
                    case WoundContext.SkyfallerImpact:
                    case WoundContext.DeathExplosion:
                        // One ID per blast, even if two identical blasts hit in the same tick.
                        System.Diagnostics.Debug.Assert(frame.source is Explosion); // Required by ActionContexts for these matches.
                        cause.sourceId = frame.source.thingIDNumber;
                        cause.contextDef = frame.skyfallerDef;
                        break;
                    case WoundContext.Blinding:
                    case WoundContext.Scarification:
                    case WoundContext.BioferriteExtraction:
                    case WoundContext.CorpseEaten:
                    case WoundContext.SkullExtraction:
                        if (frame.source is Pawn performer && !performer.IsHiddenFromPlayer())
                        {
                            cause.sourceId = performer.thingIDNumber;
                            cause.performer = Who(performer, out cause.performerNamed);
                            cause.performerIs = SavedLabel.Of(performer);
                        }
                        break;
                    case WoundContext.PsychicRitual:
                        cause.contextDef = frame.ritual?.defName;
                        cause.contextLabel = frame.ritual?.label;
                        break;
                    case WoundContext.Operation:
                        cause.sourceId = frame.doctor?.thingIDNumber ?? -1;
                        cause.operation = frame.operation;
                        if (frame.doctor != null)
                        {
                            cause.doctor = Who(frame.doctor, out cause.doctorNamed);
                            cause.doctorIs = SavedLabel.Of(frame.doctor);
                        }
                        cause.failed = frame.failed;
                        break;
                    case WoundContext.BurningGround:
                        if (pawn.Spawned)
                        {
                            TerrainDef terrain = pawn.Position.GetTerrain(pawn.Map);
                            cause.terrainDef = terrain?.defName;
                            cause.terrainLabel = terrain?.label;
                        }
                        break;
                    case WoundContext.PorcupineDefense:
                        cause.sourceId = frame.source?.thingIDNumber ?? -1;
                        // The animal's race, as a def with its label, as a weapon is kept; nothing of it if the player
                        // couldn't see it, as for an attacker (Attribute).
                        if (frame.source is Pawn animal && animal.IsHiddenFromPlayer())
                        {
                            cause.unseen = true;
                        }
                        else if (frame.source?.def != null)
                        {
                            cause.weaponDef = frame.source.def.defName;
                            cause.weaponLabel = frame.source.def.label;
                        }
                        break;
                    case WoundContext.Emergence:
                        // Only the operation's label: never the implant's source or anything else about the infection.
                        cause.operation = frame.operation;
                        break;
                    case WoundContext.Downed:
                        // The damage is what downed the pawn: its attacker and weapon, as for a hit.
                        if (dinfo.HasValue)
                        {
                            Attribute(cause, pawn, dinfo.Value);
                        }
                        break;
                }
                return cause;
            }
            if (dinfo.HasValue && Attribute(cause, pawn, dinfo.Value))
            {
                cause.evidence = Evidence.Observed;
                return cause;
            }
            if (!dinfo.HasValue && Regrowth.Matches(pawn, hediff))
            {
                cause.evidence = Evidence.Contextual;
                cause.context = WoundContext.Regrowth;
                return cause;
            }
            if (!dinfo.HasValue && disease != null && hediff is Hediff_MissingPart lost && lost.lastInjury == null)
            {
                cause.evidence = Evidence.Inferred;
                cause.context = WoundContext.Disease;
                cause.contextDef = disease.defName;
                cause.contextLabel = disease.label;
                return cause;
            }
            cause.evidence = Evidence.Unrecorded;
            if (report && Prefs.DevMode)
            {
                ReportUnrecorded(pawn, hediff);
            }
            return cause;
        }

        private static void StampTimeAndPlace(WoundCause cause, Pawn pawn, Map? origin)
        {
            cause.tick = Find.TickManager.TicksGame;
            cause.absTick = GenTicks.TicksAbs;
            cause.age = pawn.ageTracker?.AgeBiologicalYears ?? -1;
            // A place that can't be found, as where another mod's holder throws when asked, leaves the wound without one,
            // reported once: the rest of its cause, and its time, are kept.
            try
            {
                StampPlace(cause, pawn, origin);
            }
            catch (Exception e)
            {
                cause.place = null;
                cause.tile = null;
                cause.longitude = 0f;
                cause.hasLongitude = false;
                WoundCauses.ReportOnce("place", e);
            }
        }

        private static void StampPlace(WoundCause cause, Pawn pawn, Map? origin)
        {
            // The game's tile for the pawn, taken for none where the world hasn't it, as another mod's holder could give:
            // on a layer the world doesn't have, whose lookup throws, or past its layer's tiles (Whereabouts.OnPlanet).
            PlanetTile tile = Find.World != null ? origin?.Tile ?? pawn.Tile : PlanetTile.Invalid;
            if (!Whereabouts.OnPlanet(tile))
            {
                tile = PlanetTile.Invalid;
            }
            // The pawn's own place, never the map the player happens to be looking at.
            Map map = origin ?? pawn.MapHeld;
            if (map?.Parent != null)
            {
                cause.place = Whereabouts.NameOf(map.Parent);
            }
            else if (pawn.GetCaravan() is Caravan caravan)
            {
                cause.place = Whereabouts.NameOf(caravan);
            }
            // On no map and in no caravan, as at another mod's outpost: the world object a finder says it is at, if one
            // does. On no tile either, the object's tile and longitude, which the finders' own lookup checks and reads;
            // on the tile of a world object that holds it, as the game gives, only the name of one on that tile.
            else if (Find.World != null && Whereabouts.TryFind(pawn, tile, out PlanetTile at, out float longitude, out string? label))
            {
                cause.place = label;
                if (!tile.Valid)
                {
                    cause.tile = at.ToString();
                    cause.longitude = longitude;
                    cause.hasLongitude = true;
                }
            }
            if (tile.Valid)
            {
                cause.tile = tile.ToString();
                cause.longitude = Find.WorldGrid.LongLatOf(tile).x;
                cause.hasLongitude = true;
            }
        }

        /// <summary>
        /// Whether the damage names who or what dealt it: an attacker, a weapon, or a hediff that is one, as an implanted
        /// claw. Damage that names none is anonymous, and an exposure frame may claim it (ActionContexts).
        /// </summary>
        internal static bool NamesAttacker(DamageInfo dinfo) => dinfo.Instigator != null || dinfo.Weapon != null || dinfo.WeaponLinkedHediff != null;

        /// <summary>
        /// Who or what dealt the damage, and with what. False when the damage names neither an attacker nor a weapon, and
        /// isn't that of a blast whose source is known.
        /// </summary>
        private static bool Attribute(WoundCause cause, Pawn pawn, DamageInfo dinfo)
        {
            Thing? instigator = dinfo.Instigator;
            ThingDef? weapon = dinfo.Weapon;
            // Null lets ordinary damage supply its quality. A projectile can explicitly say it is unknown (-1).
            int? quality = null;
            BlastSource? blast = ActionContexts.BlastOf(pawn, dinfo, out Thing? explosion);
            if (blast == null)
            {
                BlastSource.CompleteBullet(pawn, dinfo, ref weapon, ref quality);
            }
            // One attacker can set off two traps at once, so by the blast.
            cause.sourceId = (blast != null ? explosion : instigator)?.thingIDNumber ?? -1;
            CombatExtended.Complete(pawn, dinfo, ref instigator, ref weapon, ref quality, ref blast, ref cause.sourceId);
            if (blast?.Combined == true)
            {
                instigator = blast.SharedAttacker(explosion as Explosion);
            }
            if (blast != null)
            {
                // An explosive fragment can name itself as the weapon. A local grenade can still
                // name its gun after losing the shooter. Only use what the verified source allows.
                weapon = null;
                if (instigator == null && blast.Exploded == null && blast.PublicWeapon(instigator) == null)
                {
                    return false;
                }
            }
            else if (instigator == null && weapon == null && dinfo.WeaponLinkedHediff == null)
            {
                return false;
            }
            // What exploded says nothing of who set it off, so it stays with an unseen attacker too.
            cause.explodedIs = blast?.ExplodedBesides(instigator);
            if (instigator is Pawn attacker && attacker.IsHiddenFromPlayer())
            {
                // Unseen when it struck: nothing about it, not even its weapon, which could name what it was.
                cause.unseen = true;
                return true;
            }
            if (instigator != null)
            {
                Describe(cause, instigator);
            }
            if (blast?.PublicWeapon(instigator) is string firingWeapon)
            {
                weapon = null;
                cause.weaponDef = firingWeapon;
                cause.weaponLabel = blast.WeaponLabel;
                cause.quality = blast.Quality;
                // The game's ordinary projectile blast already names its gun in the battle sentence.
                cause.blastWeapon = explosion?.GetType() != typeof(Explosion) || dinfo.Weapon?.defName != firingWeapon;
            }
            if (dinfo.WeaponLinkedHediff != null)
            {
                // A weapon that is part of the attacker, such as an implanted claw.
                cause.bodyWeaponHediff = dinfo.WeaponLinkedHediff.defName;
                cause.bodyWeapon = dinfo.WeaponLinkedHediff.label;
                weapon = null;
            }
            else if (weapon != null && instigator != null && weapon == instigator.def)
            {
                // A natural attack: the game gives the attacker's own race as the weapon. What it hit with is the tool, as
                // the game labels the wound: its label is text, there as here; without one, the body part group, a def.
                cause.bodyWeapon = dinfo.Tool?.labelNoLocation ?? dinfo.Tool?.label;
                if (cause.bodyWeapon.NullOrEmpty() && dinfo.WeaponBodyPartGroup != null)
                {
                    cause.bodyWeaponGroup = dinfo.WeaponBodyPartGroup.defName;
                    cause.bodyWeapon = dinfo.WeaponBodyPartGroup.LabelShort;
                }
                weapon = null;
            }
            if (weapon != null)
            {
                cause.weaponDef = weapon.defName;
                cause.weaponLabel = weapon.label;
                if (weapon.HasComp<CompQuality>())
                {
                    cause.quality = quality ?? Quality(instigator, weapon, dinfo);
                }
            }
            return true;
        }

        /// <summary>
        /// The fallback for hits with no verified projectile. Normal can also mean unset here.
        /// Prefer a stated quality, then a weapon of the same kind in hand, or -1 for unknown.
        /// </summary>
        private static int Quality(Thing? instigator, ThingDef weapon, DamageInfo dinfo)
        {
            if (dinfo.WeaponQuality != QualityCategory.Normal)
            {
                return (int)dinfo.WeaponQuality;
            }
            if (instigator is Pawn pawn && pawn.equipment?.Primary is ThingWithComps held && held.def == weapon && held.TryGetQuality(out QualityCategory quality))
            {
                return (int)quality;
            }
            return -1;
        }

        /// <summary>
        /// A pawn as a cause names it: by its name; by the number the game gives a colony's animals and mechs, "Polar bear
        /// 12" or "Paramedic 1", as its battle log does, which tells one of many apart, though it is no name; or null, for
        /// one with neither, which reads as what it is (<see cref="SavedLabel"/>). Only a name that isn't a number is
        /// <paramref name="named"/>, shown in the color for names.
        /// </summary>
        private static string? Who(Pawn pawn, out bool named)
        {
            named = pawn.Name != null && !pawn.Name.Numerical;
            return pawn.Name != null ? pawn.LabelShortCap : null;
        }

        private static void Describe(WoundCause cause, Thing instigator)
        {
            if (instigator is Pawn pawn)
            {
                cause.attacker = Who(pawn, out cause.attackerNamed);
            }
            cause.attackerIs = SavedLabel.Of(instigator);
            string? faction = instigator.Faction?.Name;
            cause.attackerFaction = faction.NullOrEmpty() ? null : faction;
        }

        /// <summary>In dev mode, names the code that added a wound with no cause, once for each place.</summary>
        private static void ReportUnrecorded(Pawn pawn, Hediff hediff)
        {
            string site = CallSite();
            if (!reportedSites.Add(site))
            {
                return;
            }
            Log.Message("[Old Wounds] No cause recorded for " + hediff.def.defName + " on " + pawn.LabelShort + ", added by " + site
                + ". Later additions from there aren't reported.");
        }

        private static string CallSite()
        {
            StackFrame[] frames = new StackTrace(2, false).GetFrames();
            Assembly own = typeof(Capture).Assembly;
            foreach (StackFrame frame in frames)
            {
                MethodBase? method = frame.GetMethod();
                Type? type = method?.DeclaringType;
                if (method == null || type == null || type.Assembly == own || type == typeof(HediffSet) || type == typeof(Pawn_HealthTracker)
                    || type.FullName?.StartsWith("HarmonyLib", StringComparison.Ordinal) == true)
                {
                    continue;
                }
                return type.FullName + "." + method.Name;
            }
            return "an unknown caller";
        }
    }
}
