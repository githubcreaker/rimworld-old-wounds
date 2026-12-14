# Old Wounds · Design review

RimWorld 1.7.5028 rev893 · 13 December 2026 · [All 32 DLC configurations and test cases](Old-Wounds-DLC-matrix.md)

> **Note.** This review is of the first revision of [DESIGN.md](DESIGN.md), when the project folder was `rimworld-tempname`. Line numbers that cite the proposal (the "Proposal lines" column, "line 162") refer to that revision, which DESIGN.md has since replaced; its [Appendix A](DESIGN.md#appendix-a-review-disposition) says what became of each finding. "The sibling project" is Same Room Lovin' (`~/Developer/rimworld-same-room-lovin`). Game source references are to the decompiled game, which [DESIGN.md](DESIGN.md) says how to regenerate.

**Proceed with the idea after revising capture and persistence.** The most important promise is that a player can still see who took a pawn's arm after a prosthetic replaces it. The proposed MVP can lose that history or attach it to an injury that disappeared before the capture hook ran. Make that sequence the first end-to-end test.

I reviewed [DESIGN.md](DESIGN.md) against a fresh ILSpy decompilation of the installed Mac game and its Core and expansion XML. I also inspected code from a local Workshop package (Vanilla Expanded Framework), the sibling project and selected public mod sources. The project contains a proposal only. Findings describe code paths and design risks. No in-game compatibility, performance or save round-trip tests have run.

## Changes to make before implementation

| Priority | Proposal lines | Risk | Decision |
| --- | --- | --- | --- |
| Blocker | 77–103, 109–121 | An attempted addition can disappear, merge, or create several other conditions. | Give each event its own identity. Bind it to surviving hediffs after the change settles. |
| Blocker | 118–121, 174–177 | Deferring cleanup until phase two leaves stale live records and loses the first release's history. | Ship reconciliation, archiving and pruning with capture. Defer the window if needed. |
| Blocker | 89–100, 118–121, 142–149 | History can reveal hidden conditions or falsely implicate a surgeon. | Separate evidence from inferred context. Enforce visibility for every route to the player. |
| High | 94–99, 151–158 | Surgery, generation, exposure and old-save guesses can give convincing false answers. | Track actual outcomes and distinguish observed, pre-existing and unknown causes. |
| High | 105–127 | Uninstalling can log the whole ledger. Removed content can break archive references. | Persist a versioned snapshot under a named save node and leave vanilla fields untouched. |
| High | 131–141, 162–166 | Duplicate text, stale elapsed times and ambiguous clicks. | Preserve vanilla log navigation, add only missing details, and provide an independent history command. |

## Core with no DLC

The existing `net10.0` project and its game references match the installed files. One deployment difference matters. Same Room Lovin' can use Harmony optionally. Every proposed Old Wounds feature depends on patches, so declare the Harmony provider (`brrainz.harmony`) as a dependency and load it first. The minimum runtime test set is Core, Harmony and Old Wounds, with no DLC or other gameplay mods. Confirm the missing-dependency message separately.

### 1. Follow the injury through the entire call

Consider a colonist who already has a scar on the left hand. A shot destroys the left arm, then a doctor installs a bionic arm.

1. `DamageWorker_AddInjury.FinalizeAndAddInjury` passes a **null part argument** to `AddHediff`. The real part is on `injury.Part`. Propagated damage can affect an outer part different from `DamageInfo.HitPart`.
2. `HediffSet.AddDirect` attempts a merge. If the part reaches zero health, it adds a missing-part hediff **inside** the original call. The nested call gets the damage information but omits the outer result argument.
3. `Hediff_MissingPart.PostAdd` restores the subtree with itself excepted. This removes the shot injury and the older hand scar. It creates missing descendants by calling `AddDirect` directly. By the time the outer postfix runs, the shot can be absent.
4. The damage result can contain both the missing part and the discarded injury. `AssociateWithLog` writes its sentence later. Installation subsequently restores the subtree again. `Hediff_AddedPart.PostAdd` creates synthetic missing children marked `SurgicalCut`.

**The history should retain the previous scar, show one arm loss with the shooter and weapon, then one installation with the surgeon.** The implant is live. No extra amputations appear for the hand or fingers. Preserve independently lost fingers from earlier incidents.

Use `HediffSet.AddDirect` as an observation boundary, with nested state and verification against actual membership. It returns void and can reject an addition. Associate child changes with their parent action. For display, follow `GetMissingPartsCommonAncestors`, which skips subtrees covered by added parts. Do not record every object allocated by `HediffMaker` or every temporary list insertion. Vanilla's "would this kill the pawn?" checks insert and remove hypothetical injuries.

*Evidence* · `Verse/DamageWorker_AddInjury.cs` 200–315, `Verse/HediffSet.cs` 310–365 and 1051–1081, `Verse/Hediff_MissingPart.cs` 191–206, `Verse/Hediff_AddedPart.cs` 7–18, `Verse/Pawn_HealthTracker.cs` 226–237, 447–478 and 776–810.

### 2. One hediff can represent several events

An untreated heat burn and a later flame burn on the same part can merge. The original hediff retains its ID and `tickAdded`. The incoming object can receive the later combat sentence despite never joining the list. One record keyed solely by the incoming ID loses the later hit. Overwriting the survivor instead erases the first cause.

Observe successful `TryMergeWith` results inside the current add operation. Record the actual receiver and incoming object, including overrides that matter. Preserve the first cause, most recent contribution and count, with bounded details. Correlate late text through the exact objects in `DamageResult.hediffs`. A weak, temporary mapping from an incoming object to an event can bridge the return from damage handling. Deduplicate per event and affected part. Multiple hits can share a tick or log entry.

Core has **seven** merge-enabled injury definitions, including the four burns inherited from `BurnBase`. Tended or permanent injuries are excluded by `Hediff_Injury.TryMergeWith`. A scar-capable injury can become permanent later during healing. Save its actual final status for the permanent-history filter.

Some changes skip addition and merging entirely. `HealthUtility.AdjustSeverity` updates an existing condition in place. Decide which transitions deserve an event, such as a wound becoming permanent or a hidden condition first becoming visible. Recording every severity change would create noise and put history work on frequent simulation paths.

*Evidence* · `Verse/Hediff.cs` 654–665, `Verse/Hediff_Injury.cs` 214–221, `Verse/HediffComp_GetsPermanent.cs` 48–90, `Verse/DamageWorker.cs` 65–101 and [the XML inventory](Old-Wounds-DLC-matrix.md).

### 3. An operation needs its own outcome

`Bill_Medical.Notify_IterationCompleted` marks the iteration completed before checking `CompletableEver`. It invokes a void worker and also covers non-surgical bills. Anesthesia starts earlier. `Recipe_Surgery.CheckSurgeryFail` calls `SurgeryOutcomeEffectDef.GetOutcome`, which applies effects before returning. Failure injuries can therefore arrive before the failure result. A successful natural replacement or implant removal can create **no new hediff**.

Capture patient, operator, recipe and target before the bill is deleted. Buffer linked changes until the worker returns. Use the actual failure result where available and verify the intended change, including removals. Allow unknown, skipped and interrupted outcomes. Keep complications separate from the intended procedure. Never rerun outcome logic to discover the answer.

*Evidence* · `RimWorld/Bill_Medical.cs` 127–160, `Recipe_Surgery.CheckSurgeryFail`, `SurgeryOutcomeEffectDef.GetOutcome`, `Recipe_InstallNaturalBodyPart.ApplyOnPawn`, `Recipe_RemoveImplant.ApplyOnPawn` and `MedicalRecipesUtility.RestorePartAndSpawnAllPreviousParts`.

### 4. Treat the cause as evidence

| Tempting inference | Counterexample and safer rule |
| --- | --- |
| No instigator means ambient heat | `HediffGiver_Terrain` and `HediffGiver_Heat` can both issue anonymous burn damage. `Fire` uses `Flame`, which can produce the same injury. Name the source only with a matching context. |
| An instigator is a person and quality is known | A spike trap passes itself, hits up to five times and associates only its first result. `DamageInfo` defaults quality to Normal. `Bullet.Impact` sets it for primary damage but omits it for extras. Support objects, animals, null factions and unknown quality. |
| All log sentences arrive through the same method | `CompTargetEffect_PsychicShock.DoEffectOn` assigns both fields before adding the condition. Read existing text and augment after genuine associations. Copy the supplied sentence once, in the language used at capture. |
| A destructive disease on the part caused its loss | Another action can remove that part while the disease is present. `Hediff.TickInterval` initiates the actual loss. Match the initiating condition, pawn and exact part. A `RestorePart` prefix alone cannot establish causation. |
| An infection is a new attack | `HediffComp_Infecter.CheckMakeInfection` runs later and knows the parent wound. Link the complication to that event when available. Keep it separate from the original hit. |
| A newly observed pawn was injured today | `PawnGenerator` can retry health generation or reuse a world pawn. `AgeInjuryUtility` invents old injuries and can install a peg leg with no surgeon. Mark a generated condition as pre-existing, with the original date unknown. Keep earlier observed history on returning pawns. |
| Every missing part was lost while alive | `Corpse.IngestedCalculateAmounts` can add a bite-related missing part after death. Distinguish postmortem changes, especially if the pawn is resurrected. |

Use a context stack scoped to the current game, execution thread, patient and action. Match expected changes even when an instigator exists. Prefer a specific inner action over a broader enclosing bill. Pop only the frame that was pushed, including when another patch skips a call or throws. Preserve the original exception. The "prefixes and postfixes only" claim at line 162 needs to include the proposed Harmony finalizers.

### 5. Close records when the actual condition ends

`RestorePartRecursiveInt` skips `diffException` and `keepOnBodyPartRestoration`. `Notify_Resurrected` uses bulk removals, and `Reset` clears health during generation retries. Loading reconstructs the list through `HediffSet.ExposeData`. A pair of removal hooks cannot cover this lifecycle.

Track before-and-after membership for affected pawns at the end of nested changes. Reconcile after load and bulk operations, with a bounded repair pass for direct edits by other mods. Make closure idempotent. Discard rejected generation attempts, archive actual losses once, and use "no longer present" when the reason is unknown. Never infer healing solely from absence. Death, despawn, caravan travel and world-pawn discard are distinct events.

*Evidence* · `Verse/Pawn_HealthTracker.cs` 186–195, 268–285, 447–478 and 986–1048, `Verse/HediffSet.cs` 248–272, `Verse/PawnGenerator.cs` 200–248 and 1188–1283, `Verse/Pawn.cs` 2442–2481.

## Official expansions in any combination

All Core findings still apply. The [matrix](Old-Wounds-DLC-matrix.md) lists each configuration, conditional definitions and regression cases for all ten pairs. The three conditional definitions are only part of the picture. C# branches, child XML conditions, player settings and the pawn's capabilities also affect what can occur.

**Royalty.** A psylink is a `Hediff_Level`. A later increase can use `ChangeLevel` on the same object. Preserve the initial date and track upgrades separately if promised. `PsychicAmplifier` is declared in Core when Royalty **or** Biotech is present. The reward for ritual blinding specifically checks Royalty. Avoid using a def's existence to infer which activity occurred. See `PawnUtility.ChangePsylinkLevel`, `CompUseEffect_InstallImplant.DoEffect` and `RitualOutcomeEffectWorker_Blinding.ApplyExtraOutcome`.

**Ideology.** `JobDriver_Blind.Blind` uses `SurgicalCut` and knows the doer. `JobDriver_Scarify.Scarify` directly adds a permanent injury and accepts only the recipient and part. Its caller knows the doer. The work happens in a toil callback, so wrapping the creation of the iterator misses it. Leave the performer unknown if the executing job cannot be matched. Biosculpting can cure conditions or change age. Its healing cycle can deliberately leave a missing eye alone when the ideology approves of blindness.

**Biotech.** `Hediff_Mechlink` derives from `HediffWithComps`, and control sublinks use `Hediff_Level`. A filter based only on `Hediff_Implant` misses both. A mechlink can be self-installed and extracted from a corpse. `Bill_ResurrectMech.CreateProducts` resurrects and then removes all hediffs. The scarless gene can prevent or cure permanent injuries. The Core surgery outcome XML also contains Biotech-specific sterilization failures. Record the observed effect, even if it differs from the planned procedure.

One particularly misleading case occurs in `Pawn_HealthTracker.CheckForStateChange` around line 567. The death-on-downed branch can add a missing brain with the original damage information when death prevention is present. An injury elsewhere can consequently appear to be a direct brain hit. Preserve the distinction between the initiating damage and the secondary consequence.

**Anomaly.** Treat hidden information as a release blocker. `MetalhorrorImplant` starts invisible. A medical bill can transmit it after the operation, and `MetalhorrorUtility.Infect` assigns its source after `AddHediff` returns. `HediffComp_SurgeryInspectableMetalhorror` even allows an infected surgeon to conceal it. A history row, count, tooltip, attacker link, mirrored text or diagnostic naming that source can spoil the investigation.

- For the MVP, exclude undisclosed conditions and their source details. On legitimate discovery, show only information the game reveals. If no trustworthy onset is available, label the discovery date. Never promote debug-only visibility into permanent player history. Core also has initially hidden stages, including hypothermia, heatstroke and toxic buildup.
- `Hediff_MetalhorrorImplant.Emerge` calls `DamageUntilDowned` and can cause related damage during an inspection. Source fields can be filled after damage returns. A generic helper must never override a known emergence with "found wounded" or blame the doctor for all resulting cuts. Use specifically identified refugee or pod callers for those labels.
- `GameComponent_PawnDuplicator.CopyHediffs` clears the new pawn's list and calls `AddDirect` on selected copies. Mark copied conditions as inherited at duplication, without copying an entire timeline or crediting a second attack. Regeneration can replace a missing part with a temporary `Misc` injury. Death refusal can create scars during resurrection. Chronophagy changes ages and affects two pawns. Verify who received each effect.

**Odyssey.** `VacuumBurn` merges but lacks `HediffComp_GetsPermanent`. Include it explicitly for the promised exposure coverage. `VacuumExposure` is a separate, initially hidden whole-body condition. `Hediff_PorcupineQuill.PostAdd` can immediately remove itself from a non-flesh pawn. `PlanetTile` includes a layer, and conversion to an integer loses it. An orbiting pawn and a surface pawn can therefore collide in a tile-only design.

With Royalty, `VacskinGland` can prevent burns. With Biotech, active vacuum-resistance genes can do the same. With Anomaly, a ghoul's `BloodWarmer` replaces a kidney and its recipe has no outcome effect. Gate optional lookups on the actual content, allow missing definitions, and create no event from exposure alone when no injury occurred.

## Persistence, migration and presentation

### Prefer a per-pawn record for the first release

Keep a small history alongside each tracked pawn. One candidate is a weak association keyed by `Pawn_HealthTracker`, with a Harmony postfix on its `ExposeData` writing a uniquely named, versioned child node containing value snapshots. Vanilla already saves the tracker with the pawn. Verify all Scribe phases and missing-node behavior. This arrangement lets the record follow a caravan, prisoner, corpse or returning pawn, and lets vanilla discard it with its owner. A global lookup can be rebuilt if a later feature needs it.

The trade-off is that discarding the owner ends that pawn's history. Another pawn's record must retain its own attacker snapshot. If permanent colony memorials are a goal, define a separate bounded archive. A custom `GameComponent` remains workable if uninstall behavior is addressed.

**Why removal matters.** `Game.ExposeSmallComponents` deep-saves the component list. For a missing class, `ScribeExtractor.SaveableFromNode<T>` logs the full XML, falls back to the abstract `GameComponent`, then can log the same XML again in its exception handler. `Game.FillComponents` removes null entries. The proposal's promise of a single small error is unsafe. A named child node under an existing vanilla object should be ignored without the mod and disappear on the next unmodded save. Verify that with a populated save before promising clean removal.

*Evidence* · `Verse/Game.cs` 393–487 and 560–646, `Verse/GameComponent.cs`, `Verse/Scribe_Collections.cs` 240–248, `Verse/ScribeExtractor.cs` 85–189, `Verse/Pawn.cs` 4636 and `Verse/Pawn_HealthTracker.cs` 196–208.

| Store | Rule |
| --- | --- |
| Event identity | A save-local event ID and sequence, owner ID, event kind, optional parent event, onset and end, evidence source and last known permanence. A single event can affect multiple parts. |
| Live binding | Map owner and hediff load ID to a record. Validate against the actual pawn, def and part after load. ID zero is valid. `UniqueIDsManager.GetNextID` returns the old counter before incrementing. Avoid allocating vanilla IDs for history. |
| Snapshots | Save def names, optional content pack IDs and fallback labels. Include body definition and a side-specific part path or index plus display label. A bare `Arm` cannot distinguish sides. Treat part indexes as unsafe after body changes. Avoid hard references to removed defs, world objects, pawns or log entries. |
| Time and place | Store game ticks for elapsed time, absolute ticks and event longitude for the date, biological age at the event, and a fallback place label with layer and tile when valid. `Thing.Tile` can be invalid off-map. Use held locations when available. Never substitute the currently viewed map. |
| Retention | Cap closed records and per-injury contributions independently. Keep active bindings while tracked. If details are truncated, retain the original cause and display an omitted count. Scope caches and indexes to one game. |

### Existing saves

At the first completed load without a ledger, identify the exact existing conditions once and store a schema marker. Include pawns in containers and the world, or use a lazy first-seen path with explicit uncertainty. Do not run normal capture during deserialization. Separate migrated records from later missed hooks, skipped categories and pruned history.

- Keep surviving `combatLogText` verbatim and use available source fields. A positive `tickAdded` is when the condition was added in game ticks. Convert it using the save's start offset. If location is unknown, label a reference-time date or show elapsed time alone. Treat zero and missing legacy values as ambiguous. A generated scar's original date is unknown.
- Prefer "Cause unrecorded" or "Present when tracking began" where justified. `lastInjury == SurgicalCut` supports "Surgical cut" at most. It cannot distinguish blinding, artificial-part bookkeeping, a failed operation or elective amputation.
- Leave `combatLogText` untouched. It can still be empty when the injury arrives, and other mods consume it. A mirrored summary would survive without its provenance, duplicate details and fail to preserve removed limbs.

### Health tab

`Hediff.GetTooltip` already appends a localized, colored cause before debug text. A simple postfix appends another block. Keep the existing cause when displayed and add only missing details. When the entry expires, add the saved cause once. Avoid parsing a translated label or globally changing `GetCombatLogInfo`, which also feeds navigation. Cache immutable fragments only. Recompute elapsed time and invalidate rendered text when language, visibility, permanence or later log data changes.

`HealthCardUtility.DrawHediffRow` groups by part and then `UIGroupKey`. It requests per-hediff tooltips, but clicks refer to groups. A weak target can outlive its membership in the battle log. Preserve the game's membership test and jump when valid. Otherwise open the matching record or a filtered list for an ambiguous group. The second argument to `Widgets.ButtonInvisible` controls mouseover sound. Changing `CanEntryBeClicked` alone cannot implement history navigation. Handle `EntryClicked` and provide another route to history when a UI replacement skips the row.

Use the pawn passed to the displayed card. `ITab_Pawn_Health` can display a corpse's inner pawn, and `WITab_Caravan_Health.ExtraOnGUI` uses the same card with operations disabled. A map selection or an available Log tab cannot be assumed in these views. Offer history when the jump cannot be completed.

*Evidence* · `Verse/Hediff.cs` 389–416 and 769–821, `RimWorld/HealthCardUtility.cs` 218–268, 631–825 and 927–966, `Verse/Widgets.cs` 1705–1712, `Verse/TickManager.cs` 53–65, `RimWorld/GenDate.cs` 89–97 and 175–181, `RimWorld.Planet/PlanetTile.cs` and `Verse/Thing.cs` 536–550.

## Other mods

The first table uses evidence from assemblies or source. The second suggests tests based on documented behavior. A shared hook alone does not establish an incompatibility.

### Inspected code

| Mod and evidence | Exposure and recommended test |
| --- | --- |
| Compact Hediffs · [row replacement](https://github.com/PeteTimesSix/CompactHediffs/blob/0971051c045803ee53f1e754a89d9565b7320ce6/CompactHediffs/Source/HarmonyPatches/HealthCardUtility_Patches.cs#L82-L98) and [custom renderer](https://github.com/PeteTimesSix/CompactHediffs/blob/0971051c045803ee53f1e754a89d9565b7320ce6/CompactHediffs/Source/Rimworld/CustomHealthCardUtility.cs#L326-L349) | **Yes, this revision calls `Hediff.GetTooltip`** for individual hediffs and replacement parts. It replaces vanilla row drawing and [passes the whole group to click delegates](https://github.com/PeteTimesSix/CompactHediffs/blob/0971051c045803ee53f1e754a89d9565b7320ce6/CompactHediffs/Source/Rimworld/CustomHealthCardUtility.cs#L513-L521). Test two unrelated wounds on one part, only one with a live log. Never silently select the first historical wound. |
| [Vanilla Expanded Framework](https://steamcommunity.com/sharedfiles/filedetails/?id=2023507013) · installed 1.7 `VEF.dll` | `CompApparelHediffs.CompTick` and `CompWeaponHediffs.AssignHediffs` remove entries directly from the list. `HediffComp_RegrowLimbs` restores a part and adds regeneration conditions. Equip, transfer and remove items, then regrow a limb. Expect no gear-induced history spam, stale bindings or fictitious surgeries. |
| Outposts module · Framework's 1.7 `Outposts.dll` | `Outpost.OutpostHealthTickInterval` removes healed injuries directly and calls `PostRemoved` on them. `WITab_Outpost_Health.ExtraOnGUI` draws the regular health card. Send a wounded pawn to an outpost, heal there and return. Verify one closure, correct off-map history and no need for a selected map pawn. |
| Same Room Lovin' · sibling project, `SRL_LovinUtility.cs` 155–178 | A successful Biotech pregnancy is added through the proposed hook. "Anything visible without a cause" could turn it into an unknown injury. Treat this as a negative test for the inclusion filter. |
| Combat Extended · [projectile handling](https://github.com/CombatExtended-Continued/CombatExtended/blob/bc7503827000a336c1aaec6016ef865cf34bfc6b/Source/CombatExtended/CombatExtended/Projectiles/BulletCE.cs#L75-L126) and [damage worker changes](https://github.com/CombatExtended-Continued/CombatExtended/blob/bc7503827000a336c1aaec6016ef865cf34bfc6b/Source/CombatExtended/Harmony/Harmony_DamageWorker_AddInjury.cs#L66-L111) | The inspected source changes armor handling, can apply secondary damage in a nested call, and conditionally associates primary results with a log. Test a secondary wound and a missing launcher. Keep true secondary effects, avoid duplicate attack credit and tolerate missing sentences. Pin the actual game-compatible build for runtime testing. |

### Additional compatibility tests

| Family | What to verify |
| --- | --- |
| [Who shot my leg off?](https://steamcommunity.com/sharedfiles/filedetails/?id=3491552121) (package `Tixiv.WhoShotMyLegOff`) and its [1.7 port](https://steamcommunity.com/sharedfiles/filedetails/?id=3852896621) | As its Workshop description explains, it patches only the function that gets a hediff's battle log entry, which keeps the game's cause line in the tooltip after the battle log forgets the fight, and it also shows how long ago a wound happened. Keep capturing history, suppress duplicate cause and elapsed lines, and continue to supply missing context. Test live, expired and grouped entries in both load orders. The port is linked from the [original Workshop discussion](https://steamcommunity.com/sharedfiles/filedetails/comments/3491552121); its package ID and behavior remain unverified. |
| [Nice Health Tab](https://steamcommunity.com/sharedfiles/filedetails/?id=3328729902) and other health UIs | Its custom display and vanilla-list option need separate checks. The current custom renderer's call to `Hediff.GetTooltip` remains unverified. Count calls during actual hover and confirm the visible text, click and history button. Keep a separate key binding or pawn action. A virtual override that skips the base method can also bypass a postfix. |
| [Medical System Expansion 2](https://steamcommunity.com/sharedfiles/filedetails/?id=2056706586), [Elite Bionics Framework](https://github.com/Vectorial1024/EliteBionicsFramework) and custom races | Prosthetic subparts may remain damageable and maximum part health can change. Test an independently injured bionic finger and an asymmetric body. Suppress only proven synthetic descendants. Do not infer loss from vanilla HP thresholds or human anatomy. |
| [Surgery Improved](https://steamcommunity.com/sharedfiles/filedetails/?id=3233032071) and custom recipe workers | Failure consequences can change. Test a failure with a returned implant, no new injury, or damage to a different part. Use the actual operation outcome. A missing vanilla signal must remain unknown. |
| [Character Editor](https://steamcommunity.com/sharedfiles/filedetails/?id=1874644848) and [Character Creator](https://steamcommunity.com/sharedfiles/filedetails/?id=3762126187) | Edit health, copy a pawn and import into another colony. Avoid linking a reused numeric ID to an unrelated attacker. Validate save provenance before enabling links. Mark imported history as unverified when necessary. |
| [Multiplayer](https://github.com/rwmt/Multiplayer/wiki/Mod-support), performance mods and other Harmony patches | Test earlier prefixes skipping the original, changed patch order, cached tooltips and nested exceptions. Keep saved state independent of which client opened a window, UI language, wall time and random draws. Avoid a multiplayer compatibility claim until a synchronized test passes. |

## Recommended release scope

1. **First playable slice.** Track injuries, primary losses and actual installations or removals. Include exposure explicitly. Replace "anything visible" with a documented inclusion rule. Start with cause preservation, the archive, a simple read-only history view, save migration and hidden-condition tests. Keep detailed quest, ritual and entity attribution optional until each has an identified source.
2. **Pawn coverage.** Keep lightweight causes for eligible injuries on any pawn, including attackers who might be recruited. Retain fuller bounded history for player-relevant pawns, including prisoners, slaves and colony animals. This gives a recruit's surviving scars a history. Earlier healed incidents may be unavailable under that policy. State that trade-off.
3. **Attacker view.** Defer it. Record the attacker snapshot now, including faction at the time. Build a reverse index from retained public events later. Make broken links harmless after discard, cloning or mod removal.
4. **Cost and release checks.** Filter early. Aggregate repeated burns, rate-limit diagnostic stacks and avoid world scans during tooltip drawing. Measure additions, merges, allocations, save bytes, load time and hover cost against a control with a large raid, repeated pawn generation, many animals and long-running exposure. "Negligible" remains unmeasured. Test a non-English language and narrow UI.

I would keep *Old Wounds* as a working title. Name and package-ID availability remain unchecked.

## Evidence boundary

Game source references use the namespaces and line numbers from a fresh export using the proposal's ILSpy command. The installed `Assembly-CSharp.dll` SHA-256 was `4957abfe8a95520371d3559cda67308e31442277b2a5bbe659410ea8250fdbeb`. Links to the inspected Compact Hediffs and Combat Extended code are pinned to those revisions. Local assembly findings cover Vanilla Expanded Framework's 1.7 files. No third-party mod was installed or activated for the review.
