# Old Wounds: design proposal

Written 2026-12-13 against RimWorld **1.7.5028 rev893**, decompiled with
`ilspycmd`. Class and method names below refer to that build's
`Assembly-CSharp.dll`. They are the same in 1.7.5041 rev1065, the build
the sources of wounds were last reviewed against
([INJURY-SOURCES.md](INJURY-SOURCES.md)).

**Revision 4 (2026-12-13).** Phase 1 is built (`Source/OldWounds`) and has
in-game tests (`Tests/InGame`). Where the build departs from the proposal,
the text below now describes the build; [section 10](#10-first-release)
lists the departures.

**Revision 3 (2026-12-13).** A cause now lives exactly as long as its
condition: there is no history of healed or replaced parts. Tests cover
Core only, all expansions, and each expansion alone.

**Revision 2** followed an external review of the first proposal. Its
findings were checked against the decompiled code and hold. Revision 3 makes
several of them moot; [Appendix A](#appendix-a-review-disposition) says which.
The [review](https://github.com/githubcreaker/rimworld-old-wounds/blob/v1.0.0/Old-Wounds-review.md)
and its [DLC matrix](https://github.com/githubcreaker/rimworld-old-wounds/blob/v1.0.0/Old-Wounds-DLC-matrix.md)
are out of date and kept only in the 1.0.0 tag.

To check game code references, use a decompile of the installed game. The
maintainer's is shared and read-only, in `~/Developer/rimworld-decompiled`,
and isn't published, as it holds the game's code. First compare the game
version and Steam build ID in its `MANIFEST.md` with the installed game, as
described in [AGENTS.md](AGENTS.md#check-the-version-first).

## 1. What "Who shot my leg off?" does

Tixiv's mod (Workshop 3491552121, `packageId` `Tixiv.WhoShotMyLegOff`, for
1.5 and 1.6, last updated June 2025). Its Workshop description explains how
it works:

- Each wound already saves its battle log sentence and when the game added it,
  but the game stops showing the sentence once the fight is purged from the
  pawn's battle log, which the description calls a likely oversight. The mod
  patches only the function that gets a wound's battle log entry, so the
  gray "Cause: ..." line stays.
- It also shows on the wound how long ago the game added it ("Occurred X
  ago").
- Because the game already saves both, it works on wounds from before it was
  installed, and it is safe to remove.

The text is the game's own, kept with the wound, so it disappears when the
wound does: a healed wound or a replaced limb keeps no text. Its limits:

- It only shows what vanilla already wrote. Vanilla writes a cause in about
  10 combat code paths. Everything else (surgery, starting scars, frostbite,
  quests, rituals, disease) still shows nothing.
- Time is relative only ("occurred 1 year ago"), never a date or a place.
- It is a fixed sentence, in the language the game had when it wrote it,
  with no attacker, faction or weapon to reason about.

## 2. How vanilla records an injury's cause

Each `Hediff` saves these fields:

| Field | Set by | Shown |
|---|---|---|
| `tickAdded` | `Hediff.PostAdd`: every hediff, at the current tick | nowhere |
| `combatLogText` | `DamageWorker.DamageResult.AssociateWithLog`: `log.ToGameStringFromPOV(null)`; also written directly by `CompTargetEffect_PsychicShock` | tooltip "Cause:" line, only while the entry is alive |
| `combatLogEntry` | same; a `WeakReference<LogEntry>`, nulled on save once inactive | click a row to jump to the Log tab |
| `sourceDef`, `sourceLabel`, `sourceToolLabel`, `sourceBodyPartGroup`, `sourceHediffDef` | `DamageWorker_AddInjury`, from the `DamageInfo` | `Hediff_Injury.LabelInBrackets`, e.g. "gunshot (revolver)" |
| `Hediff_MissingPart.lastInjury` | `HediffSet.AddDirect`, when a part's health reaches 0 | the label: "shot off", "lost to frostbite" |

`AssociateWithLog` is called from only these places: `Bullet`,
`Verb_MeleeAttack`, `DamageWorker` (explosions), `Verb_ShootBeam`,
`PowerBeam`, `Tornado`, `Fire`, `Building_TrapDamager`,
`RoofCollapserImmediate` and `Hediff_DarknessExposure`. It runs after the
damage has been applied, and it writes to every hediff in the damage result,
including a `MissingPart` the hit created.

`Hediff.GetTooltip` prints "Cause: <text>" only if `GetCombatLogInfo`
returns `true`, and that needs `combatLogEntry.Target != null`.
`Hediff.ExposeData` keeps saving `combatLogText` forever, so the text is
still in old saves. That part of the original mod's description is right.

## 3. Why the gaps exist

| What the player sees | Vanilla cause |
|---|---|
| A wound's "Cause:" line disappears after a while | `BattleLog` keeps at least 20 battles. Past that, it drops the oldest when `TicksGame` exceeds the battle's `LastEntryTimestamp` by more than 420,000 ticks. That timestamp uses the absolute clock, so this can take longer than seven days of play. `Battle.Notify_PawnDiscarded` also deletes entries that concern a discarded pawn. `WorldPawnGC` discards dead raiders routinely, so the line can vanish within days of the fight. |
| Scars and missing limbs on starting colonists and recruits | `AgeInjuryUtility.GenerateRandomOldAgeInjuries` invents them during pawn generation: a 15% roll per eighth of life expectancy (humanlikes), with some becoming amputations and half of lost legs getting a peg leg (installed with no surgeon). These have no cause by design. |
| Surgery scars, amputations, harvested organs | `Recipe_RemoveBodyPart.DamagePart` and `HealthUtility.GiveRandomSurgeryInjuries` call `TakeDamage` with no instigator and no log. The surgeon is recorded only in a `DidSurgery` tale. |
| Frostbite, heat burns, vacuum burns | `HediffGiver_Hypothermia`, `HediffGiver_Heat`, `HediffGiver_Terrain` and `HediffGiver_VacuumBurn` call `TakeDamage` with no instigator. Heat and terrain burns use the same `Burn` def as fire, but only fire writes a log. |
| Wounds on refugees, quest pawns and pod survivors | `HealthUtility.DamageUntilDowned` and `DamageLegsUntilIncapableOfMoving`; no log. A metalhorror's emergence uses `DamageUntilDowned` too. |
| Rituals, executions, entities, acid and more | About 50 files call `TakeDamage` without `AssociateWithLog`: `JobDriver_Blind` (a `SurgicalCut`), `ExecutionUtility`, `JobDriver_Scarify` (adds a permanent injury directly), `CompDevourer`, `Projectile_Liquid`, `PitGate`, psychic rituals... |
| A body part lost to disease | A carcinoma stage with `destroyPart` adds `MissingBodyPart` from `Hediff.TickInterval`, with no `DamageInfo`. For organ decay, `HediffComp_DestroyOrgan.DoDecayEffect` removes the disease before dealing damage to the organ. In a heart the disease kills first. For the ordinary form the method then runs on the dead pawn and adds a `Decayed` injury to the heart, with no `DamageInfo`. `Notify_PawnDied` does not run it for Anomaly's accelerated form, so the disease stays on the body. |
| Later hits on a merged injury | Seven Core injuries have `canMerge`: `Burn`, `ElectricalBurn`, `ChemicalBurn`, `AcidBurn` (all via `BurnBase`), `Crush`, `Shredded` and `Frostbite`. Anomaly adds `PsychicInjury` and `PsychicInjurySkin`, Odyssey `VacuumBurn`. `Hediff.TryMergeWith` folds the new injury into the old one, which keeps its first cause and `tickAdded`. |
| A missing part says "shot off" but not with what | `HediffSet.AddDirect` doesn't copy `sourceDef` and the other source fields to the new `MissingPart`. |

**Not a gap: losing or replacing a part clears it.** `Hediff_MissingPart.PostAdd`
and `Hediff_AddedPart.PostAdd` call `Pawn_HealthTracker.RestorePart`, which
removes every hediff on that part and its children. Natural part
installation does the same through
`MedicalRecipesUtility.RestorePartAndSpawnAllPreviousParts`. Old Wounds
relies on this (section 4.1).

## 4. Proposal

Record the cause when the injury happens, for every path, not only combat.
Keep it with the condition, and show it better than a gray sentence.

### 4.1 Principles

1. **A cause lives exactly as long as its condition.** It shows while the
   hediff exists: an unhealed wound, a scar, a missing part. It goes when the
   hediff goes: the wound heals, a treatment cures the scar, or the part is
   restored or replaced. There is no record of healed or replaced parts.

   Example: a rifle shot blows off Bob's arm. The missing arm shows the
   shooter, the rifle, the date and the place. Bob's old hand scar disappears
   with the arm, as in vanilla. A bionic arm is installed later: the missing
   arm, and its cause, are gone. If the bionic is removed again, the arm is
   missing with a new cause, the removal operation.

2. **Evidence before inference.** Every cause says how it is known:
   *observed* (from `DamageInfo` or a vanilla log sentence), *contextual*
   (from a matched action such as an operation or ritual), *pre-existing*
   (already present when generated or found, date unknown), *inferred*
   (a disease that could have destroyed a part) or *unrecorded*. The display
   never presents an inference as fact.

3. **Never reveal what the game hides.** See section 4.6.

4. **Leave vanilla fields alone.** `combatLogText`, `tickAdded` and the source
   fields are read, not written. Other mods use them. There is one exception,
   for lost parts (4.4). Where the game replaces the condition of a part already
   lost, the mod puts the old condition's own sentence and time back on the new
   one. Where a lost part grows back, the mod gives its sentence and time to the
   parts lost with it, whose conditions the game leaves in place. It never
   writes a text or a time of its own there.

5. **The cause is stored on the hediff itself,** so it is saved, moved and
   discarded with it.

### 4.2 Why clearing healed wounds costs nothing

Because the cause is stored on the hediff itself (section 4.4), vanilla's own
removal discards it. The mod needs no code to notice healing, replacement or
cures, whatever route removes the hediff: `RemoveHediff`, `RestorePart`,
another mod editing the list directly. Nothing grows over a long colony.

Keeping every injury forever would cost more, not less. It needs an archive
that outlives the hediffs, saved separately and capped so it doesn't bloat;
code that sees every removal route (`RestorePart` bypasses `RemoveHediff`, and
other mods edit the list directly), which was the hardest part of revision 2;
and a list view to read the result.

### 4.3 What a cause holds

- How it is known (principle 2).
- When: game tick, absolute tick and the place's longitude (for the date),
  and the pawn's biological age then. With no longitude, as for a pawn on no
  tile of the planet, there is no date, which is the place's own and could
  be a day out elsewhere: the line gives how long ago and the age.
- A copy of a wound, as Anomaly's duplication makes for each of the new
  pawn's conditions (`GameComponent_PawnDuplicator.CopyHediffs`, through
  `Hediff.CopyFrom`), gets a copy of the original's cause when it is added,
  as its own object: the same date, place and merges, not the copy's. A
  copy of a wound with no cause, as from before the mod, gets none, and
  isn't logged. A copy hidden on the new pawn when added gets only a hidden
  marker (4.6, item 2), whatever its original's cause. Wounds the original
  kept apart can merge on the copy: two burns on a part, one tended, as
  `CopyFrom` doesn't copy tending. The two histories then combine by time,
  not by the order the game copies them in, the pawn's list, which another
  mod could reorder: the earlier wound's cause is the first, with one from
  before the mod, or made with the pawn, before anything recorded, and of
  those two the one made with the pawn, which is recorded only as the pawn
  is made with the mod there, before any wound with no cause; every event
  the other recorded is a merge, its own unless it knows nothing of it, and
  its merges; and the latest of either wound's is shown. An injury that
  merged into both before they were copied (4.4) counts once.
- Where: a place label, plus the tile and its layer when valid. A name is
  kept as it was entered, "fort: alpha", and a place without one has the
  game's label for what it is, with a capital. Never the map
  the player happens to be viewing. For a pawn the game places nowhere, the
  world object a finder says it is at, as an outpost (4.4).
- Who: an instigator snapshot (name, kind, faction at the time, each in a
  field of its own), and whether what it records is a name ("Vex") or not.
  One with no name is what it was ("warg"), saved with no article: the
  translation adds one, or none (4.5). The game numbers a colony's animals
  and mechs ("Polar bear 12"), which is no name, but tells one of many
  apart, so it is kept as the battle log has it, and shown with the faction
  and without the kind, which it says. What it was is saved as its label
  with the defs the game makes that label from: a pawn's kind, gender and,
  for an animal or a mech, life stage; or a thing's def and what it was made
  of. So after a change of the game's language it reads in the new one, as a
  weapon does. The defs are saved only where they give the very label it
  had; one they don't give, as a damaged turret's, which holds its state, or
  one another mod words, stays as the text it was. The gender also answers a
  translation that asks it of a name, so it is saved with either, and a
  mech's, none, is told apart from one not known, as a trap's. The
  instigator may be a pawn, an animal, a turret or a trap, with or without
  a faction. An attacker hidden from the player is "an unseen attacker",
  with no identity (section 4.6). A doctor is recorded the same way, name or not: with Biotech a mech can operate, and one no
  one has named reads as its number ("Paramedic 1").
- The weapon def name, known quality, tool or body part used and damage def.
  A bullet or explosive round keeps the launch quality, including Normal.
  Without a verified projectile, use the quality in `DamageInfo` unless it
  says Normal, also the default when unset. Only then can a weapon of the
  same kind in hand supply it. A Combat Extended projectile uses its own firing item.
  If that item is lost, the quality stays unknown even if the attacker now
  holds another weapon of the same kind. A shield riposte uses the quality
  of the shield involved in that counterattack.
- The action, including a ritual's performer when known. A suspected disease,
  psychic ritual or identified fishing outcome keeps its def name and a
  fallback label for language changes. A recognized incoming object keeps
  its def name and uses the mod's translated description of the impact.
- For merged injuries: the first cause, the most recent one and a count.

The `operation` field still holds the original bill label. For a bill the
game's defs can reproduce exactly, `SavedOperation` also keeps the recipe
and, where applicable, the body, part index, part def and untranslated
custom label. The last two guard against a changed body layout, including
a switch from one shoulder to the other. A removal can depend on an
implant that will be gone by the time the wound is shown, so its def or
the wording for the procedure is recorded before surgery. Reading a save
never runs a recipe on the patient. Older records, custom bills and
missing defs use the saved label. A failed operation or one during which
a metalhorror emerged reads the same record.

Def names are saved as strings with fallback labels, so removed content
still displays. A weapon with neither a loaded def nor a saved label is left
out, rather than shown as its quality alone. The settings preview's example
weapon, the game's assault rifle, falls back to a label in the language file
where a mod removes it. A weapon that is part of the attacker is saved the
same way: an implant, such as a power claw, by its hediff def, and a body
part group used with no tool by its def, each with its label, so after a
change of the game's language the weapon reads in the new one, and is still
recognized in the game's own label for the wound, which follows the language
too. A tool's label, such as teeth, is saved as text, as the game itself
saves it. There are no hard references to pawns, defs, world objects or
log entries.

### 4.4 Capture and storage

The [injury source checklist](INJURY-SOURCES.md) pairs each known source
with the expected tooltip, limitations, effects of other mods and a way to
check it. Update it with changes to these rules.

**Capture** is a postfix on `HediffSet.AddDirect(hediff, dinfo,
damageResult)`, which every normal addition passes through. It reads the
`DamageInfo` and the current action context (below). Then:

- If the hediff is in the list after the call, the cause is attached to it.
- If it merged, a postfix on `TryMergeWith` has noted the receiver. The
  receiver keeps its first cause and gains a contribution, unless either wound
  isn't `Visible` (section 4.6). A receiver with no cause, from before the
  mod, gets one that knows nothing of the wound itself, only of the
  contributions from then on (section 4.7). The game tries every wound on
  the pawn, so where another mod leaves two such wounds apart, as treatment
  that wears off can, one injury merges into both: each receiver is noted,
  and each that is visible gets the contribution, as its own copy. Each also
  notes the injury's event as shared, by one ID, saved only for such wounds:
  where duplication merges copies of two of them (4.3), the event counts
  once. The ID is the game's for an injury (`Hediff.loadID`): the one that
  began the event, or, where a later piece of it merges into a wound that
  holds the event already, the ID that wound's event took. Where wounds given
  its pieces apart took different IDs, as where another mod changes which
  wounds can merge between them, every wound on the pawn that has one of the
  others, as its event's or noted, takes the chosen one. So an event in
  several pieces is one ID, noted once, however many merge into which
  wounds. A tick wouldn't do, as two injuries can share one.
- A merge that tells of the same event as the receiver's latest, at the same
  moment from the same source with the same cause, isn't counted: the event
  is the receiver's already. The source is the game's ID for the attacker,
  the doctor or the animal, kept with the cause but never saved or shown: two
  mini-turrets, or two fires, read the same but are two events. The event's
  ID isn't saved either: its pieces all come within the moment. Where the
  injury merged into another wound too, the receiver still notes the event
  as shared, so that duplication counts it once. One event can leave several
  injuries that merge, as the pieces of a blast (`DamageWorker_AddInjury`
  splits an explosion's damage between parts, and can pick one part twice)
  or the crush wounds a failed operation leaves on one organ
  (`HealthUtility.GiveRandomSurgeryInjuries` can pick one part twice).
  Counted, they read as "Made worse since" by the same cause, just now.
  Quills are counted all the same: each is a quill.
- If the addition was rejected, nothing is kept.

The "shot off" case needs no special handling this way. In one call,
`DamageWorker_AddInjury` adds the injury (with a **null** part argument: the
part is on `injury.Part`, which can differ from `DamageInfo.HitPart`). The
part's health reaches 0, and `AddDirect` adds a `MissingPart` in a nested
call, passing the same `DamageInfo`. `Hediff_MissingPart.PostAdd` then
removes the injury and older scars on the arm. The `MissingPart` gets its
cause from its own `AddDirect` call; the injury's cause leaves with the
injury. The hidden child `MissingPart`s (hand, fingers) need none: the
health tab shows only the top-most missing part
(`GetMissingPartsCommonAncestors`). `Hediff_MissingPart.PostAdd` adds them
through `AddDirect` with no `DamageInfo`, so capture skips a `MissingPart`
the health tab doesn't list; otherwise each would log as unrecorded. The
tab doesn't list one whose parent part is already missing, nor, in the game
alone, one at or under an added part: `Hediff_AddedPart.PostAdd` marks the
parts under a prosthetic as missing (a bionic arm goes on the shoulder, so
the arm under it is "missing"). Capture asks the tab's own list, made again
at the end of each `AddDirect`, rather than repeating its rule, as a mod can
change it: with Medical System Expansion 2, a bionic arm comes with a
bionic hand, which can be shot off, and the tab lists the missing hand.

A hand lost before the arm is another matter: `Hediff_MissingPart.PostAdd`
removes its condition too and adds a new one. If the arm later grows back
(Anomaly), the tab lists the hand again, and it must not name whoever took the
arm. So a prefix on `AddDirect` notes the record of each part missing under the
one being lost, the game's sentence and when the game added the condition
(`tickAdded`, which the game itself only saves), and the postfix puts them on
the new condition. The sentence is only its text, so the battle log's entry isn't
kept alive. Both stay behind where the old condition is or may have been hidden
(4.6): the new one can't be hidden, so if a save made without the mod drops its
hidden marker, the tooltip would show them. It then dates from the loss of the
part above. A part the tab listed with no record, as one lost before the mod
was added, gets a `BeforeMod` one, so it still shows its sentence and how long it
has been on record. Where the old condition may have been hidden, it gets an
`Unrecorded` one with no time instead. A part lost with one that comes back takes the sentence and
time along with the record.

Anomaly's duplication leaves out a condition on a part the copy no longer has,
so a copied `MissingPart` carries the records of the parts under it as well, but
no sentences, as `Hediff.CopyFrom` leaves those out. If another mod copies one
onto a pawn with losses of its own under that part, the pawn's own count and the
copied ones fill in only for parts it still had.

Vanilla's battle sentence arrives later, but `AssociateWithLog` writes it to
the surviving `MissingPart` itself, so the display reads it there. For a
merged injury, the sentence is written to the incoming object that never
joined the list. The mod doesn't pass it on: its own capture of the merge
already recorded that hit's attacker and weapon, which is what "Made worse
since" shows. On a porcupine quill, another quill hurts no more, so the
merges count quills instead: "Another quill since", "2 more quills since,
the last", and on a quill from before the mod "Another quill" and "2 more
quills recorded".

Things capture never sees, and doesn't need to:

- `CheckPredicateAfterAddingHediff` (behind `WouldDieAfterAddingHediff`)
  adds and removes hypothetical hediffs on the list directly, bypassing
  `AddDirect`.
- Pawn generation retries: `Pawn_HealthTracker.Reset` clears the hediffs and
  their causes go with them.
- Severity changes in place (`HealthUtility.AdjustSeverity`).

A hediff that another mod inserts directly gets no cause and displays as
unrecorded, with whatever vanilla fields it has.

**Where** is the pawn's own place: the map it is on, or held on, or its
caravan, with the tile under it for the date. A pawn the game places nowhere,
on no map, in no caravan and on no tile, has neither, unless a finder names
the world object it is at. A pawn at an outpost of Vanilla Outposts
Expanded, or of another mod built on Vanilla Expanded Framework, is placed
nowhere, and can still be wounded there, by another mod or as a part grows
back. Old Wounds brings the finder for that framework's outposts, which asks
each outpost whether it holds the pawn; it is looked up once, as the game
creates the mod, only with the framework loaded, with no patch and no
dependency. It takes only the outposts' class, a map parent, with a
`bool Has(Pawn)` of its own, an instance method and not generic, passing
over a generic or static one beside it; with the framework loaded but without them,
as after an update of it, a warning says once that a wound dealt at an
outpost will have no place or date. A wound dealt there gets the outpost's name and tile, and so its
date. Another mod can add a finder for its own world objects with
`OldWounds.Whereabouts.Register`, given a pawn and giving the object it is
at, or null ([MODDERS.md](MODDERS.md)). A finder runs only for a wound
dealt to a pawn on no map and in no caravan. The first to name an object
in the world, not destroyed, on a tile the world has wins; any other is
passed over for the next. Where the game gives such a pawn a tile, as that
of a world object holding it, as transport pods in flight hold theirs, the
wound has that tile and its date, and a finder gives only the place's
name, from an object on that tile. A valid tile ID
isn't enough: it can name a layer the world doesn't have, whose lookup
throws, or run past its layer's tiles, for which the game logs an error
and gives no center, so that the longitude reads 0. The tile's longitude
is read under the same error handling, and a finder that throws is logged
once and the next one asked, so that no finder, whatever it gives, can
stop a wound being recorded. With none that knows, the wound has no place's
name, and a date only where the game gives the pawn a tile. A date needs a
valid longitude (4.3), from the game's tile for the pawn or else from the
object a finder gives. The tile the game gives the pawn is checked the same
way, as another mod's holder could give one the world doesn't have, and
such a tile is taken for none. Finding the place is the last thing that
could fail in a wound's capture, so it runs under its own error handling:
whatever goes wrong there, as a holder that throws when asked what holds
the pawn, is logged once, and the wound is recorded without a place, its
attacker, time and age kept.

**Storage:** a postfix on `Hediff.ExposeData` writes one versioned child node,
`oldWounds`, inside the hediff's own save node. All 27 vanilla hediff classes
that override `ExposeData` call the base method, so the postfix runs for
each. In memory, causes sit in a weak table keyed by the hediff object.
Without the mod, the loader never reads the unknown node (it has no
unread-node check), and the next save drops it. The in-game tests' `remove`
scenario checks this with a populated save, in every configuration. With
the mod, the node of a hediff that gets no cause is left unread the same
way, as one an earlier build recorded for an injury of a kind the game
doesn't count as bad: it keeps no cause, which `load` checks.

Every pawn's eligible hediffs carry their cause, so a captured raider's wounds
stay explained after recruitment.

**Pending explosions.** The game creates an explosion before it damages its
victims. A second weak table holds the source on the explosion until it
reaches them. `Explosion.ExposeData` saves `oldWoundsBlast` and, for
recognized incoming objects, `oldWoundsIncoming` on the explosion. For a
blast that names its attacker it saves what exploded, as
`oldWoundsExploded…`, or the weapon and its quality, as `oldWoundsWeapon…`.
For a combined blast, `oldWoundsCombinedBy` holds the shared attacker's
thing ID, or zero when no attacker is shared. The field is absent for
ordinary blasts. A pending blast keeps only a weak reference in memory.
After a load, it looks for that ID on its own map and checks visibility
when the wound occurs. If the shooter is missing or on another map,
the lookup keeps the ID for the next save but withholds the weapon and
quality. A third blast cannot restore the missing weapon. With zero for
the ID, different visible shooters can still share a weapon type.
Removing the mod drops this
information on the next save. When damage lands, the wound gets its own
record dated at that hit. The explosion's thing ID distinguishes otherwise
identical blasts in one tick and stays out of the wound's save.

RimWorld already saves the gun and its launch quality on ordinary rounds.
During `Bullet.Impact`, Old Wounds matches the victim, shooter and weapon.
A non-Normal quality in the damage takes precedence. Otherwise the bullet's
own quality applies even to extra damage. A nested impact gets its own
scope. A separate hit on the same pawn with the same shooter and weapon
inside that call can still match.

For `Projectile_Explosive.Explode` and the impacts of doomsday rockets
and hellsphere cannon rounds, the weapon and its quality pass to the
matching blast. The three fires of a doomsday rocket follow the central
bomb. Each wave saves its own source. The ordinary battle sentence can
already name the weapon, so the tooltip does not repeat it on a blast line.

On an armed round, `oldWoundsHadLauncher` records whether the round had
a shooter before saving could clear that reference. This applies to both
ordinary rounds and local Combat Extended rounds.
The flag contains no identity. If the shooter is lost, the round's direct
hit, fragments and blast withhold the weapon and quality in Old Wounds'
record. This does not change a label or sentence supplied by the game. A pending blast
can still name a gun supplied without a shooter from the start
(`oldWoundsAnonymousWeapon`). A later merge cannot restore a withheld
weapon. A round saved before this update can lack the information to
distinguish those cases.

With Combat Extended, ammunition can detonate in place. When the stack
itself is the attacker and the projectile names that same ammunition,
Old Wounds keeps its label with the blast. The live stack takes credit
once. After a save loses the stack, the label applies only if the
projectile still matches and the blast has no attacker or weapon.
Two merged blasts from one stack share it as their attacker, so the label
stays a backup for the combined blast too. Blasts from two stacks of the
same ammunition share only the label.

A blast can set off ammunition in a cell while others in that cell are
still to be hit, and Combat Extended merges it into the new blast at once.
The first blast keeps its own source for those last hits. The new one gets
what both share.
A round fired by burning ammunition follows the usual projectile rules.

An explosive fragment can land and sit on the ground before it explodes.
For a verified fragment, `oldWoundsFragmentOf` holds the parent object's
ID alongside the same weapon or explosive fields as a pending blast.
The ID groups pieces of an event. It never identifies a shooter. On
reload the fragment must still be its own equipment. Its origin can then
pass to its blast and further fragments. The usual visibility check
applies when the damage lands. Ordinary shrapnel has no extra save fields.
An older save cannot supply a missing origin.

A bomblet with a charge of its own is blamed for its blast and fragments.
Old Wounds follows it back to whoever threw it. If a save loses that
person, the wound can still name the trap the bomblet came from. A gun
stays out of the record, and so does the bomblet.

For a Combat Extended shell arriving from another map, Old Wounds matches
one projectile by its definition, launcher, map and entry cell. It keeps
the firing weapon's definition in a weak table and saves its name as
`oldWoundsArtillery` on that projectile. The pending blast has the usual
weapon fields and `oldWoundsFromRound` so it can use them when the
shooter is still known and the local round supplied no weapon. If the
shooter disappears on reload before the first merge, a second shell from
a visible shooter cannot disclose the first shell's weapon. A round
that hits someone directly takes the weapon from the same table. The shell
carries no quality. Neither field changes the wound record.

A unique weapon's grenade or incendiary launcher (Odyssey) is an ability,
and the game gives its round no weapon. Old Wounds notes the equipped
weapon and its quality as `CompAbilityEffect_LaunchProjectile.Apply`
starts. During that call, `Projectile.Launch` identifies the explosive
round by shooter, map, cell, projectile type and target. Nested abilities
have their own scope. When the ability completes, Old Wounds records the
weapon in a weak table only if exactly one such round launched without a
weapon. A canceled launch leaves earlier rounds alone. The round passes
its weapon to its blast when it explodes, which for a grenade is a while
after it lands. The round and the pending blast save the weapon and its
quality in the same fields as above.

RimWorld drops references to destroyed things when it saves. A pending
blast can lose the fire that set off chemfuel, a pawn who died or the
explosive itself. For example, when a colonist steps on an enemy IED,
RimWorld credits the trap. While the trap is the attacker, the tooltip
names it once. Old Wounds saves its label in the same fields it uses for
other explosives, and `oldWoundsExplodedFallback` marks it as a backup for
the attacker. After reload, the wound names the trap alone, whether or not
the trap survived. This also covers a shell that goes off by itself. Old
Wounds skips this backup for a pawn that explodes and omits a
burner's or launcher's weapon if the shooter is lost. Either could identify
a hidden pawn.

#### Action contexts

Contexts are frames on a stack scoped to the current game, the patient and the
action. The code that pushes a frame cleans it up in a Harmony finalizer or
a `finally` block, so an exception still pops the frame and the original
exception is preserved. A platform tick normally closes its frame in the
first postfix and leaves the finalizer to handle exceptions.
The prefix hands the finalizer a token, the
frame's place counted from 1: when another mod's prefix skips the method,
Harmony skips this prefix too, as it takes the pawn, but still runs the
finalizer, which then gets 0 and pops nothing. The innermost frame that
applies to a wound wins over those around it, as a metalhorror's emergence
over the surgical inspection that made it emerge.

| Context | Source | How known |
|---|---|---|
| Damage with an instigator | `DamageInfo` | observed |
| Roof collapse | During `RoofCollapserImmediate.DropRoofInCellPhaseOne`, check the pawn's map and cell when the hit starts. Require anonymous crush damage in the collapse category. | contextual |
| Environmental blast | Match a strike, short circuit, battery detonation, incoming object's impact or the scenario part that makes characters explode on death at `Explosion.StartExplosion`. The [matching rules](INJURY-SOURCES.md#roof-collapses-and-environmental-explosions) restrict the map, position and damage. `DamageWorker.ExplosionDamageThing` identifies the victim. An attacker or weapon on the hit takes precedence. Armor that takes half of sharp damage makes it blunt before the wound is added (`ArmorUtility.ApplyArmor`), so the hit is matched as it is dealt and a blunt wound from sharp damage still counts, here, in unnatural darkness and for a fishing bite, unless the damage ignores armor. The record keeps the damage the wound has. Later fires receive no such attribution. | contextual |
| Blast that names only its attacker | The game blames a colony's IED trap, or chemfuel and shells that anyone sets off, on whoever stepped on or shot it (`CompExplosive.Detonate`), and passes a burner's or a mini-flameblaster's fire on without the weapon (`CompAbilityEffect_FireSpew.Apply`, `Verb_SpewFire.TryCastShot`), as it does the round of a unique weapon's launcher (`CompAbilityEffect_LaunchProjectile.Apply`). What exploded, or the weapon and its quality, is held on the explosion, matched as an environmental blast is and by the attacker the game is about to blame, and goes on the wound beside that attacker. The game's own fields and sentence are never changed. If the game credits the explosive itself, its label is a backup for reload (see **Pending explosions** above). The weapon of a burner or a launcher is the one that gives the pawn that very ability, so a gene's fire takes none. The frame that `Thing.TakeDamage` opens for the blast's hit carries the source, and another attacker's hit inside it doesn't take it. Two blasts one attacker sets off at one moment count as two events, by the explosion's ID. | observed |
| Extra damage inside a hit | A frame on `Thing.TakeDamage` for a pawn, while the game applies damage that names who or what dealt it: an attacker, a weapon, or a hediff that is one. Damage that names none of them, dealt to the same pawn inside it, takes that hit's attacker, weapon, what it hit with and its quality, and keeps its own kind of damage: the extra damage Alpha Animals' rending claws, tusks and bites do to an insect or a mechanoid is the animal's. The game's own hits inside a hit, a blunt hit's stun and a nerve hit's, copy the hit's damage, which names its attacker already. The frame is no context of its own: it changes only what such damage names, for the frames around it as for the fallback. A frame inside the hit sees the damage as it was dealt, so an emergence the hit sets off is still the emergence's; a brain destroyed there as the pawn was downed is "Downed by:" the hit's attacker. It takes such damage for the hit's own doing: damage that another mod deals the same pawn for another reason while the hit is applied, naming no one, would take the hit's attacker too. None of the tested mods does | observed |
| Combat Extended | Old Wounds records the gun and its quality for a bullet and its extra damage on the pawn struck. A separate hit on another pawn cannot borrow that quality. One interception can injure several passengers. Old Wounds checks who was aboard before the pod dropped anyone. Old Wounds follows the source of a fragment through further fragments and explosions, and matches a bruise under armor to the hit on that part. A blow from another direction or one that ignores armor stays separate. A shield riposte gets its quality from the worn shield. A unique weapon must grant the exact EMP ability used to get credit for a pulse. Ammunition that fires on its own is named once, even for its blast and fragments. An explosive round keeps its gun's quality even if the shooter changes weapons. Combined blasts keep only the details all sources share. An electrical burn from an EMP inherits the blast's source. Live shelling from another map can name the weapon. Earlier shelling at a site, including EMP damage, has no known time. An internal burn from burning prometheum names the fuel. The game's damage, injury label and battle sentence stay as they are. Only loaded mods are checked, each method by its exact signature. A missing method gets a warning once. | observed |
| Operation | `Bill_Medical.Notify_IterationCompleted`: patient, doer, recipe and part are captured before the bill is deleted. The outcome comes from the game's own, not from re-running anything: a prefix on `SurgeryOutcome.ApplyDamage` marks the operation failed as a failed outcome deals its damage, which comes before `Recipe_Surgery.CheckSurgeryFail` returns, and that return value marks what is added after it. The operation's is a wound added with no damage, damage that names no one, as the game's own, neither an attacker nor a weapon, and damage naming the doctor as its attacker, as a surgical mod's may, whatever its weapon. Damage naming another attacker, as a trap's or a pawn's that another mod deals then, or only a weapon, a thing's or a hediff's such as an implanted claw, is that attacker's or that weapon's. A surgical mod's tool that hit with no doctor named would read as the tool; no such mod is known. | contextual |
| Generated pawn or map | `PawnGenerator.IsBeingGenerated(pawn)` or a game state other than `ProgramState.Playing`. This covers `AgeInjuryUtility`'s peg leg, ancient pod occupants and simulated killings during map initialization. A mod that runs the same helpers after play resumes can give those wounds an apparent current date and attacker. | pre-existing, date unknown |
| Scars of a pawn the game brings back | `PawnGenerator.RedressPawn` reuses a pawn who left the map and adds the scars their ideoligion asks for by then, through the ritual's own method. `PawnGenerator.IsBeingGenerated` is false there, so a mark on the pawn, while the method runs, says that these scars are from before. It comes ahead of the rule for generated maps below, as the game also brings pawns back while it makes one. The record keeps the scarification without a date, place or performer. "From before Joe was first seen" would be untrue of a pawn the player knows. | pre-existing, date unknown |
| Pawn loaded from a Character Editor preset | A mark on the pawn while the preset gives it its wounds again, which happens when the editor clones a pawn, imports one saved in another game or changes a pawn's race. The preset keeps each wound's kind, part and severity, none of Old Wounds' records, and gives them back with no damage. Damage dealt meanwhile, as by another mod, is recorded as any other, and so is a wound added in the editor one at a time. Patched only where Character Editor is loaded, on its method of that exact signature, `static void (Pawn, string)`; where it is but without it, as after an update that changed it, a warning says once that a preset's wounds will read "not recorded". | pre-existing, date unknown |
| Exposure | Frames on `HediffGiver_Hypothermia`, `HediffGiver_Heat`, `HediffGiver_Terrain` and `HediffGiver_VacuumBurn`. A frame applies only to damage with no attacker and no weapon, neither a thing nor a hediff such as an implanted claw, as each giver deals, and to the parts it destroys, which carry that damage: a hit another mod deals there names its attacker, and a wound added with no damage isn't the exposure's. An anonymous burn with no frame is "burn, cause unrecorded", never guessed as heat. | contextual |
| Ritual blinding and scarification | `JobDriver_Blind.Blind` identifies the performer of an anonymous surgical cut to an eye. `JobDriver_Scarify.Scarify` applies only to a scarification added without damage to the specified part. Its performer comes from the executing scarification toil if its target matches. Hidden or unknown performers are omitted. | contextual |
| Psychic rituals | `AgePawn` for chronophagy and `ApplyOutcome` for philophagy and psychophagy identify anonymous psychic damage to the target's brain. | contextual |
| Bioferrite extraction | The extraction action of `JobDriver_ExtractBioferrite.MakeNewToils` identifies the platform and worker. Only an anonymous surgical cut to the captive with no part specified at `Thing.TakeDamage` counts. A hidden worker leaves no identity. | contextual |
| Electroharvester | During `Building_HoldingPlatform.Tick`, an anonymous electrical burn with no part specified counts only if the pawn is the current occupant and an attached electroharvester has power. Both platform actions check the victim as the hit starts and the damage type again as each wound is added. | contextual |
| Organ decay | At `HediffComp_DestroyOrgan.DoDecayEffect`, a visible case of organ decay identifies the organ. On a living pawn only its loss to anonymous `Decayed` damage on that part with propagation disabled qualifies. On a dead one, as after the ordinary form in a heart, only a `Decayed` injury added to that part with no damage does, or the missing part it leaves. The record dates the loss and retains nothing about how the disease began. Core and Anomaly use the same wording. | contextual |
| Destroyed cryptosleep casket | At `Building_Casket.Destroy`, keep the original map of a cryptosleep casket being destroyed with `KillFinalize`. The casket leaves the map before the injury. Match only a pawn still inside when `HealthUtility.DamageUntilDowned` starts, and only anonymous damage to a specified part with propagation disabled. Deconstruction does not qualify. | contextual |
| Fishing accident (Odyssey) | During the final action of `JobDriver_Fish.CompleteFishingToil`, match a hit on the angler against the current negative catch tick and the outcomes returned by `FishingUtility.GetNegativeFishingOutcomes`. A new letter for the pawn can identify the outcome after the hit. See [fishing outcomes](INJURY-SOURCES.md#fishing-outcomes) for the matching rules and how other mods can affect them. | contextual |
| Found wounded | `DownedRefugeeQuestUtility`, `GenStep_DownedRefugee` and `ThingSetMaker_RefugeePod` prepare a refugee. Only the anonymous, targeted damage from their downing or leg injury helpers counts. The time and place of injury are unknown. | pre-existing |
| Quest injuries | A matching signal to `QuestPart_DamageUntilDowned` identifies its targets for the downing helper. A non-player pawn off the map with no known place or tile gets "found wounded during a quest" without a date. Other targets get "injured during a quest" with the recorded time. | pre-existing or contextual |
| Tutorial | `Instruction_DownRaider.LessonUpdate` identifies the lesson. Only the downing helper's anonymous, targeted damage to an enemy of the player counts. | contextual |
| Unnatural darkness (Anomaly) | `Hediff_DarknessExposure.TickInterval` identifies the exposed pawn. Only an anonymous cut, scratch or bite with no part selected as the hit starts counts. Another anonymous hit dealt inside that one, as by another mod's patch, gets a frame with no context, so that it takes nothing from the attack. This also applies to environmental blasts, roof collapses, fishing, the captive entities' injuries and Void Awakening. Inside a blast that names its attacker, anonymous damage to the same pawn inherits the attacker and the blast source. The tooltip keeps the game's sentence. | contextual |
| Lost part growing back (Anomaly) | Regeneration removes the missing part, then adds a plain wound with no damage. A postfix on `Pawn_HealthTracker.RemoveHediff` notes the part and the tick, so a wound of that kind on that part in the same tick is the regrowth's. This avoids a patch on the health tick of every pawn. The parts directly under it, still missing and with no record of their own, take a copy of the lost part's cause, as the health tab lists them from then on. Only the last part to come back is remembered, over all pawns, which is all the game needs. | contextual |
| Disease part loss | Before `AddDirect` removes conditions on a missing part, check for one visible condition on that part whose current stage has `destroyPart`. Only infer a cause with no damage, last injury or matching action. Show the uncertainty explicitly. | inferred |
| Parts lost after death | `Corpse.IngestedCalculateAmounts` identifies a bite, `JobDriver_ExtractSkull.MakeNewToils` the job's final head removal and `CompHarbingerTreeConsumable.GetNutritionFromCorpse` actual digestion. Each record dates the loss. A visible eater or worker is the performer. | contextual |
| Unmet luciferium need and death acidifier | `Hediff.DoMTBDeath` identifies the brain before death changes the need. Only the visible luciferium addiction in a stage that destroys the brain qualifies. `HediffComp_DissolveGearOnDeath.Notify_PawnDied` identifies direct chemical burns from the visible death acidifier, including a missing part when the burn destroyed it. | contextual |
| Ripscanner and power cell | `Building_SubcoreScanner.KillOccupant` identifies the occupant and brain for an anonymous execution cut. `CompMechPowerCell.KillPowerProcessor` identifies a depleted cell and the direct loss of a part tagged `BloodPumpingSource`, including a drone's core. | contextual |
| Void Awakening | `VoidAwakeningUtility.KillAllFreeEntities` identifies the map. At `Thing.TakeDamage`, check `MapHeld` so carried entities count, exclude platform captives and check the target of the anonymous burn. At wound addition check the same pawn, brain and damage type again. | contextual |
| Metalhorror emergence | A frame on `Hediff_MetalhorrorImplant.Emerge`, which wounds the host with no attacker, often inside a surgical inspection's frame: "a metalhorror emerged", or "a metalhorror emerged during surgical inspection", with the operation's label. Only damage that names no one, neither an attacker nor a weapon, and a wound added with no damage, are the emergence's: damage naming either isn't, nor the operation's around it unless it names that doctor. Nothing of the implant or its source (section 4.6) | contextual |
| Part lost when downed | `CheckForStateChange` rolls death for a downed pawn not of the colony. For one that can't die otherwise (a deathless gene, a hediff that prevents death), it adds a missing brain instead, with the `DamageInfo` that downed them. A frame on `CheckForStateChange` applies only to a missing part added inside it that is a source of consciousness, as the game picks the brain (`BodyPartTagDefOf.ConsciousnessSource`, whatever a race calls the part): "brain destroyed when Bob was downed", then "Downed by:" and the attacker. A brain destroyed by a hit stays that hit's, and so does any other part another mod removes during the check | contextual; the attacker observed |
| Porcupine defense (Odyssey) | A frame on `CompPorcupine.PostPostApplyDamage`, which puts a quill in the torso of the flesh pawn the damage came from, with no `DamageInfo` and no sentence, unless that was a ranged weapon. The pawn may not have been near it: damage with no weapon counts, as from a fire they started, and a blunt hit that stuns is a second hit, so a second quill. The frame opens only where the game adds the quill, by the game's own test, and applies only to that quill: the `PorcupineQuill` def on that pawn's core part with no `DamageInfo`. One another mod adds there with damage of its own is that damage's; one elsewhere, on a ranged hit, or of a def of its own, even with the quill's class, is not recorded. "injured by a porcupine's defensive quills", the animal's kind kept as a def with its label, or "an unseen animal's" when the player couldn't see it (4.6, item 3). A quill from a bite or scratch is the porcupine's, observed | contextual |
| Fallback | "not recorded (<damage type>)", plus a dev-mode log naming the call site once per site, except for hidden hediffs | unrecorded |

#### What gets a cause

| Include | Exclude |
|---|---|
| Visible `Hediff_Injury`, temporary or permanent | Implants, prosthetics, psylinks, mechlinks: not wounds |
| Visible top-level `Hediff_MissingPart` | Diseases, drugs, pregnancy (a Same Room Lovin' pregnancy stays out: tested, 4.8) |
| `VacuumBurn`, explicitly, though it can't scar | Any hediff while it is not `Visible` (section 4.6) |
| Odyssey's `Hediff_PorcupineQuill`, which doesn't heal on its own and usually takes surgery to remove | Other conditions: no cause. One with vanilla's sentence is shown as a wound from before the mod (4.5) |
| | Any of the kinds at left whose def the game doesn't count as bad (`HediffDef.isBad`), as the injury Vanilla Psycasts Expanded puts on a part growing back, which no one dealt. None of the game's own is one |

The in-game tests keep this table honest: each condition Core and the
expansions define is listed, with how Old Wounds handles it, read from the
def by the mod's own rules, in a reviewed list,
`Tests/InGame/Harness/coverage.tsv`. Of the 324 conditions Core and the five
expansions define in 1.7, the 28 that get a cause include every one the game
shows as a wound; 269 others show vanilla's sentence where they have one,
and 27 that can be hidden show nothing (4.6). A game update that adds a
condition, or changes one's class or whether it can be hidden, fails the
tests until the list is reviewed.

### 4.5 Display

1. **Tooltip.** A `Hediff.GetTooltip` postfix adds what vanilla doesn't
   show, in vanilla's gray, with names and the time since in vanilla's
   colors for them, as vanilla's own cause line has them. If vanilla's
   "Cause:" line is present (live log entry, or as another mod makes it
   show: 4.8), the mod keeps the sentence and adds the time and place
   details. For an identified environmental blast, it adds a line such as
   "Blast source: lightning strike" because the sentence can say only that a
   blast hit. Without a sentence the source appears once on the cause line.
   For a trap or another explosive somebody set off it says "Blast source:
   IED trap", and for a burner "Blast source: hellcat rifle (good)". Without
   a sentence those read "an IED trap, set off by Vex" and "Vex, with
   hellcat rifle (good)", each with the attacker's description. If the entry
   has expired but the injury still has vanilla's sentence
   (`combatLogText`), the mod shows that sentence as the cause. The mod's
   own line and the settings preview use `OldWounds.CauseLine` with the
   whole cause in `{CAUSE}`. Without a translation they use the game's label
   and a colon. Where there is no sentence the mod shows the saved cause,
   once:

   > Cause: Vex (pirate gunner, Red Fang Band), with revolver (good)
   > 12th of Septober, 5502 (1 year, 2 quadrums ago) · age 34 · at New Hope

   The weapon is left out where the injury's own label already names it
   ("Gunshot (revolver)"), unless the cause hit with something else, as a
   later injury merged into it can. With no attacker, the weapon is the cause.
   With the debug view on, the block goes before vanilla's debug text.
   Any other visible condition with vanilla's sentence gets what a wound
   from before the mod gets (4.7), from vanilla's fields alone: the
   sentence once the log drops the entry, and "On record for". Only a
   condition whose def can never be hidden gets it (4.6, item 6). A
   sentence of spaces only counts as none, for wounds too. Vanilla
   writes one on the psychic shock a shock lance adds
   (`CompTargetEffect_PsychicShock`), and through `AssociateWithLog` on
   every hediff a damage's result holds: the eye conditions a melee kick
   adds (`Verb_MeleeApplyHediff`, the `KickMaterialInEyes` tool of sand,
   dirt, mud, gravel and water terrain). Conditions vanilla adds with no
   sentence get nothing: toxic buildup, Anomaly's dark psychic shock, a
   psychic shock from neural heat. Nothing is saved for these. Odyssey's
   porcupine quills are wounds instead (4.4): one from a bite or scratch
   (`additionalHediffsThisPart`) has the sentence and the porcupine as its
   attacker, and one from its defense the defense's frame. Another mod's condition with a sentence is shown by the same
   rule, which reads only the def; a mod with its own rules on what a
   condition discloses, beyond the def's visibility, may still need
   support of its own.

   A tooltip another mod's prefix replaced, by skipping
   `Hediff.GetTooltip`, or emptied is that mod's, and gets nothing:
   Harmony runs postfixes when a prefix skips the original, so the
   postfix takes `__runOriginal`. A mod that removes text in a postfix of
   its own is not detected.
   A wound from pawn generation reads "unknown, from before Mara was first
   seen" using the pawn's current name. Rescue and quest arrivals can read
   "found wounded" or "found wounded during a quest". None has an injury
   date. A probable disease reads "probably caused by carcinoma". A confirmed
   loss to organ decay reads "organ decay". A casket injury reads
   "destruction of a cryptosleep casket". Fishing injuries read "fishing
   accident" with the translated letter title in brackets when known. Other
   unknown causes say "not recorded", with the damage type if known. A brain lost as
   its owner was downed says what downed them on a line of its own: "Downed
   by: Vex (pirate gunner, Red Fang Band), with revolver (good)". The lines
   put names and labels in as they are, where the game's formatting would
   capitalize what follows a colon ("Further damage: Extreme heat"). A
   placeholder with more, as a translation may need, such as
   `{COUNT_numCase ? … }` for a language's plural forms or
   `{CAUSE_indefinite}`, is resolved by the game's own reading of that one
   placeholder, and a function such as `{lookup: …}` by the language's, still
   with nothing capitalized. The language's finishing touches apply to the
   whole line except for `OldWounds.CauseLine`, which inserts the finished
   description or battle log sentence without applying those rules again.
   A placeholder naming no argument of its text stays as written.

   A place's name shows as it was recorded. The language's finishing touches
   would change the letters in it: English writes "Sector An east", every
   language makes one space of two, and German drops an apostrophe. They see
   only its first letter and its last two, with a mark of the mod's own
   between, so the words beside it still take the form it needs, as French's
   "de" before a vowel. Where they change even those letters, that text stays
   without them. A line that a translation starts with the place isn't
   given a capital. A form a translation asks for, as `{lookup: {PLACE}; …}`,
   is still given. The names of people and factions in the cause line take
   the finishing touches whole, as in the game's own texts.

   Placeholders can be inside another's options or a function's arguments, as
   the game's own translations nest them. The game fills those in first and
   then splits the options at each colon, and a function's arguments at each
   semicolon, so a colon in "operation by Mara: remove part" would end an
   option, and the text would come out empty. Here the options are told apart
   as the translation wrote them: a mark of the mod's own stands for each
   placeholder in them while the game chooses, and only the one chosen is
   filled in. A function's arguments are split before anything goes in them.
   At any depth, the first closing brace ends an escape that starts with
   `{{`. The next separator belongs to the surrounding text.

   An attacker, a doctor, a performer (who ate a part, extracted a skull or
   bioferrite, blinded or scarified), a porcupine and the patient are put in
   as nouns, plain text that knows whether it is a name. `{NAME}` is the text alone,
   and `{NAME_indefinite}` and `{NAME_definite}` add the language's article
   to a label ("a warg") and treat a name or a number as the game treats a
   name. So the text decides the article, and a language with none, or one
   that needs a case, isn't given the English way. `{NAME_gender}`, with
   choices or alone, and the pronouns go by the gender of the one named, or
   for a label by the word's, from the language's own lists. The patient is still in the game,
   so `{PAWN_…}` takes all that a pawn does in the game's own texts.

   Colors go on last. A language's finishing touches and its lookup tables
   read the letters next to each other and whole words, and a color's tag
   around a name would hide both: French would keep "de Alix" for a
   highlighted Alix and write "d'Alix" for a plain one. So a text is
   finished without its tags, which then go back around the same words, the
   same of their occurrences where there are several. Where they can't, as
   where the language changed the name itself, the text is finished with its
   tags in it. A function gives another form of a text: the tags go back by
   what stayed the same at its start and its end, on the whole of a name in
   another form, and on a weapon's quality after another form of the weapon.

   A form keeps the capitals a table or a translation gives it. Only a word a
   lookup has no entry for is put back as it was, as Russian's lookup gives it
   in lower case: the table itself says whether it has one.

   Two texts are put together from more than one label: a weapon and its
   quality, and an attacker's kind and faction. Each has a key of its own,
   so that a translation can order and punctuate them. So does the cause
   line itself, `OldWounds.CauseLine`, "Cause: {CAUSE}". Only for a language
   without a translation of it is the line put together in the code, from the
   game's own word "Cause" and a colon, as `Hediff.GetTooltip` does.

   The display also reads vanilla's fields at draw time, so values set after the
   addition (a metalhorror's emergence fills the source fields after the
   damage returns) still show. It never parses translated text and never
   changes `GetCombatLogInfo`, which also drives log navigation. Immutable
   fragments are cached per cause. The whole block is kept too, for the last
   16 wounds shown (the health tab shows a tooltip for each wound in a row),
   until the tick, the game's cause line, the cause or its merges, the
   language, a quality label, the patient's name or gender, whether the wound's label
   names each cause's weapon (another mod can change the wound's source) or
   the settings change: the
   game asks for a tooltip's text several times a frame, so the elapsed time
   is recomputed once a frame while the game runs, and not at all while it's
   paused.

2. **Row click** is vanilla's: jump to the Log tab while the entry is alive.
   There is no history view, since there is no history.

3. **Settings** (Options > Mod options) decide how the time line reads:
   which of its three parts it shows (when, the age then, where), in what
   order, and what goes between them, by default the translation's " · ".
   The "when" part is the date with the time since, the time since with the
   date, the date only or the time since only, kept as one part so its
   brackets stay with it. The time since gives the two largest units, as
   vanilla writes periods in a pawn's age; the largest only; or a decimal,
   as vanilla writes them elsewhere ("1.6 years", "3.2 days", no
   quadrums); under an hour it is "just now", where vanilla would write "0
   hours". "On record for" follows the time since. The line's first letter
   is made a capital, whichever part comes first. The exception is a
   translation whose place text starts with the place itself: where that
   part comes first, the name stays as it is.

   Two switches, both on as the mod ships, color text as vanilla does.
   Names: a named attacker, doctor or performer, and the patient of a
   pre-existing wound or of a part destroyed when they were downed, in
   vanilla's name color, and vanilla's battle log sentence with the colors
   vanilla gave its names; an attacker, doctor or performer without a name,
   "a warg" or "Paramedic 1", stays gray, which is why a cause records
   whether each is a name. A cause saved before it recorded the doctor's
   counts its doctor as named, as all were taken to be then. The time since: the period, or "just now", in vanilla's color
   for times, which vanilla gives periods but not dates. Text is put
   together from translations' raw text, since converting a translation to
   a string strips every tag, colors included.

   The settings are display only: a cause keeps raw ticks, the longitude,
   the age (section 4.3) and plain names, and the text is built from them
   when drawn (the cause's text is cached per language, name setting,
   quality label, which a mod can color and recolor, as Quality Colors
   does, and whether the wound's label names the weapon; one that names the
   patient isn't cached with the cause), so a change applies to every wound
   at once, old ones included, and nothing about it is saved with a game. They're kept in RimWorld's Config
   folder, in a file the game names by the mod's folder and class, so a
   translation can change the mod's name in Options without losing them. The separator is saved in brackets, since the game reads XML
   without its whitespace, which would empty a separator of spaces.

   The page offers switches, arrows and a separator field, not a free-form
   template such as `{DATE} ({AGO} ago) · age {AGE}`, for three reasons.
   Each part is a translated phrase with its own word order (`{PERIOD} ago`
   is `vor {PERIOD}` in German), which a template typed in one language
   would break in another. A part with nothing to show, such as the place of
   a pawn hurt off any map, would leave a template's separator dangling,
   unless it had a syntax for optional parts. And a mistyped token would
   break the tooltip, while a list of parts can't be set wrong.

   Where the page doesn't fit its window, as at a large UI scale or in a
   translation that takes more lines, it scrolls, in one column: the
   game's listing would otherwise go on in a second column, to the right,
   where the window cuts it off. The labels' column is 200 wide, or as wide
   as its longest label, as a translation's may be, as long as that leaves
   260 for the controls beside it; each button has its usual width, or what
   the longest label it can show takes, up to the edge of the page. A
   switch's label longer than the column takes more of its row, which has
   nothing else on it, and stays on one line.

With Compact Hediffs or Nice Health Tab, which draw the health tab their
own way, the block shows in their tooltips too (4.8).

### 4.6 Hidden information (Anomaly)

Some Anomaly mechanics depend on the player not knowing: whether a colonist
carries a metalhorror, who infected them, what attacked from the dark. The
mod must not weaken that.

1. **Hidden conditions get nothing.** A hediff that isn't `Visible` gets no
   cause recorded or shown, and no dev log. The metalhorror implant is not a
   wound and is excluded anyway; its `ImplantSource` is never read or stored.
   A hidden injury merging into a visible one adds nothing to it.
2. **Late discovery shows only the discovery.** A wound added while it
   isn't `Visible` gets a hidden marker instead of a cause, so once it is
   visible it shows no cause and no date: never its hidden onset, source or
   attacker. The marker also keeps the existing-save fallback (section 4.7)
   from dating it by `tickAdded`. Where the game replaces the condition of a
   part lost this way, the new one gets the marker, but neither the sentence
   nor the time (4.4). A "noticed on <date>" line is left for phase 2.
3. **Unseen attackers stay unseen.** If the instigator is hidden from the
   player when it strikes (`InvisibilityUtility.IsHiddenFromPlayer`), the
   cause is "an unseen attacker", with no name, kind or faction. So is an
   animal whose defense leaves a quill (4.4): "an unseen animal's defensive
   quills", with no kind. Only a sentence vanilla itself wrote, which the
   player could already read in the log, is shown as is.
4. **An operation frame credits only the operation.** `Bill_Medical` calls
   `MetalhorrorUtility.Infect` inside the same method as the operation. The
   implant it adds is hidden and excluded, so the operation is never blamed
   for it, and nothing hints that it happened. A metalhorror that an
   inspection makes emerge wounds the host inside the operation: those wounds
   are the emergence's (5), and only the inspection's own incision is the
   operation's.
5. **Emergence is its own cause.** A metalhorror emerging calls
   `DamageUntilDowned`, with no attacker. Its wounds read "a metalhorror
   emerged", or "a metalhorror emerged during surgical inspection" where an
   operation made it emerge: never the implant's source or anything else about
   the infection, and never the doctor. It isn't "found wounded" either, a
   label only for the named refugee and quest callers.
6. **A condition that can be hidden gets no sentence.** A condition that
   isn't a wound has no cause, so no hidden marker (2) to say it was hidden
   when its sentence was written; a sentence naming a hidden source would
   tell it once the condition shows. Rather than save a marker for these,
   only a condition whose def can never be hidden gets the game's sentence
   (4.5): no stage with `becomeVisible` false, a class whose `Visible` is
   `Hediff`'s or `HediffWithComps`', and no comp overriding
   `CompDisallowVisible`. None of vanilla's conditions with a sentence can
   be hidden. The rule reads the def, once per def, so three ways another
   mod could hide a condition are not detected: patching `Visible`, adding
   a comp that hides it to the condition at runtime rather than to its
   def, and changing the def's stages or comps after Old Wounds first read
   them. No mod known does any of them; they are left until one is
   reported, as covering them would take more than a display-only rule.
   The rule is the mod's: while the battle log still has the fight, the
   game's own cause line shows the sentence, as for any condition (4.5).

Tests for these run in the Anomaly-only and all-expansions configurations
(section 6).

### 4.7 Existing saves

No migration pass. A hediff without an `oldWounds` node falls back to
vanilla's fields at draw time:

- `combatLogText` verbatim, plus the source fields.
- A positive `tickAdded` gives "On record for <period>": how long the game
  has had the hediff, not a date. A pawn's wounds from its making have the
  tick it was made, often long before anyone saw it, so a date would read as
  the injury's. Zero or a missing value is ambiguous: no line.
- Neither, on a wound whose def can be hidden (4.6, item 6), as one another
  mod adds hidden: with no hidden marker, which only the mod saves, the
  sentence or the time may be from while it was hidden. Damage merged into
  it since, shown, still is. The rule is the mod's: while the battle log
  still has the fight, the game's own cause line shows the sentence, as for
  any wound (4.5).
- Otherwise "not recorded". A later injury merged into such a wound gives it a
  cause that records only what merges from then on (`Evidence.BeforeMod`). The
  wound itself still falls back as above, and the merges read "Further damage:
  extreme heat", or "Further damage recorded 3 times, the last: extreme heat":
  "made worse since" would have no since, and the count is only of what the
  mod saw. As in the other merge lines, the latest follows a colon, which reads
  right whatever it is: "not recorded (burn)", or "operation by Mara: …".
- `lastInjury == SurgicalCut` supports "surgical cut" at most. Blinding,
  prosthetic bookkeeping, failed operations and amputations all produce it.

### 4.8 Compatibility and cost

- **Harmony is a hard dependency.** About.xml declares `brrainz.harmony` in
  `modDependencies` and `loadAfter`, unlike Same Room Lovin', which uses it
  optionally. The harness temporarily hides Harmony from the game's dependency
  lookup in memory. It checks the Mods page warning names Harmony, then restores
  the lookup and checks the warning clears and the load order is unchanged.
- Prefixes, postfixes and finalizers. No transpilers.
- **Each patch class goes in on its own,** as Harmony's `PatchAll` puts
  them in one after another, but so that one that fails is reported once and
  leaves the others in place, and the outposts' finder is still registered
  after them. A patch on another mod's method that fails after an update of
  it costs what that patch does, and no more: wounds are recorded with the
  rest.
- **A summary in developer mode.** As the game finishes starting, once every
  mod's static constructors have run, so that a finder another mod registers
  from one of its own is counted, Old Wounds puts one message in the log:
  its version, the methods it patched and any patch class that failed, the
  other mods it uses, and the mods whose finders of a pawn's place are
  registered, in the order they are asked. In the game alone it reads `[Old
  Wounds] 1.1.0, as started (shown in developer mode):`, then, each on a
  line of its own, `Patched 66 method(s):` with their names, `Other mods:
  none that Old Wounds uses is loaded` and `Finders of a pawn's place: 0`.
  Without developer mode it says nothing. It lists Old Wounds' own patches
  only. Another mod's patch on one of those methods is in Harmony's list
  too, but that says nothing of what it changes: a prefix may do nothing, or
  skip the method. A mod Old Wounds can use is treated in one of three ways.
  One not loaded is passed over without a word. One loaded and used, which
  for a patch means Old Wounds' own is on its method, is named in the
  summary, with what Old Wounds does with it. One loaded but without the
  class or method Old Wounds looks up, as after an update of it, is warned
  of once, naming what goes without it, and named in the summary as not
  used. A finder that throws or gives a world object it can't use is passed
  over for the next (4.4): the wound keeps its cause, without the place
  where no finder gives one. Recording a cause depends on none of them.
- **Tested with other mods** (`python3 -I Tests/run.py game --with-mod`, the tests'
  [README](Tests/InGame/README.md)). Quality Colors (Continued): `main`
  checks that the tooltip keeps its color for a weapon's quality. Releases
  run this group with Core alone and with all expansions. Vanilla
  Expanded Framework alone: all seven configurations pass as without it.
  With Vanilla Weapons Expanded and its Heavy Weapons on it: five of their
  weapons, each fired through its own verb as a colonist ordered to attack
  fires it, from beyond its minimum range: a battle rifle, two flamethrowers
  and a missile launcher with the framework's own projectiles, and a mortar,
  four of them with the framework's own verbs. Each wound records the shooter
  and the weapon with its quality, none is made worse by the shot that made
  it, and a burn from the fire a flame starts records whoever the fire says
  lit it. Not the
  swarm missile launcher, whose missiles' wounds record the shot too: a
  colony saved after they hit logs an error from the framework as it loads,
  whether Old Wounds is loaded or not. Compact Hediffs, which redraws the
  health tab's list of conditions, with Compact Hediffs 1.7 fix: `core`
  passes as without them, and the preview scene, staged with them, shows the
  cause block in the tooltip of the row Compact Hediffs draws for the missing
  leg, under its own tooltip for the part. The game lists Compact Hediffs as
  made for an older version, but loads it. Three cut scars on one head, from
  three fights, which it lists in one row, show three tooltips under its own
  for the part, each with its own cause, date and time since, as the game's
  own health tab does for wounds with one label (`python3 -I Tests/run.py game --preview
  --grouped`). The game places such a stack whole, below the mouse, else
  above it, else against the bottom of the screen, and never scrolls or
  splits it (`TooltipHandler.DoTooltipGUI`,
  `GenUI.GetMouseAttachedWindowPos`). The cause block makes each tooltip
  taller, so a long stack runs off the top: with five cut scars on one head,
  at 1.5x on 1920 x 1200, the part's tooltip and the top of the first scar's
  are off the screen. Known, and left as it is (the table of fixed issues).
  Nice Health Tab (`Andromeda.NiceHealthTab`), which draws the health tab
  its own way, with a figure of the pawn beside the list, and can draw its
  older design or the game's own tab instead: `core` passes as without it.
  With the three cut scars, staged in each of the three (`python3 -I Tests/run.py game
  --mod-config` picks one), the scars' row and the figure's head each put up
  the three scars' tooltips on the screen, each with its own cause, date and
  time since, under its own tooltip for the part where it has one. None is
  up twice, and none has the cause line twice. A wound the battle log
  describes wasn't staged there; `main`, which checks that its tooltip has
  the cause line once, the game's sentence or the mod's, passes with Nice
  Health Tab loaded. Medical System Expansion 2 (`MSE2.Core`), which keeps
  the parts under a prosthesis, so that a bionic arm comes with a bionic hand
  that can be wounded and lost on its own: `core` and `all` pass as without
  it, and `main` checks its own case: a cut on the bionic hand records its
  attacker, and the shot that takes the bionic hand off, which the health
  tab then lists, records the shooter and the weapon, kept through a load.
  That shot had no cause until capture asked the tab's own list of missing
  parts (4.4; Appendix B). Character Editor (`void.charactereditor`), which
  edits pawns and saves them as presets, to clone one or load it in another
  game: `core` and `all` pass as without it, and `main` checks its own case.
  The clone it makes of a pawn has her wounds again, but the preset keeps no
  record of them, so each reads as a wound the clone arrived with, from
  before it was first seen, with no date; the pawn keeps hers, and a wound
  added in the editor is recorded at its time. Until capture took a
  preset's wounds as such, each read "not recorded", dated the moment the
  preset was loaded (4.4, context table; Appendix B). Elite Bionics
  Framework (`V1024.EBFramework`), which gives each body part its own
  maximum health, as a bionic part more than a natural one of its kind:
  `core` passes with it and Medical System Expansion 2, with nothing in the
  log. It logs an error for any mod that asks a part's def for its maximum
  health, the same for every part of a kind. Old Wounds never does; the
  tests did, to shoot a part off, and now estimate a part's full health
  from the game's own reading of its health, which has the framework's
  change. The game rounds that reading, so the estimate can be half a point
  under, which the shot's margin covers (Appendix B). Vanilla Outposts Expanded (`vanillaexpanded.outposts`), on
  Vanilla Expanded Framework, whose outposts keep a colony's pawns away from
  its maps: `core` and `all` pass as without it, and `main` checks its own
  case: a wound dealt to a pawn at an outpost records the outpost's name and
  tile, with the date there, kept through a load. Until capture asked the
  outposts, it had no place and no date (4.4; Appendix B). EBSG Framework
  (`EBSG.Framework`), which gene mods build on, and whose Workshop page
  lists conditions that damage or take off chosen body parts: `core` and
  `all` pass as without it, and `main` makes such a condition, as a gene mod
  would, and checks its case. The leg it takes off and the arm it damages
  have no attacker and no weapon, only its own kind of damage, so each reads
  "Cause: not recorded (genetic damage)", once. The framework's "outgoing
  damage factor" stat, at 2, doubles a pawn's cut, which still names the attacker.
  Character Development (`ferny.characterdevelopment`), which rewards a
  pawn's fulfilled wants, among others with an immune system boost or the
  quirk of walking fast, each a condition of its own: `core` and `all` pass
  as without it, and `main` checks that neither condition gets anything
  from Old Wounds. Vanilla Psycasts Expanded (`VanillaExpanded.VPsycastsE`),
  on Vanilla Expanded Framework, which adds psycasts and needs Royalty:
  `Royalty` and `all` pass as without it, and `main` casts four of them. A
  brain burn from psychic shock records the caster. A zap of ball lightning
  records the ball lightning as what struck, and its tooltip gives the
  game's battle log line, which names the caster. Regrow limbs puts a pawn
  in a coma that grows a lost part back: the loss goes, with its cause, and
  the part comes back, with every part under it, each with an injury of the
  mod's own, "regenerating", which no one dealt and the game doesn't count as
  bad: no wound, so it gets nothing (4.4, "What gets a cause"). A cut on the
  regrown part is a cut of its own. Its resurrection heals every wound
  before the pawn comes back, so none keeps its cause; the game's own
  resurrection keeps scars, each with its cause, which `main` checks in
  every configuration. The coma, the psychic shock and the finger the caster
  sacrifices are conditions, not wounds, and get nothing. The tests'
  reviewed list holds the mod's conditions that are wounds or shown as
  wounds, and the framework's. Alpha Animals (`sarg.alphaanimals`), on
  Vanilla Expanded Framework, which adds many animals, with bodies and
  attacks of their own: `core` and `all` pass as without it, and `main`
  wounds one animal of each of its bodies. A cut and a shot that takes a
  part off are each their attacker's, and the parts lost with a part
  record nothing, as on the game's own animals; the smallest die of the
  cut. Its animals' attacks name the animal as the game does, wild, one of
  the colony's own or a bonded pet, and so does each of its kinds of damage,
  on every wound. Its rending claws, tusks and bites do extra damage to an
  insect or a mechanoid, as their descriptions say, which names no one of
  its own: done during the animal's hit, it is the animal's too (4.4, action
  contexts). Its one lasting burn is in the tests' reviewed list. With
  Vanilla Psycasts Expanded too, `Royalty` and `all` pass, and the reviewed
  list holds the malevolent eye of its ocular psycast, an infection that
  shows as a wound but that no one dealt. Expanded Prosthetics and
  Organ Engineering - Forked (`vat.epoeforked`), which adds prostheses,
  organs and synthetic tissue that mends scars, with Elite Bionics
  Framework, which it supports: `core` and `all` pass as without them, and
  `main` does its operations. A mended scar goes, with its cause, and a
  failed mend leaves it as it was. A prosthesis in place of a wounded or
  lost part takes the wound or the loss away, with its cause, and gets
  nothing itself. A failed mend or install wounds the patient as the game's
  failed operations do. An organ taken out records the operation, and so
  does taking out the one put in its place. None of its conditions is a
  wound, as the reviewed list says, and it replaces eight of the game's
  prostheses with its own, which the check of the game's conditions logs.
  Humanoid Alien Races (`erdelf.HumanoidAlienRaces`), which race mods build
  on, with a race the tests bring, as it comes with none (`Race/`): `core`
  and `all` pass as without them, its changes to humans included, and `main`
  wounds the test race, whose people have four arms, two hearts, a head of
  their own kind and a tail they fight with. A cut on the tail and the shot
  that takes it off record their attackers. A lost arm is recorded as the
  one of the four it is, and an amputation names that arm, also after a
  load. A shot that takes off the head records who fired it, on the corpse,
  and a strike from the tail names the attacker and the tail. No race mod
  has been tested. The game offers skull extraction only on its own kind of
  head, so a race with another never has that cause. Same Room Lovin'
  (`githubcreaker.SameRoomLovin`), whose lovin' can make a pregnancy:
  `Biotech` and `all` pass as without it, and `main` has its lovin' make one.
  It gets nothing from Old Wounds, also after a load and once Old Wounds is
  back after a save made without it, and it leaves the cause of the mother's
  earlier cut as it was.
  Combat Extended (`CETeam.CombatExtended`) has checks in `core` and `all`.
  They cover direct shots, extra damage, armor, shield ripostes, beanbags,
  venom, taser stabs, ammunition ignited by fire, pod interceptions,
  fragments, shells, a weapon change before impact, internal burns on a
  mechanoid and injuries left by earlier artillery fire. The same IED and
  rocket are tested in both orders, with explosion merging enabled and
  disabled. A third blast cannot restore a detail lost in a previous
  merge. The charges of two shells from the same gun retain the shooter
  and weapon. The EMP cases cover a trap, a weapon swap, merged rounds
  and earlier shelling. With Odyssey they also cover an EMP pulser and
  the same ability used independently of the weapon. Both underbarrel
  launchers fire from a unique rifle. After a switch back to the main
  barrel and a change of rifle, the blasts and grenade fragments must
  still credit the original rifle and its quality. The harness checks
  the dead passenger of a destroyed pod again on load. For live artillery
  from another map the harness checks direct hits, blasts and fragments
  with and without a known weapon. It reads the saved weapon onto a fresh
  projectile. It also reloads a shell and a bullet in flight after the
  shooter loses the original rifle and equips a replacement of a different
  quality. A separate run checks the renamed rifle with Quality Colors.
  The checks also cover a weapon's extra burn after a rifle swap,
  independent blows during the armor check, two generations of explosive
  fragments from a thump cannon and the merger of two delayed blasts.
  The rifle test also deals a separate burn to another pawn during
  impact. It must keep the new rifle's quality. Merged blasts from guns of
  different qualities must omit the quality in either order and on reload.
  A Core group with Vanilla Expanded Framework, Vanilla Weapons Expanded
  and Heavy Weapons loads all five weapons and checks molten slag and its
  blast. The charged rocket gets a longer lane, away from other test pawns.
  Its blast once killed Ari's copy before the save. Before each weapon, the
  harness removes spilled fuel, cleans soaked pawns and puts out fires.
  The rocket check compares the bystanders' wounds and severity
  independently of the mod's records.
  The flamers use shorter lanes. If an attack fires no shots, Wes
  retries in a fresh lane at the same distance. Wes cannot be a
  Pyromaniac. The thought for using the handheld mortar
  can otherwise trigger a search beyond the game's supported radius with
  Combat Extended.
  With Anomaly a hidden shooter dies before a save. After reload neither
  the bullet, the grenade nor its fragments may disclose the dropped guns.
  The same save holds a landed thump cannon fragment with a running fuse.
  Its blast must name the cannon on a lost arm when the shooter survives.
  With Anomaly a second fragment loses its shooter and must omit the gun.
  Saving unfinished explosions
  can cause Combat Extended to log errors on load, even without Old
  Wounds, so the harness removes unfinished blasts before saving. It
  saves the mod's fields, discards the in-memory source and restores the
  fields for single and merged blasts with visible, hidden, absent and
  off-map shooters. A visible
  shooter's shell cannot reveal the weapon of a missing shooter, whether
  the save came before or after the first merge.
  A separate check of earlier artillery fire found no way for a player
  or faction to send explosive fragments to an unloaded site with the
  tested mods. A thump cannon fires locally. With Vanilla Weapons Expanded,
  the charged rockets are for a handheld launcher. In a Core game with
  both mods and Vanilla Expanded Framework, none of the 52 projectiles
  available across 17 turret guns or the seven projectiles across nine
  faction response lists carried explosive fragments. If a mod adds that
  route, a delayed explosion from earlier shelling can hit after the map
  opens. A controlled test with a charged rocket (BB) gave those wounds
  the current date. The earlier shelling rule ends with generation.
  RimHUD (`Jaxe.RimHUD`), which shows a pawn's details in a taller pane of
  its own: `core` and `all` pass as without it, and in the preview scene the
  health tab's tooltips for the missing leg and the three cut scars each have
  their own cause, date and time since, once. The tooltip of the health bar
  in RimHUD's own pane lists each part and condition in a line and isn't the
  wound's tooltip, so it has no causes. These three were tested on
  2026-12-23, when Compact Hediffs, with its 1.7 fix, and Nice Health Tab,
  with the list in each of its three designs, were tested again, with `main`
  and `load`, and gave the same results as before.
- **"Who shot my leg off?"** (`packageId` `Tixiv.WhoShotMyLegOff`), and its
  1.7 port (Workshop 3852896621), which keeps that package ID. As their
  Workshop pages say, they
  show the game's cause line on a wound once the battle log has dropped the
  fight, and add how long ago to it. Old Wounds asks what the game's cause
  line shows through `HealthCardUtility.GetCombatLogInfo`, as
  `Hediff.GetTooltip` does, rather than reading the wound's fields, so that
  any mod's change there is counted and the sentence isn't given twice. With
  that mod loaded, where the line holds more than the sentence, Old Wounds
  leaves out its own time since: the date, age and place stay, and a wound
  from before the mod has no "On record for". The settings page says so in a
  red box at the top, and the log once as the game starts, in developer mode
  or not. A condition that can be hidden then shows the game's sentence
  through that mod, which Old Wounds alone leaves out (4.6, item 6). The
  in-game tests check this with the original loaded. The port passed the
  same checks on 2026-12-17, with the same results; the release groups run
  only the original, as with both subscribed the game logs an error.
- **Cost**, measured with `python3 -I Tests/run.py game --perf` (the tests'
  [README](Tests/InGame/README.md#the-benchmark) has the method and the
  figures, from three runs on 2026-12-14, each of its own build; the memory
  figures are estimates): in a battle of 40 colonists against 80 raiders, 5,000 ticks, Old
  Wounds' own code took about 0.3% of the battle's time (40 ms of 12 s in one
  run), and 5 to 8 ms of a 0.4 to 0.8 s save. Capture runs on additions, about
  8 to 13 µs for each hediff addition, and the eligibility check runs first.
  Most of the time, though, is the exposure frames (action contexts, above),
  which every pawn's cold, heat and terrain checks open every 60 ticks, battle
  or not: under half a microsecond each. The battle's 655 causes held 164 KB
  of memory, about 250 bytes each, and 444 KB of a 19 MB save. The battle
  played out the same with the mod and without. Starting the game and loading
  a 12 MB colony with 702 causes take as long either way, within the runs'
  spread; Old Wounds' own part of the load is 12.5 ms of 3.7 s, and the heap
  after it is 0.8 MB larger. Loaded, a cause takes about 610 bytes once its
  tooltip has been shown, as its strings are its own copies. A wound's tooltip
  whose lines are built anew takes about 6 µs more than without the mod, as
  the time since is built for it; the game asks for a shown tooltip's text
  about six times a frame, and the lines are kept until the tick moves
  (section 4.5), so a tooltip up adds about 10 µs a frame while the game runs,
  and 3 to 5 µs while it's paused. A larger battle, 103 colonists against 200
  raiders (`--perf 3 --large`, on 2026-12-23), gave much the same: 0.48% of the
  battle's time, 0.025 ms a tick on average. Its 1,876 causes held 1.5 MB of
  memory and 1.5 MB of a 27 MB save. Loading them took 0.3 s of 10.5 s, about
  170 µs each on a busy Mac, a larger share than before.
- RimWorld 1.7 runs on the Waylith engine and .NET 10. The build setup of
  [Same Room Lovin'](https://github.com/githubcreaker/rimworld-same-room-lovin)
  (`net10.0`, references to `Assembly-CSharp`, `UnityStubs`, `Waylith` and
  Harmony's 1.7 `0Harmony.dll`) carries over, and so can its `Tests/InGame`
  harness.

## 5. Phases

1. **First release:** capture on `AddDirect` with merges, storage on the
   hediff, the hidden-information rules, the tooltip and the fallback for
   existing saves. Contexts: damage with an instigator, operations with
   outcomes, generated pawns, exposure, refugee and quest injuries, disease
   inference, Ideology rituals and three Anomaly psychic rituals. The
   [injury source checklist](INJURY-SOURCES.md) includes organ decay, injuries
   to captive entities, casket destruction, Odyssey fishing accidents,
   roof collapses, environmental blasts and injuries at or after death.
2. **More attribution.** Other Anomaly entities remain candidates.
   Duplicated pawns are built (4.3).
3. **Extras:** settings (the time line's are built: section 4.5),
   translations, coexistence with "Who shot my leg off?" (built: 4.8).

## 6. Testing

Configurations: **Core only, all five expansions, and each expansion
alone** (seven in all). `python3 -I Tests/run.py game` runs the
[Old Wounds harness](Tests/InGame/README.md) with the pinned shared runner.
The guide lists what each scenario checks, two of them in a game in German. If
a bug points at a specific combination of expansions,
[coverage.tsv](Tests/InGame/Harness/coverage.tsv) lists the conditions each one
defines and those that need another expansion too.

The first release's tests cover 1 (without the cures), 3, 4 (the removal is of
the bionic arm), 5, 6 and 7, and the unseen attacker. Since then: an
emergence, during an inspection and not; a deathless raider's brain; and
merges into a wound from before the mod. Then 2, with a healer mech serum, a
biosculpter's regeneration cycle and the scarless gene; cold and heat, from the
race's own givers; the other metalhorror cases; and each expansion's sources
below, vacuum in a space map in orbit among them. The main scenario also
checks ritual performers, refugees and crashed pods, quest injuries before
arrival and on the map, a kidney lost to carcinoma, organ decay, surgery or
a shot, a heart whose decay kills, and the three psychic rituals. With Anomaly it also checks the
accelerated form of organ decay, manual bioferrite extraction, an
electroharvester burn, interrupted digestion and corrosive spray. The
reload scenario checks unnatural darkness after the battle leaves the log.
With Anomaly it checks an arm, a hand and fingers as they grow back, too, and
in every configuration a hand and fingers lost before the arm.
In Core it checks the raider the tutorial downs and characters that explode
on death.
The main and reload scenarios check injuries from casket destruction and,
with Odyssey, six fishing accidents. The orbit map also tests ancient pod
occupants and simulated killings while a new map is being made. It runs
the corpse steps for rooms, settlements, gravship wreckage and, with
Anomaly, distress calls. The harness checks executions, roof collapses,
electrical faults, lightning strikes, falling objects, traps, explosives set
off by damage and weapons that spray fire. It also saves explosions before
they reach their victims and checks the injuries on load.
Both scenarios also inspect [injuries at death and changes to corpses](INJURY-SOURCES.md#injuries-at-death-and-changes-to-corpses).
The checks include an eater hidden from the player, a meal one tick after
death, a power cell running out in both a mech and a drone, and a devourer
carried during Void Awakening.
A gene that prevents scars has nothing to test,
as no scar forms.

In every configuration:

1. **Bob's arm.** A pawn with a hand scar loses the arm to a named shooter
   with a rifle. The missing arm shows the shooter, the rifle, the date and
   the place. The hand scar is gone. Installing a bionic arm clears the cause
   from the tooltip and the save. Removing the bionic leaves the shoulder
   missing with the removal operation as its cause. The harness saves and
   reloads the colony at each step, starting with the scar.
2. **Healing clears.** A cut heals fully; a scar is cured (biosculpter,
   healer mech serum where available). Nothing remains in the tooltip or the
   save.
3. **Merges.** Two burns from different sources on one part: first cause,
   most recent, count. Repeat with a tended injury, which doesn't merge.
4. **Operations.** Success, failure, and a removal-only operation.
5. **Expired log.** Advance the clock past the cutoff and add 20 later
   battles. The log keeps the fight through the nineteenth and drops it on
   the twentieth. Discard the attacker, save and reload. The wound keeps
   the cause and original date, and the game's sentence appears once.
6. **Old save.** Load a save made without the mod: fallback text only, no
   invented surgeon, attacker or date.
7. **Removal.** Remove the mod from a copy of a populated save, load, save,
   reinstall. Count errors and log size.

With Anomaly (Anomaly alone and all expansions):

- An undiscovered metalhorror: nothing in any tooltip, and no dev log.
  Then a successful inspection, a failed one, an infected surgeon operating,
  and an emergence.
- An attack by an unseen entity: "an unseen attacker", no identity.

In every configuration, each condition Core and the loaded expansions
define is checked against the reviewed list of how Old Wounds handles it
(4.4, "What gets a cause").

In every configuration, the developer summary the game logged as it started
is checked against what is loaded, and the patch classes are checked to go
in one at a time, a failing one leaving the next in place (4.8).

Each other expansion alone exercises its own injury sources: Royalty
(a psylink given directly and one granted by the outcome of a bestowing
ceremony), Ideology (blinding, scarification, biosculpter cures),
Biotech (genes that prevent or cure scars, sterilization failures), Odyssey
(vacuum burns, orbit and surface places).

A release runs these tests on the files of its download, extracted from the
ZIP players get, rather than on the build in the repository, first with
Harmony alone in every configuration, then with the other mods whose checks
matter most. Each launch checks that the game loaded Old Wounds from that
copy. [Tests/Release/README.md](Tests/Release/README.md) describes it.

## 7. Relation to "Who shot my leg off?"

Old Wounds was inspired by Tixiv's mod, and is written from scratch with
none of its code.

The two mods do exactly two things the same way, which any mod that shows a
wound's cause and age has to: both read vanilla's `combatLogText` (the
battle log's sentence, stored on the hediff) and `tickAdded` (the tick at
which the hediff was added). They are the only fields in which vanilla
keeps who caused a wound and when it was added (section 2); its other fields
name only the weapon or the kind of damage, which the wound's label already
shows. So there is no other way to do either. Everything else differs:

| | "Who shot my leg off?" | Old Wounds |
|---|---|---|
| Cause shown | The game's battle log sentence, where the game wrote one | Its own record, taken as each wound is added, for combat, operations, exposure and the other sources in [INJURY-SOURCES.md](INJURY-SOURCES.md); the game's sentence where it exists |
| Kept in the save | Nothing of its own | A cause in each wound's save data, and the source of an explosion that hasn't finished |
| Time | How long ago, only with the game's sentence, on a row of the health tab that holds a single wound, and where the game recorded when it added the wound | The date, age and place, recorded when the wound happens; for wounds saved before the mod, how long the game has had them |
| Conditions covered | Any with the game's sentence, such as psychic shock from a psychic shock lance, which it keeps showing | The same for the sentence, except a condition of a kind that can be hidden (4.6, item 6); a cause of its own only for wounds: injuries, scars, missing parts and Odyssey's porcupine quills (sections 4.4 and 4.5) |

## 8. Name

**Old Wounds**, chosen 2026-12-13. Repository: `rimworld-old-wounds`.
`packageId`: `githubcreaker.OldWounds`,
after the existing mods' ids; the Harmony id is the same.

Also considered: Scar Tissue, Patient History, Wound Ledger.

A quick web search found no RimWorld mod named Old Wounds. Search the
Workshop itself, and check the package id, before publishing.

## 9. Decisions

1. Don't mirror a summary into vanilla `combatLogText`. (Settled in
   revision 2.)
2. A cause lives as long as its condition; healed and replaced parts keep no
   history. Every pawn's live wounds carry their cause. (Revision 3;
   replaces the earlier archive for player-relevant pawns.)
3. The attacker's side is out of scope. Without an archive it could only
   list wounds still present on other pawns.
4. Tests: Core only, all expansions, each expansion alone. (Revision 3.)
5. Installed prosthetics and implants get no "installed by" text: they are
   not wounds.
6. The merged hit's vanilla sentence is not passed on to the receiver
   (section 4.4). The mod's own capture of the merge covers it.
7. Existing saves get "On record for <period>", not a date (section 4.7).
8. The time line's settings are switches, an order and a separator, not a
   free-form template (section 4.5).

## 10. First release

First built 2026-12-13 as version 0.1.0
(`Old Wounds/1.7/Assemblies/OldWounds.dll`) and numbered 1.0.0 for the release.
Departures from the proposal above, each now described where it applies:

- Child `MissingPart`s the health tab doesn't list are skipped: in the game
  alone, those under a missing part or at or under an added part (4.4). One
  lost before the part above it keeps its record.
- Merges don't pass on the incoming object's battle sentence (4.4).
- With a live log entry, the mod adds the date, age and place, not attacker
  details; with an expired entry, it shows vanilla's sentence as the cause
  (4.5).
- A wound added while hidden gets a hidden marker; "noticed on" waits for
  phase 2 (4.6).
- Existing saves show "On record for", not a date (4.7).
- Coexistence with "Who shot my leg off?" wasn't built: About.xml declared
  the two incompatible (phase 3).

Since then, the time line's settings (4.5), from phase 3. A wound less than an
hour old now reads "just now", not "0 hours ago". Then the decimal time since
and the highlighting of names and the time since (4.5); causes recorded before
it don't know whether their attacker was a name, so it stays gray. Then the
fixes from a review of the build (appendix B): merges with a hidden injury,
the weapon of a later merged injury, a renamed pawn's pre-existing wounds,
weapon quality when the damage doesn't say it, and frames under another mod's
skipping prefix. Then the open findings, worded as recommended after the
review: an emergence's own cause, further damage to a wound from before the
mod, and a brain destroyed as its owner was downed. The damage's own quality
now comes before the weapon in hand. Then coexistence with "Who shot my leg
off?" (4.8), in place of declaring the two incompatible.

## Appendix A: review disposition

| Review finding | Disposition |
|---|---|
| Capture at `AddHediff` loses the destroying injury and older scars; nested adds, null part, merges | **Accepted, simplified in revision 3.** The `MissingPart` gets its cause from its own nested `AddDirect` call, and losing the scars is now intended. Merges handled in section 4.4. |
| Merges: one hediff, several events; seven merging defs in Core | **Accepted**; the earlier count of four was wrong. |
| Archive, closure and pruning can't wait for phase 2 | **Moot** in revision 3: there is no archive. |
| Separate evidence from inference; no false surgeons or heat burns | **Accepted.** Principle 2 and the context table. |
| Hidden conditions must never leak (metalhorror) | **Accepted** and expanded: section 4.6. |
| `GameComponent` removal dumps the ledger twice | **Accepted** (verified in `ScribeExtractor`). Storage is a child node of each hediff. |
| Leave `combatLogText` untouched | **Accepted**, with one exception since: a lost part's own sentence and time go back on the condition the game replaces it with (4.1, principle 4). |
| Tooltip: add only missing details; keep log navigation | **Accepted.** Grouped-row clicks and the history view are moot without history. |
| Explicit inclusion rule; `VacuumBurn`; pregnancy | **Accepted.** Implants are now excluded entirely. |
| Harmony as a hard dependency; finalizers in the "no transpilers" claim | **Accepted.** |
| "Negligible" cost is unmeasured | **Accepted**, and since measured: section 4.8. |
| Disease cause via a `RestorePart` prefix can't prove causation | **Adjusted:** an *inferred* cause with a strict match, labeled as inferred. |
| Run all 32 DLC configurations | **Replaced:** Core, all, and each expansion alone. |
| Compatibility testing on RimWorld 1.7 | **Partly complete.** Medical System Expansion 2, Character Editor and the official Combat Extended release have been tested (4.8). Multiplayer and Surgery Improved were still awaiting compatible releases at the last check on 2026-12-23. |

## Appendix B: implementation review

A review of the first release's build (commit `76375a9`, 2026-12-14)
reproduced these in the game. Each was checked against the build since.

| Review finding | Disposition |
|---|---|
| A hidden injury merging into a visible one shows its cause | **Fixed.** No vanilla injury does it, as only injuries of one def merge; a mod's could. A merge where either wound isn't `Visible` adds nothing (4.4, 4.6). Tested with a hidden burn. |
| A metalhorror emerging during a surgical inspection is credited to the operation | **Fixed** (4.6, item 5): the emergence has a frame of its own, "a metalhorror emerged during surgical inspection", and only the inspection's incision is the operation's. Tested with an inspection and with an emergence outside one. |
| A later hit merging into a wound from before the mod is lost | **Fixed** (4.7): the wound gets a cause that records only the hits since, "Further damage: extreme heat", under "On record for" and the game's sentence where it has one. Tested with and without a sentence. |
| A Deathless pawn's missing brain reads as a direct hit | **Fixed** (4.4, context table): "brain destroyed when Bob was downed", then "Downed by:" and the attacker. It names no gene, as a hediff that prevents death does the same. Tested with a deathless raider (Biotech). |
| "Who shot my leg off?" doubles the tooltip | **Fixed** (4.8): Old Wounds reads the game's cause line as the game does, so the sentence shows once, and with that mod loaded leaves its own time since to it; the settings page and the log say so. Tested with the original, and once with its 1.7 port. |
| A part with several wounds of one kind, or one label, shows a tooltip for each, stacked; the cause block makes each taller, and the game neither scrolls nor splits a stack, so five cut scars on one head run off the top of the screen at 1.5x on 1920 x 1200, with Compact Hediffs or without (a later review) | **Known** (4.8). Left as it is: the game places every tooltip, any mod's included, and changing that could break other mods. Seen with `python3 -I Tests/run.py game --preview --grouped` staged with five scars; three fit. |
| After a change of the game's language, an implant weapon or a body part group used with no tool is named twice, once in the old language: only its label was saved, and the game's own wound label follows the language (a later review) | **Fixed** (4.3): their defs are saved too, labeled and compared by def; a tool's label stays text, as the game keeps it, so it still matches. Tested on Dan's wounds from Zed's power claw and teeth, the labels changed as a new language would. |
| An exposure frame claims any wound on its pawn, as a hit with an attacker that another mod deals during the exposure (a later review) | **Fixed** (4.4, action contexts): an exposure frame applies only to damage with no attacker and no weapon, not limited further by damage type, which a mod may change. Tested with Zed's cut, and a cut added with no damage, inside Oz's heat. |
| Another mod's skipping prefix pops an outer frame | **Fixed** (4.4, action contexts). Tested with a skipping prefix on the heat check inside an operation. |
| A later merged injury's weapon is left out | **Fixed** (4.5). Tested with three later burns: another weapon, a weapon with no attacker, and the label's own. |
| A renamed pawn's pre-existing wound keeps the old name | **Fixed** (4.5). Tested within one tick. |
| The damage says Normal quality when nothing set it | **Fixed** (4.3). Without a verified shot, prefer an explicit non-Normal quality in the damage, then a weapon of the same kind in hand. Tested with a legendary rifle in hand, with and without a quality in the damage, and a revolver with no attacker. |
| Changing guns in flight could give an ordinary bullet or blast the replacement's quality | **Fixed** (4.3, 4.4). The tests switch rifles after launch, switch or drop incendiary launchers and check the quality on a merged burn after a reload. |
| A pending ordinary shot could name a hidden shooter's gun after the game lost the shooter | **Fixed** (4.4). The save includes a bullet and a round in flight, a spreading blast and a control blast without a shooter from the start. |
| A direct explosion of stored ammunition could lose its name with Combat Extended | **Fixed** (4.4). The test reloads the blast's saved fields without the stack and also tries a different projectile. |
| Two merged blasts from one stack of ammunition could name it both as the attacker and as what exploded, with Combat Extended | **Fixed** (4.4). Tested with one stack and with two, and after reloading the saved fields with and without the stack. |
| A blast that set off ammunition beside a pawn could lose its source before it hit that pawn, with Combat Extended | **Fixed** (4.4). The test drops a stack in the victim's cell and checks the wounds from the first blast. |
| A part another mod removes during the downing check reads as lost when downed (a later note) | **Fixed:** the downing frame applies only to a source of consciousness, as the game picks the brain. Tested with an arm a test patch removes there. |
| A condition that isn't a wound loses the game's sentence with the log entry (a later note) | **Fixed** (4.5): a visible condition with vanilla's sentence gets the fallback a wound from before the mod gets, with nothing saved, unless it is of a kind that can be hidden (section 4.6, item 6). Tested with a psychic shock lance's shock and sand in the eyes added with no sentence. Porcupine quills were tested here too, until they got a cause of their own (next row). |
| A porcupine quill, which doesn't heal on its own, has no cause of its own, and one from the porcupine's defense shows nothing (a later note) | **Fixed** (4.4): quills are wounds. One from a bite or scratch is the porcupine's; one from its defense is the defense's, from a frame on `CompPorcupine.PostPostApplyDamage`. Tested with both, a second defense quill merging into the first, and a save and load. A healer mech serum, Anomaly's unnatural healing or losing the part can also take a quill, and its cause goes with it. |
| The defense's quill (a later review): its wording implies a direct attack, an animal the player can't see is named, another mod's quill added during the defense is the defense's, and another quill reads as making it worse | **Fixed** (4.4, 4.5, 4.6 item 3): "injured by a porcupine's defensive quills", as the damage may come from afar, as from a fire; "an unseen animal's" when the player couldn't see it; only a quill on the core part with no damage is the defense's; and the merges count quills. Tested with each: the unseen animal with the game's invisibility comp on a test condition, and the other mod's quills from a test postfix, one with damage of its own on the torso and one with none on an arm. |
| The defense's frame still opens where the game adds no quill, as on a ranged hit, and a mod's own quill def with the quill's class matches it (a later review) | **Fixed** (4.4): the frame opens only by `CompPorcupine`'s own test (a flesh pawn, and no weapon, a melee weapon or a body part), and matches only the game's `PorcupineQuill` def. Tested with the test postfix adding a quill on a ranged hit, and one of a test def with the quill's class. |
| A condition that was hidden when its sentence was written reveals it once it shows (a later review; another mod's condition) | **Fixed** (4.6, item 6): only a condition whose def can never be hidden gets the game's sentence, with nothing saved, so "Who shot my leg off?" shows the sentence on some conditions Old Wounds doesn't. Tested with a test def whose first stage is hidden. A comp that hides it added at runtime, a def changed after it was first read, or a patch on `Visible` is not detected: **known**, until a mod that does one is reported. |
| Another mod's tooltip prefix that skips the game's method has its text added to (a later review) | **Fixed** (4.5): the postfix takes `__runOriginal`, and leaves an empty tooltip alone. Tested with a prefix replacing and emptying a wound's and a psychic shock's tooltips. |
| A sentence of spaces only gives an empty cause line (a later review) | **Fixed** (4.5) for the mod's own fallback: it counts as none. While the battle log has the fight, the game prints its own cause line, empty for such a sentence, and the mod adds nothing more, as another cause line would be a second heading. |
| The README's example isn't what a logged wound shows | **Fixed:** the README says when the mod's own line shows. |
| Source fields the game sets late don't rebuild a cause | **Kept.** Vanilla's own label shows them (4.5). |
| A wound with no known place is dated at longitude 0 | **Fixed** (4.3): with no longitude, the line has no date, only how long ago and the age. Tested on a pawn taken off the map. |
| The tests check less than they say | **Fixed:** the save check finds each test wound's node by its load ID and counts bytes, not characters, and the load compares every field a cause saves, the latest merged cause's included. The expiry check still drops the log entry by hand. |
| The cause's save version isn't read | **Kept** until the format changes. |
| Into a merged copy's wound with no cause, from before the mod, a copy the pawn was made with merges only if it brings events, so with no events the result depends again on which the game copies first (a later review) | **Fixed** (4.3): a copy the pawn was made with always merges into a wound with no cause, and comes first. Tested with a second pair of burns on Bea's leg, with nothing merged into the one from before the mod. |
| Damage that names only a hediff as its weapon, as an implanted claw with no attacker, which no vanilla damage is, counts as naming no one: it isn't attributed, and an exposure frame may claim it (a later review) | **Fixed** (4.4): one test of whether damage names who or what dealt it serves both, and counts such a hediff. Tested with a power claw's scratch with no attacker inside Oz's heat. |
| The test of the language file's keys leaves out the settings preview's example weapon (a later review) | **Fixed.** |
| Harmony's DLL is found from a relative install folder against the shell's working folder, while the game's DLLs are found from the project's (a later review) | **Fixed:** from the project's folder too. Checked with a relative install folder from three working folders, and built from one. |
| The settings page doesn't scroll, so where it doesn't fit its window, as at a large UI scale or in a longer translation, Reset is cut off (a later review) | **Fixed** (4.5): the page scrolls, in one column. The game's listing had gone on in a second column, to the right, where the window cut it off. Tested in a window too short for the page: it scrolls, and Reset, below the window, shows once scrolled to. |
| The highlight switches' labels have only the labels' column, though nothing is to their right, so a longer translation would wrap and be cut off (a later review) | **Fixed** (4.5): a label too long for the column takes more of its row, on one line. Tested with a long label put in for the check. |
| The build finds Harmony only on macOS, a Debug build has no debug symbols, and a comment names a deploy test that doesn't exist (a later review) | **Fixed:** Harmony's DLL is found from the game's install folder, in the Workshop folder of the same Steam library, on every system (only macOS is tested); a Debug build writes its symbols, in `bin/Debug/`, and a Release build still none; the comment no longer names the test. |
| The tests' README says frostbite, heat and vacuum burns and cured scars aren't tested, though they are, and no test reads a kept battle log sentence with names not highlighted (a later review) | **Fixed:** the note is gone, and the check is added. |
| Translations can't use the game's grammar on a placeholder, such as `{COUNT_numCase ? … }` for plural forms or `{CAUSE_indefinite}`: the text fills placeholders itself and would leave these in the tooltip as they are (a later review) | **Fixed** (4.5): a placeholder with a sub-symbol is resolved by the game's own reading of it, one placeholder at a time, so nothing is capitalized and nothing put in is read again; one the game can't resolve is logged once. Tested with keyed strings added for the check, using `{COUNT_multiple ? … }` and `{CAUSE_indefinite}`, as English has no plural forms beyond the two. |
| A name holding a later placeholder of its text, as a doctor named "{OPERATION}", has that placeholder filled in inside it (a later review) | **Fixed**: a text's placeholders are filled in one pass, as the game's own formatting does, so what is put in is never read again; a placeholder with nothing to fill it stays. Tested with a doctor named "{OPERATION}", an attacker named "{DETAILS}" and a faction named "{WEAPON} Union". |
| A weapon quality the game can't label, as one a removed mod added, makes the game's label throw, and the wound loses its whole block (a later review) | **Fixed**: such a quality is left out, the weapon shown without it, and a mod that labels its own qualities still has them labeled. Tested on a cut whose cause has a quality past legendary: the cause shows, and nothing is logged. |
| On a wound from before the mod, "most recently from" reads badly before a cause that isn't a noun, as "not recorded (burn)" (a later review) | **Fixed** (4.7): "Further damage recorded 3 times, the last: …", as the other merge lines read. |
| A weapon with no loaded def and no saved label reads as its quality alone, "with (good)", as the settings preview's example would where a mod removes the game's assault rifle (a later review) | **Fixed** (4.3): such a weapon is left out, and the preview's example has a label of its own in the language file, used where the rifle is gone. Tested on causes naming a def that doesn't exist, with a label and without, and on the preview's example pointed at it. |
| A colony's animal or mech, which the game numbers, "Polar bear 12", is recorded as an attacker or doctor only as what it was, "a polar bear", which can't tell one of many apart, though the battle log and the patient's text keep the number (a later review) | **Fixed** (4.3): the number is kept, not in the color for names, with the faction and without the kind; a cause recorded before keeps what it has. Tested with a scratch from the colony's numbered rat, and in the Biotech configurations with an unnamed Paramedic's failed operation. |
| A mech that operates, which with Biotech a Paramedic can, is shown by its label in the color for names, as if a person's name (a later review) | **Fixed** (4.3, 4.5): a cause records whether its doctor is a name, as for an attacker, and a doctor no one has named isn't in that color. The game numbers a colony's unnamed mechs, "Paramedic 1", which, as for animals, is no name. Tested in the Biotech configurations with a Paramedic's failed operations, before and after it is renamed. |
| Of a duplicated pawn's merged copies, one from before the mod and one made with the pawn, neither with an event of its own, the first is still whichever the game copies first (a later review) | **Fixed** (4.3): the one made with the pawn comes first, as it was recorded as the pawn was made, before any wound with no cause. Tested with Bea's list reversed before duplication. |
| A duplicated pawn's merged copies take the first cause from whichever the game copies first, so a mod that reorders the pawn's list reverses them (a later review) | **Fixed** (4.3): the histories combine by time, a wound from before the mod or made with the pawn first. Tested with a pawn's list reversed before duplication, and with a burn from before the mod copied second. |
| The duplication and heat exposure tests put the game's clock back, so the colony was saved with wounds the game dates after its clock (a later review) | **Fixed**: no saved wound is dated after the clock. The time line's test moves the clock forward and back again with no wound added; those tests move it forward only. Checked: before the save and after the load, no test wound is dated after the clock; after the load and the reinstall, the duplicated pawn's copy of a wound from before the mod still shows how long the game has had it. |
| A duplicated pawn's wounds kept apart on the original lose history when they merge on the copy, and a copy hidden on the new pawn gets its original's cause (a later review) | **Fixed** (4.3): a merged copy adds every event it recorded, with the latest of either wound's, and a copy hidden when added gets a hidden marker. Tested with burns kept apart by tending: one with a merge of its own, and one from before the mod with a recorded merge; and with a test injury class hidden on the copy only. |
| A duplicated pawn's copied wounds are dated at the copy | **Fixed** (4.3): a postfix on `Hediff.CopyFrom` gives each copy a copy of the original's cause, applied when the copy is added. Tested with the game's duplication of a pawn with an attributed cut two days old, a merged burn, and a cut from before the mod, which stays without a cause. |
| No performance benchmark | **Since measured:** section 4.8. |
| A wound of a kind that can be hidden, saved without the mod or with its hidden marker lost, shows the game's sentence and how long the game has had it once revealed, which may be from while it was hidden (a later review; another mod's wound) | **Fixed** (4.7): such a wound shows neither, only damage merged into it since. Tested with a burn of a test def hidden at first, revealed with its marker removed, before and after a named burn merges in, against an ordinary burn in the same state. |
| An operation's or an emergence's frame claims any wound on its patient, as a hit naming an attacker that another mod deals then (a later review) | **Fixed** (4.4, context table): damage naming someone other than the doctor as its attacker is that attacker's. Tested with Zed's cuts inside an operation, an emergence, and an emergence inside an operation, against cuts naming no one and the doctor's. |
| One injury merging into two wounds, which the game allows where another mod leaves them apart, updates only the last (a later review) | **Fixed** (4.4): every receiver is noted, and each gets its own copy of the contribution. Tested with two burns left apart by a tend then untended, with the pawn's list in order and reversed, and with a hidden receiver after a visible one. |
| The cached cause line keeps whether the wound's label named the weapon, which another mod can change by changing the wound's source (a later review) | **Fixed** (4.5): both caches are keyed on it. Tested by clearing and restoring a burn's source within one tick. |
| A placeholder inside another's arguments, as the game's own Russian and Romanian translations write them, or a function, reaches the tooltip as written (a later review) | **Fixed** (4.5): such a placeholder goes whole to the game's reading of one placeholder. Tested with `{COUNT_multiple ? {COUNT} hits : one hit}`, a name holding a placeholder inside one, and placeholders naming no argument. |
| A saved weapon quality beyond the game's range wraps round to another, as 259 to "good" (a later review; a damaged save) | **Fixed**: one outside the range is left out. Tested with 259. |
| The test runner moves aside any installed mod that names Old Wounds, Harmony or a `--with-mod` mod as a dependency, and leaves behind a relative symbolic link it moved, with only a warning (a later review) | **Fixed** (original shell runner): only a mod's own `packageId` counts; the entries moved are listed, each goes back as it was, a link included, and a run that can't put one back fails. Tested in a throwaway install with a stand-in for the game: a mod that only depends on Harmony, a duplicate, a relative link with the parking folder at another depth, an interrupted run and a name back in Mods before the end. |
| Harmony's folder or a `--with-mod` one inside Mods is moved aside before it is copied, and the build doesn't use the given Harmony (a later review) | **Fixed**: the copies are made first, and both builds get Harmony's DLL from `HARMONY_DIR`. Tested in the throwaway install with both inside Mods. |
| A run can pass while testing less than it was asked to: an expansion not installed is skipped, and nothing checks the mods the game loaded (a later review) | **Fixed**: each test mod logs the active mods, which must be the list the runner gave the game, and a configuration that can't run, or a run with none, fails. |
| The benchmark gives the save's size in characters as KB, and its tooltip sample as wounds (a later review) | **Fixed**: sizes are in bytes, the sample is called visible hediffs, the memory figures are called estimates, and the release also lets go of the causes the tooltip cache holds. The figures in the tests' README from before are in characters, within 0.1% of the bytes for a save of plain text. |
| A custom `OW_TEST_DIR` loses any `savedata` folder already in it (a later review) | **Fixed**: the runner marks the save-data folder it makes, and won't delete one without the mark. |
| The runner deletes a `--with-mod` mod's or Harmony's `PublishedFileId.txt` from the original when its `About` folder is a symbolic link, and a link left at a copy's name passes the check for leftovers, then is deleted (a later review) | **Fixed** (original shell runner): those mods are copied with every link followed and the ID left out, so nothing is deleted from a copy; anything at a copy's name, a link included, stops the run first, and the run deletes only the copies it made. Tested in the throwaway install with Harmony's and a mod's `About` linked, in a run that passes and one that fails, comparing the originals before and after; with a link leading nowhere at a copy's name; and with one inside a `--with-mod` mod, which stops the run. |
| An operation's or an emergence's frame claims a hit naming only a weapon, as a rifle's or an implanted claw's with no attacker (a later review) | **Fixed** (4.4, context table): only damage naming no one, or for an operation its doctor, is the procedure's; the weapon's hit is the weapon's, also in an emergence inside an operation. Tested with a rifle's cut and a power claw's in each frame, against the cuts naming no one, Zed's and the doctor's. |
| Duplication counts twice an injury that merged into two wounds the copy then merges (a later review) | **Fixed** (4.3, 4.4): each receiver notes the injury by the game's ID for it, and the copies count it once. Tested with Lou's two burns apart, Ash's merged into both, duplicated: "Made worse 2 times since". |
| One blast whose pieces land on one part, or a failed operation that wounds one part twice, reads as the wound made worse since by the same cause, just now (found with a missile from Vanilla Weapons Expanded) | **Fixed** (4.4): a merge of the same moment and cause as the wound's latest isn't counted. Tested with a frag grenade split in three on one torso, and an operation's two crush wounds on one kidney. |
| Two sources the cause line describes the same, as two mini-turrets or two fires, hitting one wound in the same tick count as one event (a later review) | **Fixed** (4.4): the same event also needs the same source, by the game's ID for it, which is never saved. Tested with two fires on one arm. |
| A piece of one event that merges into a wound already holding that event, and into another wound too, isn't noted as shared, so duplication counts the event twice (a later review) | **Fixed** (4.4): the receiver notes it as shared all the same. Tested on Ari, whose treatment wears off between the first of a burn's four pieces and the others. |
| The tests of other mods' weapons launch the projectile directly, bypassing the weapon's verb, from closer than two weapons' minimum range, and accept a wound with no weapon from any of them, or a count of merges a shot couldn't give; the failed-operation check never marks the operation failed (a later review) | **Fixed**: each weapon fires through its verb, from beyond its minimum range; only a flamethrower's burns may lack the weapon, and with no flame a wound has fewer merges than shots (since replaced by a closer watch, below); the operation is marked failed. |
| An event in several pieces that merge into two wounds is noted as shared once per piece, so duplication subtracts it more than once, down to a negative count (a later review) | **Fixed** (4.4): every piece of an event notes one ID, the event's. Tested on Ari with four pieces, and after a save and reload, duplicating her again. |
| Where an event's pieces merge into different wounds apart, so its wounds take different IDs for it, unifying them leaves the other IDs in the shared lists, and duplication can subtract the event twice (a later review) | **Fixed** (4.4): every wound on the pawn with one of the other IDs takes the chosen one. Tested with three burns apart, given three pieces that merge into one, two, then all three, tried in three orders. |
| The weapons tests accept a latest merge from the wrong attacker, and bound merges by every shot fired, missed bursts included, so a piece counted twice can pass when a later shot lands (a later review) | **Fixed**: the latest merge must be the shot's too; with no flame, each wound's count of merges is watched tick by tick, never rising in the tick the wound was made nor by more than one in a tick, and burst by burst, by no more than that burst's shots. |
| With Character Editor, the wounds of a pawn it clones, or loads from a preset, read "not recorded", dated the moment the preset was loaded: the preset keeps none of Old Wounds' records, and capture took each wound as a new one (a later review, testing with it) | **Fixed** (4.4, context table): while a preset gives a pawn its wounds again, capture records each as one the pawn arrived with, from before it was first seen, with no date. A wound added in the editor one at a time is recorded as any other. Tested on Oda, cloned with Character Editor; the check failed before the fix. |
| Damage dealt to a pawn while a Character Editor preset gives it its wounds back, as by another mod, reads as a wound from before the pawn was first seen (a later review) | **Fixed** (4.4, context table): only a wound given back with no damage is taken as one the pawn arrived with. Tested on Oda's clone, with a cut dealt as the preset's first wound came back, before the others; the check failed before the fix. |
| The reload comparison leaves out the test pawns kept among the world's pawns, as Character Editor's clone, so a lost cause there would pass (a later review) | **Fixed**: it compares their wounds too, and a check finds the clone's among them; that check failed before the fix. |
| With Elite Bionics Framework, every run of `main` logs an error from it, which fails the run: the tests asked a part's def for its maximum health to shoot a part off, which that mod reports, as it can't tell one part from another (found testing with it) | **Fixed:** the tests estimate a part's full health as its health left plus the injuries on it, from the game's own reading, which has the framework's change. Old Wounds itself never asked. Tested with the framework and Medical System Expansion 2, whose bionic hand it gives more health; with the tests before the fix, the framework alone failed the run on the error. |
| With Vanilla Outposts Expanded, a wound dealt to a pawn at an outpost has no place and no date: the game places such a pawn on no map, in no caravan and on no tile (found testing with it) | **Fixed** (4.4): a finder for Vanilla Expanded Framework's outposts names the outpost, and the wound records its name and tile, and so its date; other mods can add finders for their own world objects. Tested on Sol, at an encampment; the check failed before the fix. |
| A finder another mod adds can give a world object destroyed since, whose name the wound then records, or one on a tile the world doesn't have, as a tile's validity tests its ID alone: on a layer the world doesn't have, the game's lookup throws, which loses the wound's whole cause; past its layer's tiles, the game logs an error and gives no center, and the wound records the object at longitude 0 (a later review) | **Fixed** (4.4): only an object in the world, not destroyed, on a tile the world has counts, and any other is passed over for the next finder; the longitude is read under the finders' error handling. Tested on Wyn, off the map, with a test finder giving each of the three before one giving the colony; the checks failed before the fix. |
| The check that no test wound is dated after the clock leaves out the pawns at an outpost, which the reload comparison counts (a later review) | **Fixed:** both take one set of every test pawn, wherever the game holds it. Tested with Sol's wound at the camp dated far ahead of the clock, which the check then reports, at the save and after the load. |
| The tests' estimate of a part's full health can be half a point under its maximum, as the game rounds a part's health, while their comment said it never was (a later review) | **Fixed:** the comment, and 4.8, call it an estimate. Twice it past the health left is still well past what the game needs to destroy the part. |
| The outpost checks are skipped when no outpost def is found, so a framework update that renamed its outposts' class would pass unnoticed (a later review) | **Fixed:** with Vanilla Outposts Expanded loaded, finding no outpost def fails a check. Tested with the class name changed for a run. |
| Now and then, in `all`, the settings page's clicks on its first row miss: the game draws each message on screen over every window for 13 seconds, newest at the top, and the messages `main`'s checks leave, a dozen at most, stack down the screen's left side to the page's first row (found in the test runs) | **Fixed:** the tests clear the messages as the page opens and before each click, as one can come with the game paused under the page, and a click that misses names the window under the mouse. Tested with seven messages posted as the page opens, which made the same clicks miss before the fix. |
| With Vanilla Expanded Framework or Character Editor loaded, but without the class or method Old Wounds looks up there, as after an update of it, the outposts' finder or the presets' patch is left out without a word; and the finder took a `Has` that takes any thing, not only a pawn (a later review) | **Fixed** (4.4, context table): a warning says once what goes without it, and the finder takes only a map parent with a `bool Has(Pawn)` of its own. Tested on outpost classes of the harness's own, each wrong in one way, and on a method Old Wounds itself lacks; with the checks of the lookup and the warning taken out for a run, those checks failed. |
| The tests never had a finder throw (a later review) | **Tested:** a finder that throws is passed over for the next, which gives the colony, and its exception is reported once, naming the finder. While it runs, the report goes to the harness, as an error in the log fails a run. With the finders' error handling taken out for a run, those checks failed. |
| A pawn held by a world object, as by transport pods in flight or by another mod's object that holds its pawns as the game's own holders do, has that object's tile, so its wound had a date but no place: finders were asked only for a pawn on no tile (found writing the guide for mod authors) | **Fixed** (4.4): finders are asked for any pawn on no map and in no caravan. Where the game gives the pawn a tile, only an object on that tile counts, and the tile and date stay the game's. Tested on Wyn, held by a world object of the harness's own: with no finder for it, the cut has its tile and date and no place, as the colony's finder, on another tile, is passed over; with one, its name too. The second check failed with the lookup before the fix; without the rule for the tile, both did, each cut taking the colony's name. |
| Now and then the finders' checks, and with Vanilla Outposts Expanded the outpost's, find no tile for the world objects they add: they took a passable, free tile 2 to 6 tiles from the colony, whose tile changes from run to run, and some have none (found in the test runs) | **Fixed:** with none near, they take the first passable, free tile in the world. Tested with the near search turned off for a run. |
| With Medical System Expansion 2, a bionic hand shot off, which the health tab lists, has no cause: capture skipped a missing part at or under an added part, as the game alone never lists one, and that mod lists the parts of a prosthesis (found testing with it) | **Fixed** (4.4): capture skips a missing part only where the health tab's own list of missing parts, made again at the end of each addition, leaves it out, so it follows a mod that changes the list; in the game alone the two agree. Tested on Ike, with Medical System Expansion 2; the check failed before the fix. |
| Character Editor's method was looked up by name alone: a second overload taking a pawn made the lookup throw, out of the patches' setup, which stopped the outposts' finder being registered; one taking nothing was patched in its place; one with its parameters reversed was taken (a later review) | **Fixed** (context table): it is looked up once by its exact signature, overloads passed over, and anything else is no method, with the warning; the lookup never throws. Tested on classes of the harness's own, with an overload taking other parameters or none, and the parameters reversed, generic, an instance method or one that gives a value. With the lookup by name for a run, the overloads' checks failed, and the reversed one's. |
| The outposts' finder took a generic `Has<T>(Pawn)`, which can't be called, and a generic one beside the ordinary one made the lookup throw (a later review) | **Fixed** (4.4): only an instance method that isn't generic counts, the class's own or else its nearest base class's, and the lookup never throws. Tested with a generic `Has` alone and one beside the ordinary and a static one. With the old lookup for a run, those checks failed. |
| A tile the game gives the pawn was used as it was, so a holder of another mod's on a layer the world doesn't have stopped the wound being recorded, and one past its layer's last tile logged an error and gave a longitude of 0 (a later review) | **Fixed** (4.4): the pawn's tile is checked as a finder's object's is, and one the world doesn't have is taken for none; and finding the place runs under its own error handling, so a failure there leaves the wound without a place, its attacker, time and age kept. Tested with holders of the harness's own on both tiles, and with one that throws when asked what holds the pawn. With both changes taken out for a run, all three checks failed. |
| The tests printed the checks only, so the coverage check's notes, as of the seven official conditions Medical System Expansion 2 replaces, were in the game's log alone (a later review) | **Fixed:** the script prints them, and the count of other mods' conditions, beside the checks; they still never fail a run. |
| The guide for mod authors said a cause goes when its wound is removed, but it goes only when the hediff object does: another mod holding a removed hediff still gets its cause (a later review) | **Fixed:** the guide and `TryGet`'s own comment say a cause belongs to the hediff object, and that a lookup doesn't show the wound is still on the pawn. |
| The finders' checks, the throwing finder's among them, checked a cut's attacker and place but not when it was recorded (a later review) | **Tested:** each also checks the cut's tick, as do the new holders' checks. |
| Nothing said in one place what Old Wounds started with, for whoever looks into a problem: its version, the patches that went in, the other mods it uses and the finders registered; and its patch classes went in with one call, so one that failed stopped those after it and the outposts' finder (a later review) | **Fixed** (4.8): in developer mode, one message as the game finishes starting gives the version, Old Wounds' own patches and any that failed, the other mods it uses or would but can't, and the mods whose finders are registered; each patch class goes in on its own, and one that fails is reported once. Tested in `main` against what each configuration loads, and with Character Editor and the outposts' mods loaded. With the patch classes under one error handler, the summary logged without developer mode, and the summary not queued at startup, for a run, those checks failed. The check that Old Wounds logs nothing about a metalhorror passes over the summary, which names the metalhorror's method it patches and tells of no pawn. |
| The summary's check took the finders registered to be Old Wounds' own for outposts or none, so a mod registering its own, as the guide's example does, failed it, though the summary named it rightly (a later review) | **Fixed:** the check reads the finders registered and names each by its mod, in their order, and checks apart that Old Wounds' own is there only where the framework is loaded. The harness now registers a finder of its own as the game starts, from a static constructor, as another mod would, which must come after Old Wounds'. Tested with the guide's lodge example built into a mod and loaded with Character Editor and the outposts' mods: "3, from Example Lodge, Old Wounds, Old Wounds test harness", and the checks pass. |
| The tests looked up Character Editor's methods by name alone, so an overload a later version adds, which Old Wounds passes over, would have broken them (a later review) | **Fixed:** each method the tests use, the one Old Wounds patches and the four that save and load a preset and add a wound, is looked up by its exact signature, by code of the tests' own, and a check names any that is missing. |
| Character Editor was noted as used as soon as its method was found, before Harmony put the patch in, so a patch that failed would have been named as failed and as used at once (a later review) | **Fixed:** it is noted once the patches are in, only where Old Wounds' own patch is on its method. Tested on methods of the harness's own: one with no patch and one with another mod's patch alone aren't noted, one with Old Wounds' is. With the patch's owner unchecked for a run, that check failed. |
| The check that a missing method is warned of once counted the log's entries, and the game's log folds a message the same as the one before it into that one, so a warning given twice in a row read as once (a later review) | **Fixed:** that check, and the count of errors, add up the repeats, as the summary's checks already did. With the warning given each time instead of once, for a run, the five checks of a missing method failed with two warnings each. |
| The summary's check named each finder by its mod alone, so one whose code is in no assembly, as a method compiled at run time, was expected as an empty name, where the summary rightly says "an unknown assembly" (a later review) | **Fixed:** the check names a finder as the summary does: by its mod, else by its assembly, else as from an unknown assembly. The harness now also registers, as the game starts, a finder compiled at run time and one the runtime interprets, whose code is in its own assembly, which no mod has, so that each run checks both. With the check's naming as it was, for a run, the summary's two checks failed, and the new check of the names. |
| Extra damage that another mod's hit does to the same pawn, naming no one of its own, read "Cause: not recorded", as Alpha Animals' rending claws, tusks and bites do to an insect or a mechanoid (found testing with it) | **Fixed** (4.4, action contexts): damage that names no one, dealt inside a hit on the same pawn that names who or what dealt it, is that hit's, with its own kind of damage. Tested with Alpha Animals' claws on a megaspider and a lancer, and in every configuration with claws of the tests' own, whose second hit is Zed's; inside claws that name no one, it is still not recorded. |
| An injury that no one dealt and the game doesn't count as bad, as the one Vanilla Psycasts Expanded puts on a part growing back, read "Cause: not recorded" (found testing with it) | **Fixed** (4.4, "What gets a cause"): an injury, missing part or quill whose def isn't bad is no wound and gets nothing, as other conditions. Tested with regrowth in Vanilla Psycasts Expanded, and in every configuration with an injury of the tests' own, added with Zed's damage. |
| An attacker with no name and no faction, alone in the mod's own cause line, kept the article the game gives it before a vowel, "Cause: a elephant", where any template around it would have fixed it, as the game's English does (found testing with Alpha Animals) | **Fixed** (4.5): that text goes through the language's own fixes too, "Cause: an elephant". Tested in every configuration with a wild elephant's claws. |
| The article was put on an attacker, a doctor or a porcupine without a name before the translation saw it, and on the first two as the wound was recorded: a translation couldn't leave it out or use another, `{NAME_definite}` gave "the a warg", and "a warg" stayed in the language it was recorded in (a review of the texts for translators) | **Fixed** (4.3, 4.5): the label is saved with no article and with the defs it comes from, and the text asks for the article. Done before the first release, so no released save has the old form; causes development builds saved still read as they did. Tested with a wild animal, a young one and a wooden trap relabeled as in another language, a turret whose def is gone, and the old form read from XML. |
| A translation couldn't word "from before {PAWN} was first seen" or "destroyed when {PAWN} was downed" by the pawn's gender: the pawn was passed as text (the same review) | **Fixed** (4.5): `{PAWN}` is still the name as it is shown, and any `{PAWN_…}` the game's texts can ask of a pawn is asked of the pawn. An attacker's and a doctor's gender is saved for the same. English now has "the muffalo" where an animal with no name is the patient. Tested with a pawn of each gender, changed in the same tick. |
| A highlighted name or time carried its color's tag through the language's own rules, so French's elisions, article rules that look at the first letter and `{lookup: …}` failed on it (the same review) | **Fixed** (4.5): colors go on after those rules. Tested with the game's French rules on a highlighted name, one inside a cause and a highlighted time, and with a lookup table of the tests' own. |
| The brackets around a weapon's quality and the comma between an attacker's kind and faction were in the code (the same review) | **Fixed** (4.5): `OldWounds.WeaponQuality` and `OldWounds.KindAndFaction`. Tested with both reworded. |
| The settings page's labels and buttons had fixed widths, which a translation's longer labels overran (the same review) | **Fixed** (4.5, settings): they widen to fit, up to the page's edge. English's page is as it was. Tested with longer labels put in for a check. |
| The notes for translators gave `{NAME_definite}` as an example, which put an article before a name, and didn't say what each argument can hold (the same review) | **Fixed:** the language file says what each can be, what a translation can ask of it, and that a separator can't be plain spaces alone, which the game drops as it reads the file. |
| A colon in what a placeholder holds ended the option it was nested in: `{COUNT_multiple ? {COUNT} times by {CAUSE} : once}` came out empty for "operation by Mara: remove part", as did a semicolon in a function's argument (a review of the translation changes) | **Fixed** (4.5): options and arguments are told apart before anything goes in them. Tested with an operation, a name with a colon, a semicolon and braces, in a count's, a gender's, a person's and Russian's number choices, and in `lookup` and `replace`. |
| A form that differs from the word only in its capitals, as a table's "Thing" for "thing", was taken for a lookup that found nothing and put back (the same review) | **Fixed** (4.5): only what a lookup has no entry for in its table is put back, the part after the words found included. Tested with the game's English and Russian rules, highlighted and not, and with an index the table's entry doesn't have. |
| `{NAME_gender}` with no choices gave the word's gender, "male" for a woman named Vex, where `{NAME_gender ? … : …}` and the pronouns gave hers (the same review) | **Fixed** (4.5): it gives hers, with the game's own word for an animal's. Tested with a named woman, a numbered mech, an animal, a doctor and a pawn still there, and a label, which goes by its word. |
| A highlight was put on only the first of two nested placeholders, and a weapon's quality lost its color when a lookup gave the weapon another form (the same review) | **Fixed** (4.5): each placeholder goes in with its own, and a form's tags go by what stayed the same around it. Tested with a name twice, with a name and a cause together, with a colored quality through Russian's lookup, and with Quality Colors. |
| [MODDERS.md](MODDERS.md) still said `Attacker` is "a warg", in the language of the time (the same review) | **Fixed:** it says what `Attacker` and `Doctor` give, and what they fall back to. [TRANSLATING.md](TRANSLATING.md) is new, for translators. |
| A numbered mech whose label another mod words, saved as text with no kind, read as male, "he": no gender was taken for one not known (a review of those fixes) | **Fixed** (4.3): the gender is saved as it was, none included, and is unknown only for what isn't a pawn. An animal so worded is still an animal. Tested with a mech and an animal whose labels a patch of the tests' own words, and a trap, as recorded and after a save and a load. |
| `DoctorNamed` was true for a cause with no doctor, as its default for causes saved before it was is true (the same review) | **Fixed:** it is false where there is no doctor, and [MODDERS.md](MODDERS.md) says to check `Doctor` first. Tested. |
| The harness's list of the mod's texts had 74 of its 75, all but the settings page's warning about "Who shot my leg off?", so nothing in game checked that one's English (a review of the tests) | **Fixed** (6): it has every one, and each scenario with the mod also fails where English has a text the list doesn't. |
| Other languages were tested only with rules and texts put in as an English game ran, so nothing showed that the game loads a translation, or what one that leaves texts out looks like (the same review) | **Fixed** (6): a fifth scenario, `german`, starts the game in German, with a few of the mod's texts in German, as a translation mod would give, and loads the colony saved in English: the settings page, the tooltips of saved and new wounds, and English for the rest. |
| The mod's name in Options and the title of its settings window were in the code (the same review) | **Fixed** (4.5): `OldWounds.Settings.Title`. The settings' file goes by the mod's folder and class, so it stays the same. Tested in English and in German. |
| An escaped opening brace inside a function or a choice left the expression and later placeholders unresolved | **Fixed** (4.5). The same rule now finds the end of an escape at any depth, including when splitting arguments. |
| The settings preview used a neuter pronoun for Vex | **Fixed** (4.5). The preview uses female forms even if a mod removes the gunner kind. Tests check both forms of gender choice, the pronoun and the German label for a female gunner. |
| A place's name could still change: its first letter became a capital as the wound was recorded, and the language's finishing touches made "Sector A east" "Sector An east" and one space of two (a later review) | **Fixed** (4.3, 4.5): a name is recorded as it was entered, and those rules see only its ends. Tested with a caravan given each such name, with settlements and places in orbit, and with the game's English, French, German and Korean rules. |
| The settings page's menu checks passed with two choices that did nothing and two wrong labels: the first choice was picked while it was set already, and labels weren't read (the same review) | **Fixed:** each choice is picked with another one set, and the menu has to read as the test expects. Tested with such choices and labels put in for a run. |
| The benchmark's size of the cached texts left out a field whose type had changed, without a word (the same review) | **Fixed:** each field it reads has to be there and of its type, or the run fails. Tested with one of another type put in for a run. |
| A hand shot off before its arm named whoever took the arm once Anomaly's regeneration brought the arm back: losing the arm replaced the hand's condition, and its record with it (a later review) | **Fixed** (4.4): the parts already missing keep their records on their new conditions, and on a duplicate's. Tested with a finger, a hand and an arm lost to three attackers at three times, and a finger lost before the mod, saved before the arm grows back. |
| A blast, an attack in unnatural darkness or a fishing bite that armor turned blunt read "not recorded (blunt)" (the same review) | **Fixed** (4.4): the hit is matched as it is dealt. Tested with the game's own rule for armor, made to take half of the hit, and every wound from the blast is checked. |
| An anonymous cut aimed at a part, dealt inside an attack in unnatural darkness, took the darkness's cause (the same review) | **Fixed** (4.4): another hit inside an action's own takes nothing from it. Tested with four hits dealt inside an attack and inside a blast. |
| A hand lost before its arm kept its record but lost the game's battle sentence, all that a hand lost before the mod was added had (a later review) | **Fixed** (4.4): the sentence and the time the game added the condition go on the new one, unless the old one may have been hidden. Tested with parts lost before and after the mod was added, on a duplicate, with a condition that can be hidden and after a reload. |
| A lost arm that another mod copied onto a pawn dropped the record of the hand that pawn had already lost (the same review) | **Fixed** (4.4): the pawn's own losses come first. Tested on a pawn who had lost the hand and on one still whole. |
| A bruise that another mod added directly inside an attack in unnatural darkness, from damage that ignores armor, passed for the attack turned blunt by armor (the same review) | **Fixed** (4.4) for damage that ignores armor. One that doesn't looks the same as the attack's own, which the [checklist](INJURY-SOURCES.md) lists as a limit. |
| A part lost under another mod's hidden condition kept the time of the hidden loss on the condition the game replaced it with, which showed as "On record for" once its hidden marker was gone (a review of the last three fixes) | **Fixed** (4.4, 4.6): the time stays behind with the sentence, also for the parts lost with one that comes back. Tested with the marker and the record removed, on fingers lost before the hand and on fingers lost with it. |
