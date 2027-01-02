# Old Wounds

Hover over a wound, scar or missing body part on RimWorld's Health tab to see what happened. Old Wounds can tell you who caused the injury, what weapon they used, when and where it happened and how old the pawn was.

Requires RimWorld 1.7 and [Harmony](https://steamcommunity.com/sharedfiles/filedetails/?id=2009463077). No DLC required.

Get it from the [Steam Workshop](https://steamcommunity.com/sharedfiles/filedetails/?id=3863397236). Without Steam, extract the ZIP from the [latest release](https://github.com/githubcreaker/rimworld-old-wounds/releases/latest) into the game's `Mods` folder.

Inspired by Tixiv's [Who shot my leg off?](https://steamcommunity.com/sharedfiles/filedetails/?id=3491552121) and written from scratch. See [Credits](#credits).

## What it shows

In the [Workshop preview](Old%20Wounds/About/Preview.png), hovering over a missing leg shows this under the game's description.

```text
Cause: Vex (mercenary gunner, Red Fang Band), with assault rifle (good)
11th of Aprimay, 5500 (1 year, 2 quadrums ago) · age 34 · at New Hope
```

RimWorld describes many combat injuries in the battle log. The tooltip keeps that sentence even after the fight leaves the log. When the game supplies no sentence, Old Wounds uses its own record, as in the preview.

- **Combat.** The cause can include the attacker's name, role or species, faction at the time, weapon and its quality. Ordinary bullets and explosive rounds keep the original weapon's quality if the shooter changes guns before impact. If a save loses the shooter, Old Wounds leaves the weapon out of its own record. For an animal or an unarmed attacker, it can say what they hit with. If the wound's label already names the weapon, as in "Gunshot (assault rifle)", Old Wounds leaves it out of its own cause line. It also credits the attacker for extra damage from the hit, such as damage from the rending claws in Alpha Animals.
- **Operations.** The tooltip names the procedure and the doctor and says if the operation failed.
- **Injuries at death.** Old Wounds can identify an unmet luciferium need, a death acidifier, a subcore ripscanner (Biotech), a depleted power cell (Biotech or Odyssey) and brain damage from Void Awakening (Anomaly).
- **Corpses.** A missing part can name the animal or person that ate it, the worker who extracted the skull (Ideology) or a harbinger tree (Anomaly). The date tells you when the part was lost. A hidden eater or worker stays unnamed.
- **Cryptosleep.** If a casket is destroyed with someone inside, the resulting wounds identify the destruction and keep the date and place.
- **Fishing (Odyssey).** The tooltip can say "fishing accident (Piranha bite)". If the game's letter is missing or ambiguous, it says "fishing accident".
- **Traps and other explosives.** RimWorld blames whoever set off your trap, shell or chemfuel for the blast. Old Wounds adds what exploded, such as "Blast source: IED trap". It also names the weapon behind a burst of fire from a hellcat rifle, an incinerator (Anomaly) or a scorcher (Biotech), and behind a grenade or incendiary shell from a unique weapon's launcher (Odyssey).
- **Combat Extended.** When the battle log has no sentence, Old Wounds can name the gun and its known quality, even for an intercepted drop pod. If the gun is lost on reload, the bullet keeps its weapon type without borrowing a replacement's quality. Fragments can name the trap, grenade, ammunition or launcher. When stored ammunition explodes, the blast can still name it after a reload. A thump cannon fragment can still name the cannon if you save before it explodes. Ordinary shrapnel can lose its source on reload. Bruises under armor can name the weapon, shield strikes can record the shield's quality and EMP burns can name a unique weapon with an EMP pulser (Odyssey). Combined blasts keep shared details. If the guns differ in quality, the tooltip leaves out the quality. If the shared attacker can't be found, it leaves out the weapon. Shells arriving from another map can name the firing weapon, with no quality. If a local round or incoming shell loses its shooter on reload, Old Wounds withholds the weapon, even after another blast merges with it. Wounds from earlier shelling at a site have no date. Internal burns on a mechanoid can name burning prometheum.
- **Collapsing roofs and explosions.** A later hit can say "Made worse since: roof collapse". When the game describes a blast, Old Wounds can add what set it off, such as a lightning strike, a short circuit, a battery explosion, a meteorite impact or the scenario option that makes characters explode on death. A fire that burns someone later has its own cause.
- **Disease.** When organ decay destroys an organ, the tooltip says "organ decay" and dates the loss. If a disease is only a possible explanation, the tooltip says so, as in "probably caused by carcinoma". A shot or an operation that removed the part keeps its own cause.
- **Captive entities (Anomaly).** A cut from manual bioferrite extraction names the worker when known. A burn from an electroharvester names the device.
- **Rituals.** Blinding and scarification (Ideology) name the performer when known. Psychic injuries from chronophagy, philophagy and psychophagy (Anomaly) name the ritual.
- **Exposure.** Old Wounds can identify extreme cold, extreme heat, burning ground and vacuum. For burning ground it can also name the terrain.
- **Repeated injuries.** When RimWorld merges injuries on one body part, the tooltip keeps the first cause, counts later hits and shows the most recent one. Several pieces of the same blast hitting that wound at once count as one hit.
- **Porcupine quills (Odyssey).** Quills stay in the wound until removed, usually by surgery. The tooltip distinguishes a porcupine's attack from its defensive quills. Even starting a fire that hurts a porcupine can trigger its defense. Each additional quill on the same part counts, even when several arrive together.
- **Regrown body parts (Anomaly).** When a ghoul's or a void-touched colonist's lost arm comes back, its wound says "body part growing back". A hand lost with the arm takes the arm's cause and date. A hand lost earlier keeps its own.
- **Metalhorrors (Anomaly).** Wounds from an emergence say "a metalhorror emerged" or "a metalhorror emerged during surgical inspection", but not how the pawn was infected. The incision still names the doctor.
- **Deathless pawns (Biotech).** If the game destroys a pawn's brain when downing them, the tooltip says "brain destroyed when Joe was downed". A separate "Downed by:" line gives the cause of the downing. A direct hit that destroys the brain keeps its usual description.

A cause stays in your save for as long as the wound lasts. When the wound heals, the scar is cured or the missing part is replaced, its record goes away. Anomaly's obelisk copies a pawn's wound records along with the wounds.

### Unknown causes and dates

- **Old injuries.** Wounds the game gives a pawn while creating them read "unknown, from before Vex was first seen", with no date. This includes injuries on ancient pod occupants and corpses created with a map. The same applies to wounds restored from a Character Editor preset, including when cloning a pawn.
- **Refugees and quests.** Injuries a refugee brings to a rescue site or a crashed pod say "found wounded", with no date. A quest guest prepared before arrival can say "found wounded during a quest". When a quest downs someone already on the map, their wounds say "injured during a quest" and include the date and place.
- **Other unknown causes.** If Old Wounds sees a new wound but can't identify its cause, the tooltip says "not recorded". It can still give the damage type and shows the time, age and place when known.
- **Hidden information.** Old Wounds is careful not to spoil what RimWorld keeps hidden. For example, nothing in its tooltips hints that a pawn carries a metalhorror (Anomaly). A wound hidden when it first appeared gets no cause or date, even after you discover it. A hidden attacker is only "an unseen attacker", and an animal you couldn't see stays unnamed when its defensive quills hit someone. RimWorld's battle log sentences appear unchanged and may say more.

Some other conditions, such as psychic shock from a lance or dirt kicked into the eyes, also have a battle log sentence. Old Wounds can show that sentence and how long the condition has been on record without saving anything extra. It skips conditions the game can hide and those with no sentence, such as toxic buildup from a bite. A limb growing back in Vanilla Psycasts Expanded also gets no wound record.

## Settings

In Options > Mod options > Old Wounds, the preview updates as you change the settings. Changes apply immediately to existing wounds too. RimWorld stores these settings separately from your saves.

- **When, Age then and Where** can each be turned on or off. Use the arrows to change their order.
- **When** can show the date, the time since the injury or both in either order. Injuries less than an hour old say "just now". The local date needs a world tile for the pawn, from the game or from a mod that tells Old Wounds where its pawns are. Without one, you can still see the time since the injury unless you chose "Date only". At an outpost in Vanilla Outposts Expanded or another mod using the same outpost system, the tooltip can show the outpost's name and the local date.
- **Time since** can use two units ("1 year, 2 quadrums"), the largest unit ("1 year") or a decimal. The decimal option uses days for periods shorter than a year, such as "3.2 days", and whole hours for less than a day.
- **Between parts** sets the separator. The English default is " · ". You can enter up to 12 characters, including spaces.
- **Highlight names** uses the game's name color in Old Wounds' own text. It skips unnamed attackers such as "a warg" and numbered names such as "Polar bear 12". It also keeps or removes the game's own colors in a battle log sentence that Old Wounds shows. RimWorld controls the colors in its own cause line.
- **Highlight the time since** colors the elapsed time, including "just now". The date keeps its usual color.

## Adding and removing it

You can add Old Wounds to a game in progress. For existing wounds, it can show the game's battle log sentence. If your settings show the time since the injury, you can also see how long the game has had the wound on record, such as "On record for 1 year". Old Wounds can't recover a cause the game never saved. It skips both details for types of wounds the game can hide.

If new damage merges into an existing wound, Old Wounds records it from then on. For example, a burn might gain the line "Further damage: extreme heat" with the date of the new burn.

You can load a save without Old Wounds. **Saving again without it removes the wound records Old Wounds added.** Reinstalling the mod can't restore them to that save. RimWorld keeps its own battle log text.

### Using Who shot my leg off?

Old Wounds replaces this mod, so you don't need both. Like Who shot my leg off?, it keeps the battle log sentence after a fight leaves the log and shows how long ago the wound happened, including on wounds from before you installed it. It also covers many injuries the battle log never describes, such as those from operations, extreme cold, quests and rituals. If you'd like to keep both, they work together.

Old Wounds works alongside Tixiv's [original](https://steamcommunity.com/sharedfiles/filedetails/?id=3491552121) or its [1.7 port](https://steamcommunity.com/sharedfiles/filedetails/?id=3852896621). Subscribe to only one of those two versions. They share a package ID, so subscribing to both causes a startup error even if neither is active.

When the other mod shows a battle log sentence with the time since the injury, Old Wounds skips the duplicate text. It can still add the date, age, place and later damage. Its time settings apply only to the times it adds. The other mod may also show a sentence for a condition Old Wounds skips because it can be hidden. A notice in Mod options and the startup log tells you when either version is active.

## Translating

One English file covers wound tooltips, the settings page and its title. Translators can use the game's grammar and choose the wording and punctuation of the mod's cause line. After a language change, new operation records show the translated procedure and body part when available. Older saves and custom bills keep their original wording. [TRANSLATING.md](TRANSLATING.md) says which file to copy, what each placeholder holds, how to check the result and how to send it in.

## For mod authors

The [injury source checklist](INJURY-SOURCES.md) lists how Old Wounds handles each known source, what other mods can change, how to check the result and where information can be missing.

Another mod can read the cause Old Wounds recorded for a wound, and tell it where a pawn is when the game can't say, as at a world object that keeps its pawns in a list of its own. [MODDERS.md](MODDERS.md) describes both, with an example of each, and how to support Old Wounds without requiring it.

With developer mode on, Old Wounds logs its version, the methods it patched, the other mods it uses and any mods that help locate pawns. For a wound with no known cause, it also logs the code that added it once per source.

## Building

RimWorld 1.7 runs on the Waylith engine and .NET 10. With the .NET 10 SDK or later, RimWorld from Steam and Harmony from the Steam Workshop in their default places on macOS, from the repository root:

```bash
dotnet build Source/OldWounds -c Release
```

That writes `Old Wounds/1.7/Assemblies/OldWounds.dll`. Pass `-p:RimWorldInstallDir="/path/to/RimWorld"` or `-p:RimWorldManagedDir="/path/to/folder"` for the game elsewhere, and `-p:HarmonyAssembly="/path/to/0Harmony.dll"` for Harmony outside the Workshop folder of the game's Steam library. Only a Release build writes the mod's DLL; any other build goes to `Source/OldWounds/bin/`.

To copy the mod into RimWorld's `Mods` folder, ready to test in the game or to upload (on macOS, `RimWorld.app/Mods` in the game's folder, where RimWorld 1.7.5031 and later look for local mods):

```bash
dotnet build Source/OldWounds -c Release -p:DeployToRimWorld=true
```

Direct deployment works offline with the usual build tools. In an IDE,
select Release and set `DeployToRimWorld` to `true`. Deployment requires a
Release build. Ordinary builds and design-time checks leave `Mods` alone.

It mirrors the `Old Wounds` folder into `Mods/OldWounds` (`-p:RimWorldModFolderName=Name` for another name), deleting anything else there, and stops before it copies or deletes anything unless that folder is missing, empty or a copy of this mod. Use `-p:RimWorldModsDir="/path/to/Mods"` to choose another location. The target refuses links, Git checkouts, overlapping folders and builds that write the DLL elsewhere. After the first upload, it copies `About/PublishedFileId.txt` back, to be committed.

`About/Manifest.xml` tells mod managers, such as Fluffy's Mod Manager, the mod's version and where to check for a newer one; the game itself doesn't read it. For a new version, change its `version` together with `modVersion` in `About/About.xml` and `<Version>` in `Source/OldWounds/OldWounds.csproj`.

`About/Preview.png` is the image the game's mod list and the Steam Workshop show. It is made from a scene in the game, as [Tests/InGame/README.md](Tests/InGame/README.md#the-workshop-preview) explains.

## Shared development tools

[`rimworld-common`](https://github.com/githubcreaker/rimworld-common) supplies
shared checks and a game test runner. Players can use the mod without these
tools. With Git and Python 3.14 or newer, run these commands from the mod's
repository root without starting RimWorld.

```bash
python3 -I Tests/run.py validate
python3 -I Tests/run.py xml
```

[GitHub Actions](.github/workflows/xml.yml) runs the
[shared workflow](https://github.com/githubcreaker/rimworld-common#check-mods-on-github)
at the pinned `rimworld-common` commit. It checks the pin, XML, game profile
and scenario tests on Python 3.14 and the latest stable Python 3 release
(`3.x`). If `python3 --version` shows an older version, use `python3.14`
in the commands above.

The `Build the C# code` job compiles the mod and its in-game tests without
RimWorld installed. A compiler warning in the mod's code fails the job.
Release builds still use the installed game.

Direct builds of the mod use [ModBuild.targets](Tests/ModBuild.targets) from this
checkout. They work without a separate copy of `rimworld-common`.
[Directory.Build.targets](Directory.Build.targets) gives CodeQL the RimWorld
and Harmony types from NuGet when the game is absent. Builds with the game
installed use the local DLLs. [Update the package versions in the shared
project](https://github.com/githubcreaker/rimworld-common#when-rimworld-or-harmony-updates).

The separate `Repository checks` job runs once on Python 3.14. It checks
Python with `ruff check`, `ruff format --check` and `ty check`, Markdown with
`rumdl`, shell scripts with `ShellCheck` and workflows with `actionlint`.
It also parses XML, MSBuild and TOML files and runs the Vale checks.
Vale's review of Python comments and docstrings is informational.

The first run gets the commit in `Tests/Release/common.sha256`
from a neighboring `rimworld-common` checkout or GitHub. The launcher checks
the revision and checksums and shares the cached copy across mods. Later
runs can use it offline. To try local framework edits, use
`python3 -I Tests/run.py --dev validate` with `../rimworld-common` checked out.
Release checks still follow the selected mod revision's pin.

To use newer shared tools, [update the pin](https://github.com/githubcreaker/rimworld-common#manage-common-revisions)
with `pins update`. It also sets the workflow commit and refreshes
`Tests/ModBuild.targets`, `Directory.Build.targets`, `Tests/Directory.Build.props`
and `Tests/Deploy/RimWorld.targets`. Edit these files in `rimworld-common`.
Commit the refreshed copies with the pin and workflow.

### Development workflow

Keep the published version while fixes accumulate. With the first change
players need to know about, start a single `## Unreleased` section above
the numbered entries in [CHANGELOG.md](CHANGELOG.md).

Run the development check from the repository root to include local edits.

```bash
python3 -I Tests/run.py release check --development --worktree
```

Rebuild the DLL after code changes and run the relevant [tests](#tests).
When ready to publish, follow the [release guide](Tests/Release/README.md#development-and-release-checks)
to check the version and prepare the download.

## Tests

Old Wounds keeps its C# harness, save loader, coverage lists, screenshot
and benchmark tools in [Tests/InGame](Tests/InGame/README.md). The shared
runner reads [runner.toml](Tests/InGame/runner.toml) and this mod's
[release settings](Tests/Release/release.toml).

Run the repository tests and preview the game launches without starting RimWorld.

```bash
python3 -I -m unittest discover -s Tests/Runner
python3 -I Tests/run.py game --plan
```

Compile the C# examples in [MODDERS.md](MODDERS.md) against the mod's DLL.
This needs the .NET SDK, the game and a `rimworld-common` checkout beside this
one. After a code change, build the mod first. GitHub also runs this check,
without the game.

```bash
dotnet build Tests/Examples
```

The examples and in-game tests import build settings from the shared
checkout. For a checkout elsewhere, add
`-p:RimWorldCommonTests=/path/to/rimworld-common/Tests` to a direct build.
The game runner supplies this path automatically.

On macOS with the game and build tools installed, check the Workshop versions,
rehearse the release groups with a stand-in for RimWorld and test both
`python3 -I Tests/run.py deploy` and the build's `DeployToRimWorld` option
on temporary copies.

```bash
python3 -I Tests/run.py workshop status
python3 -I Tests/run.py test-runner --all
python3 -I Tests/run.py test-deploy
```

Close RimWorld for the real in-game tests. This runs all six scenarios
with no expansions, with all five and with each alone.

```bash
python3 -I Tests/run.py game
```

For a release, run `python3 -I Tests/run.py release check --worktree`
before committing. [Release qualification](Tests/Release/README.md) builds the DLL again,
compares it with the committed one and runs all 15 groups on the extracted
download. The [in-game guide](Tests/InGame/README.md) also covers optional
Workshop combinations, screenshots and the benchmark.

## Checking the docs

[rumdl](https://github.com/rvben/rumdl) checks the Markdown's formatting. [Vale](https://vale.sh) checks the spelling and wording of the Markdown docs, the mod's name and description in `About/About.xml`, the English strings in `Languages` and the comments in the C# code. Install both (`brew install rumdl vale` on macOS), then run these from the repository root:

```bash
rumdl check .
python3 -I Tests/run.py vale
python3 -I Tests/run.py test-vale
```

rumdl's settings in `.rumdl.toml` keep its default rules except line length, as most docs here keep each paragraph and list item on one line. `rumdl fmt` fixes what it can.

The first Vale command runs the required checks with this mod's settings. The second runs the shared regression tests against those settings. Use `python3 -I Tests/run.py vale --only python` for an informational review of Python comments and docstrings. The first run can fetch the pinned revision of `rimworld-common`. The old `python3 .vale/lint.py` command still runs the required checks.

With no file names, `vale` through the launcher checks tracked files and new files that Git includes. To check specific files, give their paths relative to the folder you run it from. It prints one line per alert, `file:line:column: level: rule: message`, and exits 1 if any alert is an error. Vale reads only prose, so the script also scans every text file in the repository, or each file named, for curly quotes, and reports them as errors, including those in code, strings, scripts and XML comments. The rules are for English, so language files in other languages, such as `Languages/German`, are never checked, even when named. It needs Python 3.14 or newer and no extra packages. The script reads the C# comments itself, because Vale on its own skips the rest of a line after a `<see/>` or `<paramref/>` tag and all of `<param>` and `<returns>`. On Markdown and XML files, plain `vale` (`vale README.md`) works the same. For XML, Vale runs `xsltproc`, which macOS includes.

Vale's settings are in `.vale.ini`, as in [`rimworld-same-room-lovin`](https://github.com/githubcreaker/rimworld-same-room-lovin) and [`rimworld-more-or-less-rebuff`](https://github.com/githubcreaker/rimworld-more-or-less-rebuff). They use Vale's built-in rules and three of this repository's own, in `.vale/styles/OldWounds`. Curly quotes and British spellings are errors. The third rule warns when lovin' is missing its apostrophe. Vale's own spelling check accepts British forms too, so `AmericanSpelling.yml` lists the common ones (`colour`, `grey`, `-ise` and so on). Vale doesn't read string literals in the code, such as the test harness's check names, so check those by eye. The rules need no `vale sync`. The release check treats warnings as failures too. Add words Vale doesn't know to `.vale/styles/config/vocabularies/OldWounds/accept.txt`, one per line. Vale then also holds the text to the case written there, so `GitHub` in that list flags `github` in the docs; write a word that can start a sentence as `[Hh]ediffs?`. Mark code names as code instead, with backticks in Markdown and `//` comments and `<c>` in `///` doc comments.

## Credits

Tixiv's [Who shot my leg off?](https://steamcommunity.com/sharedfiles/filedetails/?id=3491552121) inspired Old Wounds. Both mods can keep a battle log sentence visible after a fight leaves the log and show how long ago the game added the wound.

Old Wounds was written from scratch and contains none of that mod's code. It saves its own record of each wound as it happens. [DESIGN.md](DESIGN.md#7-relation-to-who-shot-my-leg-off) compares the two mods and explains how Old Wounds records a cause.

Uses [Harmony](https://github.com/pardeike/Harmony) by Andreas Pardeike.
