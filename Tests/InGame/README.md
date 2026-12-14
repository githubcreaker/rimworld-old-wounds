# In-game tests

These tests run the mod in RimWorld 1.7 itself, in seven expansion configurations: no expansion (`core`), all five (`all`), and each alone (`Royalty`, `Ideology`, `Biotech`, `Anomaly`, `Odyssey`), as [DESIGN.md](../../DESIGN.md#6-testing) sets out. In each configuration the game starts four times, once per scenario. A small test mod, the harness (`Harness/`, `packageId` `owtest.harness`), runs the checks, logs each to the game's log, and quits the game. A second, the loader (`Plain/`, `packageId` `owtest.plain`), names nothing from Old Wounds, so the game can run it without the mod. `run.sh` does the setup, runs each scenario and reads the results.

## Running them

Requirements: macOS, RimWorld 1.7 from Steam in its default place (or set `RIMWORLD_DIR`), Harmony from the Steam Workshop (or set `HARMONY_DIR` to its folder), the .NET 10 SDK or a later one, and `timeout`, which recent macOS has. RimWorld must not be running.

From the repository root:

```bash
Tests/InGame/run.sh
```

Each launch takes 8 to 25 seconds, so all seven configurations take about six minutes. To run some only, name them:

```bash
Tests/InGame/run.sh --config core --config Anomaly
```

To keep the game's window from coming up, add `--headless`. No check needs the window: the tooltips are read as text.

The script prints every check, then `PASSED` or `FAILED` for each scenario, and at the end a summary. It exits with 1 if any failed. A scenario passes only when the game's log is from that launch, the game quit by itself with status 0, the harness logged `RESULT PASS` after at least one check, and the log has no `ERROR`, `FATAL` or `CRITICAL` record after the game logged its command line. Each scenario's log is kept in `$TMPDIR/oldwounds-ingame-tests/results/<configuration>-<scenario>.log`.

## Scenarios

| Scenario | Checks |
| --- | --- |
| `main` | Starts a quick-test colony. Old Wounds is loaded, each of its eleven patches is in place, and every text it shows has its English translation. Then, on test pawns made without wounds or gear: **Bob's arm.** A cut on Bob's hand from Zed records Zed. Vex, of an enemy faction, shoots Bob's arm off with a good assault rifle: the missing arm records Vex, the faction, the rifle and its quality, the tick, the place and Bob's age, and its tooltip shows them, with the date, under one "Cause:" line. The scar on the hand went with the arm, and the missing hand and fingers under it record nothing. With the debug view on, the cause comes before the game's debug text. Mara installs a bionic arm, which goes on the shoulder: nothing on the shoulder or the arm records a cause, not even the arm the game marks as missing under the bionic one. She removes it again: the missing shoulder records her operation, not failed, and its tooltip names it. **A failed operation** wounds Ann and installs nothing, and each wound records Mara's failed operation. **Merges.** Burns from Vex and then Zed on Cal's leg are one wound, which keeps Vex first and Zed as the latest, and its tooltip gives both; once it is tended, Zed's next burn is a wound of its own. **The battle log.** A shot logged as the game logs one gives Dee's wound the game's sentence: while the log keeps the fight, the tooltip has the game's cause line and the mod adds only the date and place; once the log has dropped it, the mod shows the sentence itself, once. **Not recorded.** A bruise added with no damage records no cause, only when, and dev mode names the code that added it. **Burning ground.** A burn from the ground under Eve, which burns for the test only, records the ground, and no action frame is left open. **Made with the pawn.** An old pawn's wounds from its making record that, with no time, and the tooltip has no date. **Unseen** (Anomaly only): a cut from an attacker with Horaxian invisibility records nothing about it, and the tooltip says only "an unseen attacker". Last, the colony is saved without the harness's game component, the save holds a cause for each test wound, and the log gives how much of the save the causes take. |
| `load` | Starts at the main menu and loads the colony `main` saved. Every test wound has the cause it was saved with, compared field by field. Bob's missing shoulder and Cal's merged burn still show their causes, and a new cut from Vex is recorded. |
| `remove` | Starts at the main menu without Old Wounds or Harmony, with the loader, and loads the colony `main` saved. The game loads the causes' nodes without an error (the scenario fails on any). The loader saves the colony again: the new save has none of the causes. |
| `reinstall` | Starts at the main menu with Old Wounds again and loads the colony `remove` saved. No test wound has a recorded cause. Bob's missing shoulder falls back to "Cause: not recorded" and how long the game has had it, and Dee's gunshot still shows the game's sentence, once. A new cut from Vex is recorded. |

The tests don't yet cover frostbite, heat burns or vacuum burns, whose frames work as the burning ground's does, or a scar cured by a treatment, which the game removes as it removes any hediff.

## What it changes, and puts back

- It takes a lock on the install, on the log folder and on the tests' folder for the run (`.owtest-lock`), and stops if another run holds one, or if RimWorld is running.
- It builds the harness, which builds the mod (`Old Wounds/1.7/Assemblies/OldWounds.dll`) first, and the loader.
- It copies the mod, the harness, the loader and Harmony into RimWorld's `Mods` folder as `OWTest_OldWounds`, `OWTest_Harness`, `OWTest_Plain` and `OWTest_Harmony`, and removes them afterwards. Harmony's copy has no `PublishedFileId.txt`, so the game takes it for a local mod.
- Any other copy of the mod or of Harmony in `Mods` is moved into `$TMPDIR/oldwounds-ingame-tests/parked-mods` for the run and moved back afterwards. A Workshop copy can stay: the game gives it a `_steam` suffix.
- `Player.log` and `Player-prev.log` are backed up and put back afterwards.
- The game runs with a throwaway save-data folder (`-savedatafolder`), so your saves, mod list, settings and options aren't touched. Its `ModsConfig.xml` lists the configuration's expansions and the scenario's mods, and `Prefs.xml` gives a window, no sound and dev mode.

Environment variables: `RIMWORLD_DIR`, `LOG_DIR` and `HARMONY_DIR` for other install places, `OW_TEST_DIR` for the work folder, `OW_TEST_TIMEOUT` (seconds per launch, default 300). Ctrl-C stops the game and the run, and puts everything back.
