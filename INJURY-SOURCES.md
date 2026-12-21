# Old Wounds injury sources

Use this checklist to review a change or investigate an unexpected tooltip. It covers the capture rules in Old Wounds and the game events checked so far, including known gaps. A mod can add a new way to injure a pawn without adding a new condition.

Reviewed against RimWorld 1.7.5041 rev1065, Steam build 27448281. The [design](DESIGN.md#44-capture-and-storage) explains the implementation. The [mod author guide](MODDERS.md) describes the public fields. The [game test guide](Tests/InGame/README.md) explains how to run each check.

## How to review a source

1. Find the event in the tables. Check the cause line, date, elapsed time, age and place while the wound is visible. A date needs a valid longitude. Times refer to the wound, even for a disease that began much earlier.
2. Try the same damage outside the action, a hit naming someone else during it, and a hit on a different pawn. A matching anonymous hit inside the same action can be indistinguishable from the game's own.
3. Check a new wound and a hit that merges. Inspect them again after saving and reloading. For a logged hit also let the battle expire. Check the missing part if an injury destroyed it.
4. Repeat with the relevant expansion alone and with all expansions. For another mod compare the same case with and without it. Record the game build, mods, scenario and actual tooltip for any discrepancy.

The **Check** column names a harness method or the evidence available. A method covers the example described, without guaranteeing every possible caller. **Probe** means observed in a temporary in-game test. **Review** means the path was traced in game code. **Manual** marks a check to perform in the UI. See [maintenance](#keeping-this-list-current) before changing a row.

## Conditions with saved records

These are the exact game definitions marked `recorded` in [coverage.tsv](Tests/InGame/Harness/coverage.tsv). The same injury can come from many actions. For example, a surgical cut can come from a medical bill, ritual blinding or bioferrite extraction. The condition list alone cannot tell those events apart.

| Package | Definitions |
| --- | --- |
| Core | `AcidBurn`, `BeamWound`, `Bite`, `Bruise`, `Burn`, `ChemicalBurn`, `Crack`, `Crush`, `Cut`, `Decayed`, `ElectricalBurn`, `ExecutionCut`, `Frostbite`, `Gunshot`, `Misc`, `MissingBodyPart`, `Scratch`, `Shredded`, `Stab`, `SurgicalCut` |
| Ideology | `Scarification` |
| Anomaly | `Digested`, `EnergyBolt`, `PsychicInjury`, `PsychicInjurySkin`, `PsychicInjurySolid` |
| Odyssey | `PorcupineQuill`, `VacuumBurn` |

Royalty and Biotech can cause injuries using the same definitions. The game checks every loaded condition against the list, including those that only display a sentence and those it must skip. [coverage-mods.tsv](Tests/InGame/Harness/coverage-mods.tsv) lists the extra recorded conditions for the tested mods.

## Reading a record

The **Record** column gives the evidence and, where applicable, the `WoundContext`. The first cause stays with the wound. If RimWorld supplies a battle sentence, the tooltip normally uses that sentence first. For subsequent hits it uses the stored cause. An ordinary hit has context `None`.

| Source | Entry point | Record | What to confirm | Limits and other mods | Check |
| --- | --- | --- | --- | --- | --- |
| Injury, scar or missing part on any pawn | `HediffSet.AddDirect` | `None` | The same rules apply to colonists, guests, enemies, animals, mechs and corpses. Only listed missing parts qualify. | Direct list edits bypass capture. A replacement object loses the old cause unless copied. The injury must count as bad. | `MainChecks`, `NotBadCheck`, `MedicalSystemChecks` |
| Shot, melee hit or attack by a thing | `Thing.TakeDamage` | `Observed` | Name the attacker or thing, faction, weapon and quality where available. Keep the event time. | Weapon alone can count. The weapon in hand can supply missing quality. Mods can change equipment or quality labels. The tooltip avoids repeating a weapon already in the wound label. | `MainChecks`, `QualityColorsChecks`, `ModWeaponChecks` |
| Natural attacks and implanted weapons | `DamageInfo`, `Capture.Attribute` | `Observed` | Show the creature and the body part, tool or implant when supplied. | Absent tool data cannot be reconstructed. Saved names and fallback labels still work if the attacker disappears. | `BodyWeaponChecks`, `SavedLabelChecks` |
| Unseen attacker | `Capture.Attribute` | `Observed` | Say "an unseen attacker" without a weapon or identifying details. | The game's own battle sentence can reveal more. Check other tooltip mods separately. | `UnseenChecks` |
| Secondary damage in a hit | `Thing.TakeDamage` | `Observed` | Anonymous damage nested inside a named hit on the same pawn inherits its source and keeps its own damage type. | An unrelated anonymous hit inside the same call can inherit too. Damage applied later, to someone else, or a condition added without damage does not inherit. | `SecondHitChecks`, `ExtraDamageChecks` |
| Grenades, missiles, bursts and fire | `DamageWorker_AddInjury`, `Hediff.TryMergeWith` | `Observed` | Pieces with the same source and tick count once on the same wound. A later shot or different source counts again. A fire can be the immediate cause. | Two independent identical hits in one tick can look like one. A fire can lack the name of whoever started it. See anonymous blasts below. | `SameEventChecks`, `MergeWeaponChecks`, `ModWeaponChecks` |
| Anonymous damage or a direct injury | `Capture.Record` | `Unrecorded` | Show "not recorded", the damage type when available, and known time and place. | No guessing from the wound label alone. In developer mode the log identifies an unrecorded call site once. | `MainChecks`, `ProcedureClaimChecks` |
| Generated or restored injuries | `PawnGenerator.IsBeingGenerated`, `Capture.Record` | `PreExisting` | No date, age, place or invented attacker. Use the pawn's current name. | A mod adding wounds after generation in normal play can make them look recent. Character Editor restores are handled separately below. | `PreExistingChecks` |
| Hidden when added | `Capture.AfterAdd` | `Hidden` | Retain only a marker. Later discovery must reveal no original cause or onset time. | A mod exposing a hidden condition or bypassing normal addition can change visibility. Never infer onset from discovery. | `HiddenWoundChecks`, `WithheldTooltipChecks` |
| Wound from before installation | `Hediff.GetTooltip` | `BeforeMod` | Use a surviving sentence or "not recorded" and time on record. Only later merges have saved details. | Until a later hit there may be no record at all. Potentially hidden conditions without a trustworthy record suppress the fallback. | `BeforeModChecks`, `OraFallbackCheck`, `ReinstallChecks` |
| Other visible conditions | `HealthCardUtility.GetCombatLogInfo`, `Hediff.GetTooltip` | Display only | Show an available combat sentence once and time on record where safe. | No extra saved history. Skip conditions that can hide, conditions without a sentence, and blocked tooltips. Another mod may replace the entire tooltip. | `OtherConditionChecks`, `HiddenConditionChecks`, `WhoShotChecks` |

## Actions and exposure

| Source | Entry point | Record | What to confirm | Limits and other mods | Check |
| --- | --- | --- | --- | --- | --- |
| Medical bill, amputation or harvest | `Bill_Medical.Notify_IterationCompleted` | `Contextual` · `Operation` | Show the doctor, procedure and part when supplied. A named paramedic can operate too. | A new recipe using the same bill is covered. A procedure outside it needs its own evidence. Anonymous wounds, wounds without damage and hits naming the doctor can be attributed to the operation. | `OperationChecks`, `ProcedureClaimChecks`, `BiotechChecks` |
| Failed surgery | `SurgeryOutcome.ApplyDamage`, `Recipe_Surgery.CheckSurgeryFail` | `Contextual` · `Operation` | Show failure for wounds caused by a failed outcome, including injuries before the failure check returns. | A mod that substitutes its own failure logic can omit the signal. A different attacker keeps the hit. | `MainChecks`, `BiotechChecks`, `SameEventChecks` |
| Cold | `HediffGiver_Hypothermia.OnIntervalPassed` | `Contextual` · `Cold` | Show extreme cold for frostbite from this exposure. | A mod adding frostbite directly supplies no exposure context. | `ExposureChecks` |
| Heat | `HediffGiver_Heat.OnIntervalPassed` | `Contextual` · `Heat` | Show extreme heat for the giver's burns. | A plain anonymous burn elsewhere gives no reason to infer heat. | `ExposureChecks` |
| Burning terrain | `HediffGiver_Terrain.OnIntervalPassed` | `Contextual` · `BurningGround` | Identify burning ground and the terrain label when known. | An effect applied later or by a different giver may lose the terrain. | `MainChecks`, `ExposureChecks` |
| Vacuum, Odyssey | `HediffGiver_VacuumBurn.OnIntervalPassed` | `Contextual` · `Vacuum` | Date the burn at the pawn's orbital map, even after the pawn leaves. | All exposure rules require anonymous damage. A hit naming an attacker or weapon keeps its source. | `OrbitChecks` |
| Visible destructive disease, such as carcinoma | `HediffSet.AddDirect`, `Capture.PossibleDisease` | `Inferred` · `Disease` | Say "probably caused by" only for a unique visible destructive stage on the same part. | A matching action, damage, last injury, several possible causes or a hidden stage prevents this inference. | `DiseaseChecks` |
| Organ decay, Core and Anomaly | `HediffComp_DestroyOrgan.DoDecayEffect` | `Contextual` · `OrganDecay` | Date the loss of the affected organ. Both diagnosed forms say "organ decay". | A living pawn, visible disease and matching local decay damage are required. Hide the origin. Other diseases reusing this component do not qualify automatically. | `OrganDecayCheck` |
| Cryptosleep casket destroyed | `Building_Casket.Destroy`, `HealthUtility.DamageUntilDowned` | `Contextual` · `CasketDestroyed` | Identify destruction and keep the map, date and place from before the casket disappears. | Only a cryptosleep casket destroyed with `KillFinalize`, a current occupant and anonymous downing hits with a part selected and propagation disabled qualify. Opening, deconstruction and other containers do not count. A mod that ejects the pawn first can bypass the rule. | `CasketChecks`, `CheckSourceReload` |
| Fishing accident, Odyssey | `JobDriver_Fish.CompleteFishingToil`, `FishingUtility.GetNegativeFishingOutcomes` | `Contextual` · `Fishing` | Date the accident and show the matching letter title. See [fishing outcomes](#fishing-outcomes). | Mods changing the job, target, amount or timing can bypass capture. Suppressed or ambiguous letters leave the fish unnamed. | `FishingChecks`, `CheckSourceReload` |

## Fishing outcomes

Each row lists the English notification and incoming damage before armor. `FishingChecks` exercises the fishing job with each outcome. `CheckSourceReload` checks the saved result.

| Outcome | Letter | Damage | Special case |
| --- | --- | --- | --- |
| `PiranhaBite` | Piranha bite | Bite, 4 to 6 | Identical to a dogfish bite. |
| `PiranhaAttack` | Piranha attack | Bite, 6 to 15 | At 6 all three bites overlap. |
| `DogfishBite` | Dogfish bite | Bite, 4 to 6 | Requires a distinct letter to name it. |
| `CatfishSpine` | Catfish spine | Stab, 1 to 2 | The accompanying toxic buildup gets no injury record. |
| `MarlinAttack` | Marlin attack | Stab, 6 to 12 | A missed catch alone creates no wound. |
| `FrostfishAttack` | Flying frostfish | Blunt, 2 to 3 | Use the letter's title even if the wound is a bruise. |

During the fishing job's final action, Old Wounds remembers the possible outcomes for this angler. It checks the map's negative catch tick and the first matching anonymous hit to the outside of the body with no part or height selected. It matches the damage type and amount against those outcomes. When the action finishes, only a new letter targeting that pawn with a matching letter type and title can identify the outcome. An ambiguous, missing or changed title leaves "fishing accident". The tooltip looks up the translated title by definition and keeps a spare label if the definition disappears.

A mod can add a fish through the same job and outcome list. Replacing the job, sending damage later or targeting a specific part may leave only the ordinary damage evidence. Another mod dealing identical anonymous damage to the same angler during that action can take the match. Escapes without injury have no wound to annotate.

## Encounters, rituals and expansions

| Source | Entry point | Record | What to confirm | Limits and other mods | Check |
| --- | --- | --- | --- | --- | --- |
| Ancient cryptosleep pod occupants | `ThingSetMaker_MapGen_AncientPodContents`, `RoomGenUtility.SpawnCryptoCasket` | `PreExisting` | The half-eaten soldier, incapacitated soldier and slave have undated wounds. The soldier never appears as their own attacker. The test makes one of the generator's bites reach the torso through armor. | The test reuses the Odyssey orbit map. The rule applies during any map initialization. A mod generating occupants later during play can produce a current date or a self-bite. | `MapGenerationChecks` |
| Corpses created with a map | `RoomGenUtility.SpawnCorpse`, `HealthUtility.SimulateKilled`, `HealthUtility.SimulateKilledByPawn` | `PreExisting` | Neither a three-day-old corpse nor a simulated killing gets the date of discovery or a generated killer. | The test uses Odyssey to generate the map. A corpse's age cannot date individual injuries. The same helpers used during play can record the current tick. | `MapGenerationChecks` |
| Site generators | `RoomPart_Corpse.FillRoom`, `MapGenUtility.KillSpawnCorpse`, `GenStep_GravshipWreckage`, `DistressCallUtility.SpawnCorpses` | `PreExisting` during map initialization | Check rooms, abandoned settlements and colonies, gravship wreckage and fleshbeast distress sites. No injury should acquire the arrival date. | The automated cases above exercise the shared generation rule. Check each individual site separately, especially if another mod defers population until play resumes. | Review |
| Rescue, refugee pod and downed refugee | `DownedRefugeeQuestUtility.GenerateRefugee`, `GenStep_DownedRefugee.ScatterAt`, `ThingSetMaker_RefugeePod.Generate`, `HealthUtility.DamageLegsUntilIncapableOfMoving`, `HealthUtility.DamageUntilDowned` | `PreExisting` · `FoundWounded` | No date or place. During play, show "found wounded" for the helper's anonymous targeted injuries to a pawn still off the map. | Map initialization takes precedence. A mod calling a downing helper on its own supplies no rescue context. | `RescueChecks` |
| Quest downing | `QuestPart_DamageUntilDowned.Notify_QuestSignalReceived` | `Quest` · `PreExisting` or `Contextual` | Distinguish a guest with no known location before arrival from a pawn hurt on the map. Only the latter example has a date. | Requires a matching signal and target. A player pawn, or a pawn with a place or tile, can have a time even off the map. | `QuestInjuryChecks` |
| Ritual blinding, Ideology | `JobDriver_Blind.Blind` | `Blinding` | Name the visible performer of the surgical cut to an eye. | A different part or named hit keeps its own evidence. | `AttributionChecks` |
| Ritual scarification, Ideology | `JobDriver_Scarify.Scarify`, `JobDriver_Scarify.MakeNewToils` | `Scarification` | Match the scar and part. Name a known visible performer when the job and target agree. | Direct scarification can lack a performer. A scar added through another method need not indicate a ritual. | `ScarificationJobCheck`, `AttributionChecks` |
| Psychic rituals, Anomaly | `PsychicRitualToil_Chronophagy.AgePawn`, `PsychicRitualToil_Philophagy.ApplyOutcome`, `PsychicRitualToil_Psychophagy.ApplyOutcome` | `PsychicRitual` | Show the ritual for anonymous psychic damage to the target's brain. | Other parts, named hits and other ritual actions do not automatically qualify. | `PsychicRitualChecks` |
| Metalhorror emergence, Anomaly | `Hediff_MetalhorrorImplant.Emerge` | `Emergence` | Distinguish spontaneous emergence, emergence during inspection and the doctor's own incision. | Never name the infection source. Anonymous wounds during emergence can be attributed to it even if a mod caused them. | `EmergenceChecks`, `MetalhorrorCaseChecks` |
| Manual bioferrite extraction, Anomaly | `JobDriver_ExtractBioferrite.MakeNewToils` | `BioferriteExtraction` | Name a visible worker for the captive's anonymous surgical cut. | Requires the extraction action, current occupant and a cut with no part selected when the hit begins. A replaced job may miss the action. | `CaptiveChecks` |
| Powered electroharvester, Anomaly | `Building_HoldingPlatform.Tick` | `Electroharvester` | Identify electrical burns to the captive while the device is attached and powered. | An identical anonymous burn without a specified part on that pawn inside the platform tick can also match. | `CaptiveChecks` |
| Digestion and corrosive spray, Anomaly | `Thing.TakeDamage` | `Observed` | The devourer or shooter is the source when supplied. Check surviving wounds after interrupted digestion. | The projectile check exercises the attack independently of how the shooter was created. A different projectile may omit the source. | `DevourerCheck`, `CorrosiveSprayCheck` |
| Brain loss when downed, including Deathless | `Pawn_HealthTracker.CheckForStateChange` | `Downed` | Separate the lost brain from the attack that downed the pawn. A direct brain hit keeps its own cause. | Applies to a lost consciousness source. A mod removing a similar part during that check can match too. The tooltip names no gene. | `DownedChecks`, `ArmInDowningCheck` |
| Defensive quills, Odyssey | `CompPorcupine.PostPostApplyDamage` | `PorcupineDefense` | Each lodged quill counts. Hide an unseen animal's identity. Bites and scratches can give ordinary observed quills instead. | Only the game's quill on the expected core part without damage matches the defense. A stun can trigger another quill. A fire can trigger defense at a distance. | `QuillChecks`, `QuillUnseenCheck`, `QuillOtherModChecks` |

## Other ways to acquire or lose a wound

These examples use the ordinary rules. Include them when checking mods that add weapons, races, abilities or body parts. The [game test guide](Tests/InGame/README.md) lists the mod combinations for these checks.

| Source | Entry point | Record | What to confirm | Limits and other mods | Check |
| --- | --- | --- | --- | --- | --- |
| Execution by cut or hunting execution | `ExecutionUtility.DoExecutionByCut`, `ExecutionUtility.DoHuntingExecution` | `Observed` | Check whether the executioner is named for a surviving injury on the corpse. | A different caller can use the same execution cut without an executioner, as in the ripscanner. | Review |
| Psylink gained at bestowing, Royalty | `HediffSet.AddDirect` | Excluded | The psylink gets no wound cause or time. | A separate injury during a ceremony can qualify in its own right. | `BestowingCheck`, `ExpansionChecks` |
| Scars cured by a biosculpter or the scarless gene | `Hediff.GetTooltip` | Removed | Check that the scar and its history disappear together with Ideology or Biotech. | A mod that only changes severity can leave the scar and its record in place. | `IdeologyChecks`, `BiotechChecks` |
| Added races and attacks, Alpha Animals | `Thing.TakeDamage` | `Observed` | Check attacks on and by animals and the source of extra damage in a hit. | A delayed hit without a source cannot inherit the earlier attacker. | `AlphaAnimalsChecks`, `ExtraDamageChecks` |
| New weapons, Vanilla Weapons Expanded and Heavy Weapons | `Thing.TakeDamage`, `Hediff.TryMergeWith` | `Observed` | Check the weapon on the first and latest hits and that one blast cannot make its own wound worse. | Damage caused later by a fire can name the fire. Extra shots and fragments may share a tick. | `ModWeaponChecks` |
| Psychic shock and ball lightning, Vanilla Psycasts Expanded | `Thing.TakeDamage`, `Hediff.GetTooltip` | `Observed` | The brain burn names the caster. The lightning wound can name the ball as the source while the sentence names the caster. | The shock itself need not have a cause. A later hit has no separate saved battle sentence. | `PsychicShockChecks`, `BallLightningChecks` |
| Genetic damage, EBSG Framework | `HediffSet.AddDirect` | `Unrecorded` | Check that anonymous damage and loss of a limb show the genetic damage type. | A condition causing an injury need not leave its own name. The test uses a sample condition. | `EbsgChecks` |
| Character Development rewards | `HediffSet.AddDirect` | Excluded | Check the sample reward conditions have no cause or time. | A reward that adds an actual injury follows the injury rules. | `CharacterDevelopmentChecks` |
| Bionic hand and fingers, Medical System Expansion 2 | `HediffSet.AddDirect` | `Observed` for a hit | Check damage to a bionic hand, loss and replacement of a finger, then loss of the hand. | Missing fingers under a lost hand have no separate history. A mod that changes which parts are listed can affect this. | `MedicalSystemChecks` |

## Record lifetime and other mods

| Source | Entry point | Record | What to confirm | Limits and other mods | Check |
| --- | --- | --- | --- | --- | --- |
| More damage to an existing wound | `Hediff.TryMergeWith` | First and latest | Keep the first cause, the number of later events and the latest one. Quills count individually. | Changing severity alone or merging without the base method can skip a new hit. Intermediate causes are not a full history. | `MultiMergeChecks`, `SameEventChecks`, `BeforeModChecks` |
| Duplicated pawn, Anomaly | `Hediff.CopyFrom` | Copied | Preserve original times and combine histories in order without counting shared hits twice. Keep hidden markers. | Mods recreating wounds or skipping the base copy can lose their history. | `DuplicateChecks`, `DuplicateMergeChecks`, `DuplicateHiddenCheck`, `SharedEventReloadCheck` |
| Preset or clone, Character Editor | `Capture.Record` | `PreExisting` | Restored wounds have no new date. Actual damage during restore and later individual edits get their own dates. | Other importers that recreate injuries during play may date them at import. Check the startup warning after updates. | `CharacterEditorChecks` |
| Healing, amputation, prosthesis or regrowth | `HediffSet.AddDirect`, `Hediff.GetTooltip` | Attached to wound | A permanent scar keeps its history. A healed wound or replaced missing part leaves no history on the replacement. A subsequent removal has its own cause. | Mods that retain the original wound can retain its record. A non-harmful regrowing limb gets none. | `HealingChecks`, `ProstheticsChecks`, `ResumeArmChecks`, `RegrowChecks` |
| Death and resurrection | `Hediff.ExposeData` | Attached to wound | Check surviving wounds on the corpse and after resurrection. A removed wound has no history. | A resurrection mod can replace the pawn or recreate injuries. Check which objects survive. | `ResurrectionChecks`, `PsycastResurrectionChecks`, `LoadChecks` |
| Save, reload or removal | `Hediff.ExposeData` | Saved with wound | Reload preserves the original details. Saving without Old Wounds loses its records. | Reinstalling cannot recover those fields. A game's surviving sentence can still display. | `LoadChecks`, `ReinstallChecks`, `CheckExpiredBattle` |
| Held, traveling or off-map pawn | `Capture.StampPlace` | Location when known | Check a holder, caravan, orbit and outpost. Preserve the location at injury even if the pawn moves. | Custom storage can hide the pawn's location. A location provider can help. A missing longitude costs the calendar date. | `HeldChecks`, `OrbitChecks`, `OutpostChecks`, `NoPlaceCheck` |
| Health tab and tooltip mods | `Hediff.GetTooltip` | Display only | Check that a grouped row shows each wound separately and a cause appears once. Try the stock tab and Compact Hediffs. | Tall stacks can extend beyond the screen. A replacement tooltip can omit Old Wounds. A second cause mod can duplicate text. | Manual |
| Who shot my leg off? | `Hediff.GetTooltip` | Display only | Check the notice and that the sentence and elapsed time appear once. Old Wounds can still add the date, age, place and later hits. | Use only one version of Who shot my leg off? at a time. The other mod can show sentences that Old Wounds withholds. | `WhoShotChecks`, `ReinstallChecks` |

## Injuries at death and changes to corpses

All eight sources use `Contextual` evidence. Each entry dates the change to the body. A part eaten hours later has the time of the meal. Earlier wounds keep their own causes and dates. Once the entire corpse is consumed there is no wound to inspect. The checks in [DeathChecks.cs](Tests/InGame/Harness/DeathChecks.cs) run in `main` and `CheckDeathRecords` checks the same tooltips again in `load`.

| Source | Entry point | Record | What to confirm | Limits and other mods | Check |
| --- | --- | --- | --- | --- | --- |
| Predator or other pawn eating a corpse | `Corpse.IngestedCalculateAmounts` | `CorpseEaten` | A directly removed part marked as bitten says "body part eaten by Moss after death". If the eater is hidden, omit the name. | Requires a known eater and a missing part with no damage. A mod consuming the whole corpse or directly removing a part outside the meal supplies no such evidence. | `CorpseMealCheck`, `CheckDeathRecords` |
| Unmet luciferium need | `Hediff.DoMTBDeath` | `Luciferium` | The brain lost after death says "unmet luciferium need". Check the visible addiction and the lethal stage before death changes the pawn's needs. | Other conditions can call the same method. Only the game's luciferium addiction at a stage that destroys the brain qualifies. No lost brain means no entry. | `LuciferiumCheck`, `CheckDeathRecords` |
| Skull extraction, Ideology | `JobDriver_ExtractSkull.MakeNewToils` | `SkullExtraction` | The missing head says "skull extraction by Mara" or just "skull extraction" for an unknown or hidden worker. | Requires direct head loss during the job's extraction action on the targeted corpse. Replacing the job or wrapping that action can bypass the match. | `SkullCheck`, `CheckDeathRecords` |
| Subcore ripscanner, Biotech | `Building_SubcoreScanner.KillOccupant` | `Ripscanner` | The occupant's lost brain says "subcore ripscanner". This includes ejection when the scanner kills the occupant. | Requires a lethal scanner and an anonymous execution cut aimed at the brain with propagation disabled. A custom lethal scanner using the same method and damage can match. | `RipscannerCheck`, `CheckDeathRecords` |
| Exhausted power cell, Biotech and Odyssey | `CompMechPowerCell.KillPowerProcessor` | `PowerCellDepleted` | Check the war urchin's processor and the hunter drone's core. Both say "power cell depleted". | Only a depleted cell set to kill the pawn and a direct loss of a part tagged `BloodPumpingSource` qualify. A mod can assign that tag to a different part. | `PowerCellCheck`, `CheckDeathRecords` |
| Death acidifier | `HediffComp_DissolveGearOnDeath.Notify_PawnDied` | `DeathAcidifier` | Direct chemical burns from the visible implant say "death acidifier". A part destroyed by the burn keeps that cause on the missing part. | A different implant using the same component does not qualify. A separate hit with damage retains its own evidence. Other direct chemical burns inside this callback on the same pawn can match. | `AcidifierCheck`, `CheckDeathRecords` |
| Harbinger tree, Anomaly | `CompHarbingerTreeConsumable.GetNutritionFromCorpse` | `HarbingerTree` | A missing part marked as digested says "digested by a harbinger tree". Estimating nutrition leaves the body intact. | Requires actual digestion and a direct loss with the game's digestion marker. A bite or a devourer's attack has different evidence. | `HarbingerCheck`, `CheckDeathRecords` |
| Void Awakening, Anomaly | `VoidAwakeningUtility.KillAllFreeEntities`, `Thing.TakeDamage` | `VoidAwakening` | The brain burn or loss on a free entity says "Void Awakening", even while a pawn carries it. Check `MapHeld`, faction, entity, platform and brain when the hit starts. | A mod's anonymous burn aimed at the same free entity's brain during cleanup can also match. Named hits, other parts, entities on holding platforms and deaths without a brain injury do not qualify. | `AwakeningCheck`, `CaptiveChecks`, `CheckDeathRecords` |

## Known limits and unconfirmed sources

These entries have no dedicated context. Check what the game actually passed to the mod. A weapon, an attacker, an enclosing action or a combat sentence can change the result. A corpse still has wounds, and some may survive resurrection. **Probe** and **Review** entries remain candidates for regression tests.

| Source | Entry point | Record | What to confirm | Limits and other mods | Check |
| --- | --- | --- | --- | --- | --- |
| Pit gate collapse, Anomaly | `PitGate.Collapse` | `Unrecorded` | Check crushing damage before the map disappears. | A mod preserving the cave or retrieving a pawn may expose a normally inaccessible wound. | Review |
| Blocked landing | `PawnUtility.RecoverFromUnwalkablePositionOrKill` | `Unrecorded` | When relocation fails, check the fatal crush. | Other callers can use the same recovery routine. A crush alone does not identify a skyfaller. | Review |
| Lightning, short circuits and battery explosions | `WeatherEvent_LightningStrike`, `ShortCircuitUtility`, `Building_Battery` | `Unrecorded` if anonymous | The first wound may say only that a blast hit. Later hits may identify only bomb or flame damage. | A delayed explosion may have no link to its initiating event. Check any named instigator supplied by a mod. | Review |
| Meteorites, ship chunks, crashed ship parts, lava rocks, warped obelisks and noctoliths | `Skyfaller`, `Explosion.Tick` | `Unrecorded` if anonymous | Compare the initial sentence with a later hit on an existing wound. | Impact and explosion damage can differ. An impact mod may give the blast a source. | Review |
| Roof collapse | `RoofCollapserImmediate`, `Thing.TakeDamage` | `Unrecorded` if anonymous | The first sentence may explain the collapse. A merged hit can have only the damage type. | A mod changing roof damage may also change the sentence. | Review |
| Unnatural darkness, Anomaly | `Hediff_DarknessExposure`, `Hediff.GetTooltip` | `Unrecorded` if anonymous | Preserve the first darkness sentence through battle expiry and reload. | A subsequent hit lacks a dedicated darkness context. A mod suppressing the sentence removes that clue. | `CheckDarknessAfterReload` |

## Keeping this list current

When changing capture, visibility, copying, merge counting, wording or persistence, review the affected rows in the same change. Include the game entry point, evidence, expected result, limitations for other mods and a check. Record a gap explicitly if only the game code has been reviewed. When promoting a probe to a regression test, replace its status with the harness method.

Run `python3 -IB -m unittest discover -s Tests/Runner`. The repository checks compare these tables with the public evidence and context values, patched game methods, recorded game conditions, fishing cases and harness check names. The in-game tests also compare the fishing cases with the game's damaging outcomes. They cannot tell whether the prose still describes a changed method correctly.

Run `python3 -I Tests/run.py game --config core --config all main load` and the affected expansion or mod configurations. On a game update, compare the new game code and condition lists, review the sources again and update the build above. A new event using an existing injury type can pass the condition checks unchanged.
