# Old Wounds · DLC compatibility matrix

RimWorld 1.7.5028 rev893 · 13 December 2026 · [Design review](Old-Wounds-review.md)

> **Note.** Old Wounds now exists and tests seven of these configurations: Core only, all five expansions, and each alone. [DESIGN.md](DESIGN.md#6-testing) section 6 explains the choice, and [Tests/InGame/README.md](Tests/InGame/README.md) lists what runs.

**All 32 sets were checked against the installed XML. The gameplay scenarios below are proposed tests.** When this was written, on 13 December 2026, no build of Old Wounds existed yet. A row describes the input to a future test run, with no pass or fail implied.

## What the scan found

I read the top-level `HediffDef` declarations in the six installed `Data/<pack>/Defs` trees, excluded abstract definitions, and evaluated the containing pack, `MayRequire` and `MayRequireAnyOf` for every subset. The 53 files with declarations contain 324 distinct concrete names. **Defs** counts those declarations for each set. Generated definitions, runtime code and third-party patches are outside this count.

**Mergeable** counts definitions with `injuryProps.canMerge` true, following named XML parents. The count covers this property only. Actual merges also depend on matching definition and part, treatment, permanence and the implementation of `TryMergeWith`.

- Core contributes `Burn`, `ElectricalBurn`, `ChemicalBurn`, `AcidBurn`, `Crush`, `Shredded` and `Frostbite`. The first four inherit from `BurnBase`.
- Anomaly adds `PsychicInjury` and `PsychicInjurySkin`. Odyssey adds `VacuumBurn`. See each pack's `Defs/HediffDefs/Hediffs_Local_Injuries.xml`.
- Three concrete definitions have additional top-level conditions. `PsychicAmplifier` requires Royalty **or** Biotech, even though its file is in Core. `VacskinGland` requires Odyssey and Royalty. `BloodWarmer` requires Odyssey and Anomaly. See `Core/Defs/HediffDefs/Hediffs_Psycasts.xml` line 57 and `Odyssey/Defs/HediffDefs/Hediffs_BodyParts_Prosthetic.xml` lines 6 and 206. Availability of a definition alone says nothing about gameplay access.

For each set I also checked 17 named definitions against expected presence or absence, including core surgery, missing parts, carcinomas, five expansion-specific groups and the conditional definitions. All 544 comparisons agreed. These checks do not simulate RimWorld's loader.

## Configuration checklist

Core is included in every row. **Pair tests** use the first letter of each expansion in release order. Apply the baseline and the single-expansion tests for every enabled pack, then the matching pair tests. Each of the ten pairs appears in eight rows.

| Enabled expansions | Defs | Mergeable | Conditional definitions present | Pair tests |
| --- | ---: | ---: | --- | --- |
| Core only | 126 | 7 | — | — |
| Royalty | 172 | 7 | PsychicAmplifier | — |
| Ideology | 148 | 7 | — | — |
| Biotech | 172 | 7 | PsychicAmplifier | — |
| Anomaly | 198 | 9 | — | — |
| Odyssey | 137 | 8 | — | — |
| Royalty + Ideology | 194 | 7 | PsychicAmplifier | RI |
| Royalty + Biotech | 217 | 7 | PsychicAmplifier | RB |
| Royalty + Anomaly | 244 | 9 | PsychicAmplifier | RA |
| Royalty + Odyssey | 184 | 8 | PsychicAmplifier, VacskinGland | RO |
| Ideology + Biotech | 194 | 7 | PsychicAmplifier | IB |
| Ideology + Anomaly | 220 | 9 | — | IA |
| Ideology + Odyssey | 159 | 8 | — | IO |
| Biotech + Anomaly | 244 | 9 | PsychicAmplifier | BA |
| Biotech + Odyssey | 183 | 8 | PsychicAmplifier | BO |
| Anomaly + Odyssey | 210 | 10 | BloodWarmer | AO |
| Royalty + Ideology + Biotech | 239 | 7 | PsychicAmplifier | RI, RB, IB |
| Royalty + Ideology + Anomaly | 266 | 9 | PsychicAmplifier | RI, RA, IA |
| Royalty + Ideology + Odyssey | 206 | 8 | PsychicAmplifier, VacskinGland | RI, RO, IO |
| Royalty + Biotech + Anomaly | 289 | 9 | PsychicAmplifier | RB, RA, BA |
| Royalty + Biotech + Odyssey | 229 | 8 | PsychicAmplifier, VacskinGland | RB, RO, BO |
| Royalty + Anomaly + Odyssey | 257 | 10 | PsychicAmplifier, VacskinGland, BloodWarmer | RA, RO, AO |
| Ideology + Biotech + Anomaly | 266 | 9 | PsychicAmplifier | IB, IA, BA |
| Ideology + Biotech + Odyssey | 205 | 8 | PsychicAmplifier | IB, IO, BO |
| Ideology + Anomaly + Odyssey | 232 | 10 | BloodWarmer | IA, IO, AO |
| Biotech + Anomaly + Odyssey | 256 | 10 | PsychicAmplifier, BloodWarmer | BA, BO, AO |
| Royalty + Ideology + Biotech + Anomaly | 311 | 9 | PsychicAmplifier | RI, RB, RA, IB, IA, BA |
| Royalty + Ideology + Biotech + Odyssey | 251 | 8 | PsychicAmplifier, VacskinGland | RI, RB, RO, IB, IO, BO |
| Royalty + Ideology + Anomaly + Odyssey | 279 | 10 | PsychicAmplifier, VacskinGland, BloodWarmer | RI, RA, RO, IA, IO, AO |
| Royalty + Biotech + Anomaly + Odyssey | 302 | 10 | PsychicAmplifier, VacskinGland, BloodWarmer | RB, RA, RO, BA, BO, AO |
| Ideology + Biotech + Anomaly + Odyssey | 278 | 10 | PsychicAmplifier, BloodWarmer | IB, IA, IO, BA, BO, AO |
| Royalty + Ideology + Biotech + Anomaly + Odyssey | 324 | 10 | PsychicAmplifier, VacskinGland, BloodWarmer | RI, RB, RA, RO, IB, IA, IO, BA, BO, AO |

## Tests to run once capture exists

Use an isolated save and configuration per set. Same Room Lovin's `Tests/InGame/README.md` (in `~/Developer/rimworld-same-room-lovin`) describes repeating `--without-dlc` to build a temporary `ModsConfig.xml`. Its `-mod=` route loads every installed DLC. Assert all five `ModsConfig.*Active` values at startup. Keep skipped checks distinct from passes. The renderer needs a windowed run for hover, grouped clicks and layout.

### Baseline for every row

1. Start with a generated scar and a healthy pawn. Load a second save created without Old Wounds. Check that old records appear once and never acquire a fabricated surgeon, attacker or local date.
2. Apply two mergeable burns on the same part from different sources, then repeat with a tended or permanent injury. Check the surviving IDs and contributions before and after reloading. A rejected addition must leave no record.
3. Lose an arm, install a bionic, remove it and restore a natural part. Check the side, archived losses, operation results and surviving hediffs at every step. Count the player-visible events, including exactly zero extra finger amputations caused by installation.
4. Compare successful, failed, interrupted and removal-only operations. Trigger disease loss and a wound infection separately. Check that an unrelated event nested in a medical bill keeps its own cause.
5. Capture a former enemy, discard a different attacker, let the log entry expire, save and reload. Compare the victim's snapshot, filtered history, grouped row handling and log navigation. Repeat after a map change, death and resurrection.
6. Match a control run without the mod for health state, battle text, pawn retention and random outcomes. Check for new errors and unresolved references. Repeated hovers must leave saved history unchanged.

### Single-expansion tests

| Pack | Trigger and expected result |
| --- | --- |
| Royalty | Acquire a psylink, then increase its level. Keep one live binding, with an optional upgrade event. Restore the affected part in a controlled test and retain any protected condition that survives. |
| Ideology | Run blinding and scarification, then a biosculpter cure and age reversal. Distinguish the ritual from a medical operation. Record only actual cures and keep the original age. Also test a colony using classic play with Ideology enabled. |
| Biotech | Install a mechlink, upgrade a control sublink, extract a mechlink from a corpse and resurrect a mech. Try a failed reproductive procedure and a scarless pawn. Verify retained implants, in-place level changes, actual complications and removals. |
| Anomaly | Inspect a hidden metalhorror, including a failed detection and a real emergence. Duplicate a scarred pawn, use chronophagy, then test regeneration and death refusal. No hidden details, inherited attacker credit or stale live records. |
| Odyssey | Compare vacuum exposure and repeated burns, move between orbit and surface, and abandon the old map. Preserve the original date and place. A porcupine quill that removes itself from a non-flesh pawn must leave no live record. |

### Pair tests

These scenarios target interactions worth exercising. Some combine independent systems on one pawn to test the ledger. They do not imply that each pair adds a bespoke game rule.

| Pair | Trigger | Required observation |
| --- | --- | --- |
| RI | Positive blinding ritual with a psylink gain | Distinguish the eye loss from the subsequent gain or level increase. Without Royalty the reward branch must stay inactive. |
| RB | A pawn has both a psylink and a mechlink on the brain | Keep distinct bindings. Removing one must leave the other intact. Also check the Biotech-only XML case. |
| RA | Duplicate a pawn with a psylink and an artificial limb | Compare the actual copied conditions with the original. Never replay prior operations as new events on the duplicate. |
| RO | Install a vacskin gland and repeat a controlled vacuum exposure | Record the implant. When the gland prevents burns, create no burn event. Track actual exposure separately. |
| IB | Compare a scarless gene cure with a biosculpter cure of a pre-existing scar | Close a given record once, including when later treatment finds nothing left to cure. |
| IA | Apply age reversal and chronophagy at different times | Preserve earlier ages. Check both participants, including any cures on the invoker and injuries on the target. |
| IO | Carry a pawn with ritual scars to orbit, then land elsewhere | Keep the original place and distinguish later vacuum events. |
| BA | Duplicate a mechanitor with a scar and control sublink | Compare against `duplicationAllowed`. The mechlink and control sublink are excluded. Preserve separate owner IDs even with identical names. |
| BO | Compare normal skin with an active vacuum-resistant gene | No burn through `VacuumUtility.CanBeVacuumBurnt` when the gene blocks it. Check exposure independently. |
| AO | Install a blood warmer on a ghoul, then exercise regeneration | Identify the correct kidney and actual installation. This recipe has a null surgery outcome effect. A missing outcome object alone cannot mean failure. |

**Combined stress case.** With all packs, repeat a multi-source injury, operation, map move, duplicate and reload. Load another colony in the same process. Verify no static state or ID links cross games. Separately remove Old Wounds from a copy of a populated save, reload, save again, and reinstall. Check error count and log size as well as whether the save opens.
