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

To keep the game's window from coming up, add `--headless`. The tooltips are read as text, so every check but the settings page's runs without the window; with `--headless` the game draws nothing, so `main` skips the page and says so.

To save screenshots of the settings page, give a folder: `--shots DIR`. Each configuration's `main` saves two in `DIR/<config>/`: the page as the mod ships, and after the first clicks, with the menu for "Time since" open.

To check Old Wounds with another mod, give that mod's folder: `--with-mod DIR`, again for each one. It is copied into `Mods` for the run, without its `PublishedFileId.txt`, and loads in every scenario, after Harmony and before Old Wounds; `remove` then loads Harmony too, as the colony `main` saved holds the mod's own data. `main` has checks of its own for [Quality Colors (Continued)](https://steamcommunity.com/sharedfiles/filedetails/?id=3513846773), `packageId` `DawnsGlow.qualcolor`, and says it skips them when it isn't loaded:

```bash
Tests/InGame/run.sh --with-mod "$HOME/Library/Application Support/Steam/steamapps/workshop/content/294100/3513846773"
```

### The Workshop preview

The image the game's mod list and the Steam Workshop show, `About/Preview.png`, is made from a scene in the game. `--preview DIR` runs, instead of the tests, a `preview` scenario alone, in `core` unless `--config` names another, in a window of 1920 x 1200 with the interface at scale 1.5. It starts a quick-test colony and makes Hana, who lost her left leg to Vex's rifle at New Hope a year and a half before and has older scars higher up. It opens her health tab and saves `DIR/<config>/preview-scene.png`. With `--mouse X,Y`, in that screenshot's pixels from its top left, it then moves the mouse there and, once the tooltip is up, saves `preview-tooltip.png`; `620,337` is on the missing leg's row. `compose_preview.py` then puts the title on the left and the health tab with the tooltip on the right, lifted off the map. It needs a TrueType font for the title, which isn't in the repository: the current image uses RimWordFont. It stops if the tab or the tooltip isn't where it expects.

```bash
Tests/InGame/run.sh --preview DIR --mouse 620,337
uv run Tests/InGame/compose_preview.py DIR/core/preview-tooltip.png TITLE_FONT.ttf "Old Wounds/About/Preview.png"
```

### The benchmark

`--perf N` runs, instead of the tests, a large battle with Old Wounds and without, to measure what the mod costs in time and memory. It runs in `core` unless `--config` names another, without the window, and the loader (`Plain/OWTestPerf.cs`) does the work, so the same code runs both ways:

1. `perf-setup` starts a quick-test colony without Old Wounds, adds 40 colonists, drafted, with guns, on the open field nearest the map's center, and 80 pirates about 45 cells off, with orders to assault and never to flee, kidnap or steal. It saves that as the battle.
2. `perf-on-1`, `perf-off-1` and so on load the battle, paused, and play 5,000 ticks of it within one frame, from one random seed, `N` times with Old Wounds and `N` times without, in turn. Harmony is loaded both ways, so only Old Wounds differs. Each run measures the time the ticks take, the process's CPU time, the bytes allocated and the managed heap before and after. It counts the dead, the downed and the wounds, to compare the battles. With Old Wounds it also counts the causes recorded, and measures the memory they alone hold by releasing every one and collecting. It then saves the colony and measures the save's size and the time it took, and how much of the save is the causes. `/usr/bin/time` gives the game's peak memory.
3. `perf-probe` plays the battle once more with Old Wounds, each of its patch methods wrapped in a timer, for the time that is Old Wounds' own. It measures what the timers themselves cost too.

```bash
Tests/InGame/run.sh --perf 5
```

`OW_PERF_COLONISTS`, `OW_PERF_RAIDERS` and `OW_PERF_TICKS` change the battle's size. At the end, `run.sh` gives a table of the runs, the median of each measure both ways, the causes' memory and the probe's timings.

Old Wounds draws no random numbers, so with the same seed both ways usually play the same battle, to the last wound. The game itself sometimes plays another, without Old Wounds as well as with it, so the medians count only the runs that played the battle played most often both ways. The table marks the others, with the stretch of ticks where they parted. The quick-test map is new each time, so each `--perf` run has a battle of its own: compare runs within one, not across.

Results on 2026-12-14, on an M2 Mac with 24 GB, RimWorld 1.7.5028, five pairs and the probe: all ten timed runs played the same battle, 129 fighters, of whom 62 died and 19 were downed, with 841 wounds. The probe run played another from between ticks 1,500 and 2,000, with 822 wounds, close enough for its timings.

- **Time.** Old Wounds' own code took 43.7 ms of the probe run's 12.0 s of ticks (0.36%), over 81,741 calls; 4.2 ms of that is the timers' own. The exposure frames on the cold, heat and terrain checks took 34 ms of it, 12,811 calls each: every pawn on the map, animals too, every 60 ticks. Recording the battle's 1,009 hediff additions took 8.5 ms, and the merges 1 ms. The runs' medians differ by +1.8% in time and +5.6% in CPU time, well inside each mode's own spread: 10.8 to 11.9 s with the mod, 10.1 to 11.7 s without, and one run of 19.0 s while the Mac was busy. The comparison can't see a cost this small; the probe can.
- **Memory.** After a full collection, the managed heap starts 0.9 MB larger with the mod loaded, out of 551 MB, and grows 0.6 MB more over the battle: 16.0 against 15.4 MB. The 655 causes alone hold 164 KB, about 250 bytes each. The game's memory, 1.1 to 1.4 GB, moves in steps of about 115 MB from run to run either way, so it shows nothing of the mod.
- **The save.** It is 451 KB larger, 19.8 against 19.3 MB (+2.3%), 444 KB of it the causes, about 690 bytes each. Old Wounds' part of saving took 8 ms of 0.8 s.

The script prints every check, then `PASSED` or `FAILED` for each scenario, and at the end a summary. It exits with 1 if any failed. A scenario passes only when the game's log is from that launch, the game quit by itself with status 0, the harness logged `RESULT PASS` after at least one check, and the log has no `ERROR`, `FATAL` or `CRITICAL` record after the game logged its command line. Each scenario's log is kept in `$TMPDIR/oldwounds-ingame-tests/results/<configuration>-<scenario>.log`.

## Scenarios

| Scenario | Checks |
| --- | --- |
| `main` | Starts a quick-test colony. Old Wounds is loaded, its preview image loads at 1280 x 720, each of its eleven patches is in place, and every text it shows has its English translation. Then, on test pawns made without wounds or gear: **Bob's arm.** A cut on Bob's hand from Zed records Zed. Vex, of an enemy faction, shoots Bob's arm off with a good assault rifle: the missing arm records Vex, the faction, the rifle and its quality, the tick, the place and Bob's age, and its tooltip shows them under one "Cause:" line, as the mod ships: the date, "(just now)", the age and the place, joined by " · ", with Vex in the game's color for names and "just now" in its color for times. The rifle's quality reads as the game labels it. **Quality Colors** (only when `--with-mod` loads it): it colors the game's quality labels, and the tooltip keeps its color for the rifle's quality; with that color changed while the game runs, as its settings page changes it, the tooltip takes the new one at once, and the old one when it is changed back. The scar on the hand went with the arm, and the missing hand and fingers under it record nothing. With the debug view on, the cause comes before the game's debug text. Mara installs a bionic arm, which goes on the shoulder: nothing on the shoulder or the arm records a cause, not even the arm the game marks as missing under the bionic one. She removes it again: the missing shoulder records her operation, not failed, and its tooltip names it. **A failed operation** wounds Ann and installs nothing, and each wound records Mara's failed operation. As the game's failed operations can, it sometimes kills her, which the log then says; nothing after it needs her. **Merges.** Burns from Vex and then Zed on Cal's leg are one wound, which keeps Vex first and Zed as the latest, and its tooltip gives both; once it is tended, Zed's next burn is a wound of its own. **The battle log.** A shot logged as the game logs one gives Dee's wound the game's sentence: while the log keeps the fight, the tooltip has the game's cause line and the mod adds only the date and place; once the log has dropped it, the mod shows the sentence itself, once, with its names in the game's color for them. **Not recorded.** A bruise added with no damage records no cause, only when, and dev mode names the code that added it. **Burning ground.** A burn from the ground under Eve, which burns for the test only, records the ground, and no action frame is left open. **An attacker without a name.** A scratch from a wild animal records what it was, not a name, and the tooltip doesn't color it as one. **Made with the pawn.** An old pawn's wounds from its making record that, with no time, and the tooltip has no date. **Unseen** (Anomaly only): a cut from an attacker with Horaxian invisibility records nothing about it, and the tooltip says only "an unseen attacker". **The time line's settings.** They start as the mod ships them. On plain values, the line reads right in each time style, to two units, the largest only or a decimal (which counts days under a year), "just now" under an hour, with no age or place known, in another order with another separator, starting with a capital whichever part comes first, without some parts and with none; the parts move up and down but not past either end, and Reset puts everything back. As the mod ships, only the time since, or "just now", is in the game's color for times, with the line's capital inside the color, and with that setting off nothing is. "On record for" gives two units, one, a decimal, or "less than an hour", and nothing when the line shows no time since. Changed while the game runs, the settings apply at once to both of Cal's burn's time lines and to its names: as the mod ships, both attackers and both times are colored, and with both highlights off neither is, and the text is the same. With every part off the causes stay. Written to their file and read again as the game does at startup, they come back whole, also with a separator of spaces only, one with brackets or an empty one, and as the mod ships, following the language's separator; a file with a part twice and one missing gives each part once. Then the colony is saved without the harness's game component, the save holds a cause for each test wound, and the log gives how much of the save the causes take. **The settings page** (not with `--headless`): it opens in the game's settings window, fits it with its 16 controls inside, and its preview shows the example wounds, the older under an example cause, with the name and the times colored and the quality as the game labels it. The harness then clicks, through the engine's own input as a player's mouse would: a down arrow moves a part, a switch turns the place off, the buttons for the time since and the time style open their menus, the names' and the time's highlight switches turn off and the preview loses those colors, the time's switch turns it off, the time's highlight switch, dimmed, then stays off, the time style's button, dimmed, then opens nothing, and Reset puts the settings back, with the preview. Closing the window writes the settings. |
| `load` | Starts at the main menu and loads the colony `main` saved. Every test wound has the cause it was saved with, compared field by field. Bob's missing shoulder and Cal's merged burn still show their causes, and a new cut on Bob, from an attacker made after the load, is recorded: not from Vex, a free world pawn, whom the game may have reused for a pawn of its own, and not on Ann, who may have died in `main`'s failed operation. |
| `remove` | Starts at the main menu without Old Wounds or Harmony (with `--with-mod`, with Harmony and those mods), with the loader, and loads the colony `main` saved. The game loads the causes' nodes without an error (the scenario fails on any). The loader saves the colony again: the new save has none of the causes. |
| `reinstall` | Starts at the main menu with Old Wounds again and loads the colony `remove` saved. No test wound has a recorded cause. Bob's missing shoulder falls back to "Cause: not recorded" and how long the game has had it, and Dee's gunshot still shows the game's sentence, once. A new cut on Bob from a new attacker is recorded. |

The tests don't yet cover frostbite, heat burns or vacuum burns, whose frames work as the burning ground's does, or a scar cured by a treatment, which the game removes as it removes any hediff.

## What it changes, and puts back

- It takes a lock on the install, on the log folder and on the tests' folder for the run (`.owtest-lock`), and stops if another run holds one, or if RimWorld is running.
- It builds the harness, which builds the mod (`Old Wounds/1.7/Assemblies/OldWounds.dll`) first, and the loader.
- It copies the mod, the harness, the loader and Harmony into RimWorld's `Mods` folder as `OWTest_OldWounds`, `OWTest_Harness`, `OWTest_Plain` and `OWTest_Harmony`, and removes them afterward. Harmony's copy has no `PublishedFileId.txt`, so the game takes it for a local mod.
- Any other copy of the mod or of Harmony in `Mods` is moved into `$TMPDIR/oldwounds-ingame-tests/parked-mods` for the run and moved back afterward. A Workshop copy can stay: the game gives it a `_steam` suffix.
- `Player.log` and `Player-prev.log` are backed up and put back afterward.
- The game runs with a throwaway save-data folder (`-savedatafolder`), so your saves, mod list, settings and options aren't touched. Its `ModsConfig.xml` lists the configuration's expansions and the scenario's mods, and `Prefs.xml` gives a window, no sound and dev mode.

Environment variables: `RIMWORLD_DIR`, `LOG_DIR` and `HARMONY_DIR` for other install places, `OW_TEST_DIR` for the work folder, `OW_TEST_TIMEOUT` (seconds per launch, default 300, or 900 with `--perf`), and the benchmark's `OW_PERF_*`. Ctrl-C stops the game and the run, and puts everything back.
