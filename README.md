# Old Wounds

A RimWorld 1.7 mod that shows how each wound, scar and missing body part came about, in its tooltip on the health tab: who or what caused it, with which weapon, when, where and at what age.

The game forgets most of this. It names an injury's cause only while the fight is still in the battle log, which drops old fights, and operations, frostbite and heat burns get no cause at all. Old Wounds records the cause as the injury happens and keeps it with the injury in the save. [DESIGN.md](DESIGN.md) explains why the game has these gaps and how the mod closes them.

Requires [Harmony](https://steamcommunity.com/sharedfiles/filedetails/?id=2009463077).

Inspired by Tixiv's [Who shot my leg off?](https://steamcommunity.com/sharedfiles/filedetails/?id=3491552121), and written from scratch: see [Credits](#credits).

## What it shows

Under the game's own text in a wound's tooltip, in the game's gray for a cause:

```text
Cause: Vex (pirate gunner, Red Fang Band), with assault rifle (good)
12th of Septober, 5502 (1 year, 2 quadrums ago) · age 34 · at New Hope
```

That cause line is the mod's own record. Most combat wounds also get a sentence from the game: shots, melee hits, beams, fire, traps and explosions each write one to the battle log. While the log has the fight, the game shows that sentence as its own cause line, and the mod adds the date, age and place under it. Once the log has dropped the fight, the mod shows the game's sentence as the cause. The mod's own cause line is for wounds the game wrote no sentence for, and for each later injury merged into a wound.

- **Combat:** the attacker, what it was and its faction then, and the weapon with its quality where it's known, or what an animal or an unarmed attacker hit with. An injury's own label already names its weapon, as "Gunshot (assault rifle)", so its cause line doesn't repeat it, unless a later injury merged into it hit with something else. Extra damage that a hit does of its own, as Alpha Animals' rending claws do to insects and mechanoids, is the attacker's too.
- **Operations:** the operation, the doctor, and whether it failed.
- **Exposure:** extreme cold, extreme heat, burning ground (and which), or vacuum.
- **Burns and other wounds that merge:** the first cause, and how many times later injuries made the wound worse, with the latest.
- **A metalhorror's emergence** (Anomaly): "a metalhorror emerged", or "a metalhorror emerged during surgical inspection" when an inspection made it emerge. The inspection's own incision is still the operation's, and nothing tells of the infection.
- **A porcupine's quills** (Odyssey): a quill is a wound too, as it doesn't heal on its own and usually takes surgery to remove. One from a bite or scratch is the porcupine's. One a porcupine's defense leaves in whoever damaged it, even with a fire they started, reads "injured by a porcupine's defensive quills", or "an unseen animal's" if the player couldn't see it. More quills on the same part are counted: "Another quill since", "2 more quills since".
- **A brain destroyed as its owner was downed:** a raider who can't die otherwise, as a deathless one, loses the brain when the game rolls their death. The cause reads "brain destroyed when Joe was downed", then "Downed by:" and whoever downed them.
- **Wounds a pawn arrived with:** "unknown, from before Vex was first seen", with no date.
- **Anything else:** "not recorded", still with the date and place. In dev mode, the log names the code that added the wound, once for each place.

A cause lasts as long as its wound. When a wound heals, a scar is cured or a lost part is replaced, its cause goes with it. A pawn duplicated by Anomaly's obelisk keeps each wound's cause and date on the copy too. A pawn that Character Editor clones, or loads from a preset saved in another game, keeps none, as the preset holds no record of them: its wounds read as ones it arrived with. Hidden things stay hidden: a condition the game hides gets no cause, and in the mod's own cause line an attacker the player couldn't see when it struck is "an unseen attacker", with nothing more about it. The game's own battle log sentence is shown as the game wrote it, as the battle log shows it, and may say more.

Wounds from before the mod was added show what the game still keeps: the battle log's sentence, where the wound has one, and how long the game has had the wound ("On record for 1 year"). A later injury merged into one of them, as burns on one part merge, is recorded under that, with its date: "Further damage: extreme heat", or "Further damage recorded 3 times, the last: extreme heat". For a wound of a kind that can be hidden, as one another mod adds hidden, Old Wounds shows neither the sentence nor how long the game has had it, as it may have been hidden then; damage merged into it since still shows. While the battle log still has the fight, the game's own cause line shows the sentence, as for any wound.

Some conditions that aren't wounds get a battle log sentence from the game too: a psychic shock from a psychic shock lance, and sand, dirt, mud, gravel or water kicked into the eyes in a melee fight. They get the same as a wound from before the mod: the game's sentence, still shown once the fight leaves the battle log, and how long the pawn has had them. Old Wounds records nothing for them, so they add nothing to the save. A condition the game gives no sentence gets nothing, such as toxic buildup from a venomous bite. Nor does a part growing back, as with regrow limbs in Vanilla Psycasts Expanded: no one dealt it, and the game doesn't count it as bad, so it isn't a wound. Nor does a condition of a kind that can be hidden, as another mod's hidden infection: it may have been hidden when the sentence was written. The game's own cause line still shows it while the battle log has the fight.

## Settings

In Options > Mod options > Old Wounds, choose how the line under the cause reads, and what the cause highlights:

- **Which parts it shows, and in what order:** when, the pawn's age then, and where. Each has a switch, and arrows move it up or down.
- **How it gives the time:** the date with the time since, as above; the time since with the date in brackets; the date only; or the time since only. A wound less than an hour old was hurt "just now". A wound a pawn gets while the game puts it on no tile of the planet has no date, as the date depends on where on the planet it happened: the time since still shows, but the date only gives no time. A pawn at an outpost of Vanilla Outposts Expanded, or of another mod built on Vanilla Expanded Framework, is at the outpost: a wound there has its name and date.
- **How precisely it gives the time since:** two units, as "1 year, 2 quadrums"; the largest only, as "1 year"; or a decimal, as "1.6 years", as the game writes times elsewhere. The decimal has no quadrums: under a year it counts days, as "30 days" or "3.2 days".
- **What goes between the parts:** " · " in English, or anything you type, up to 12 characters.
- **Highlight names:** the names in a cause, such as the attacker's or the doctor's, in the game's color for names, as in its own cause line. An attacker or doctor without a name, such as "a warg", or with only the number the game gives a colony's animals and mechs, such as "Polar bear 12", isn't highlighted. The game's own cause line, shown while the battle log has the fight, keeps the game's colors either way.
- **Highlight the time since:** how long ago, "just now" included, in the game's color for times. The date isn't highlighted, as the game doesn't highlight dates.

A preview shows the line on example wounds as you change it, under an example cause. The settings change only how the tooltip reads: each wound keeps its date and times as numbers and its names as plain text, so a change applies at once to every wound, including those recorded before it. They're kept in RimWorld's own settings folder, not in saves. The line of a wound from before the mod was added says how long the game has had it, if the settings show the time since.

## Adding and removing it

It's safe to add to a game in progress: wounds from then on get their causes. It's safe to remove too: the game ignores the causes in a save without the mod, with no error, and its next save drops them. The in-game tests check both.

It works alongside Tixiv's [Who shot my leg off?](https://steamcommunity.com/sharedfiles/filedetails/?id=3491552121) and its [1.7 port](https://steamcommunity.com/sharedfiles/filedetails/?id=3852896621), which show the game's cause line on every wound the battle log wrote a cause for, with how long ago. On those wounds Old Wounds leaves out its own cause and time since, so its settings for the time since don't change them, and adds when and where. That mod also shows the game's sentence on conditions Old Wounds leaves blank because they can be hidden from the player. With either loaded, Old Wounds' settings page says so in a red box at the top, and the log says so as the game starts. Subscribe to only one of the two: they share a package ID, so with both subscribed the game logs an error as it starts, even with neither active, and lists only one of them.

## Translating

One English file covers wound tooltips, the settings page and its title. Translators can use the game's grammar and choose the wording and punctuation of the mod's cause line. After a language change, new operation records show the translated procedure and body part when available. Older saves and custom bills keep their original wording. [TRANSLATING.md](TRANSLATING.md) says which file to copy, what each placeholder holds, how to check the result and how to send it in.

## For mod authors

Another mod can read the cause Old Wounds recorded for a wound, and tell it where a pawn is when the game can't say, as at a world object that keeps its pawns in a list of its own. [MODDERS.md](MODDERS.md) describes both, with an example of each, and how to support Old Wounds without requiring it.

With developer mode on, Old Wounds puts a summary in the log as the game finishes starting: its version, the methods it patched, the other mods it uses, and the mods whose finders of a pawn's place are registered.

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

It mirrors the `Old Wounds` folder into `Mods/OldWounds` (`-p:RimWorldModFolderName=Name` for another name), deleting anything else there, and stops before it copies or deletes anything unless that folder is missing, empty or a copy of this mod. After the first upload, it copies `About/PublishedFileId.txt` back, to be committed.

`About/Manifest.xml` tells mod managers, such as Fluffy's Mod Manager, the mod's version and where to check for a newer one; the game itself doesn't read it. For a new version, change its `version` together with `modVersion` in `About/About.xml`.

`About/Preview.png` is the image the game's mod list and the Steam Workshop show. It is made from a scene in the game, as [Tests/InGame/README.md](Tests/InGame/README.md#the-workshop-preview) explains.

## Shared development tools

[`rimworld-common`](https://github.com/githubcreaker/rimworld-common) supplies
shared checks and a game test runner. Players can use the mod without these
tools. With Git and Python 3.11 or newer, run these commands from the mod's
repository root without starting RimWorld.

```bash
python3 -I Tests/run.py validate
python3 -I Tests/run.py xml
```

The first run gets the commit in `Tests/Release/common.sha256`
from a neighboring `rimworld-common` checkout or GitHub. The launcher checks
the revision and checksums and shares the cached copy across mods. Later
runs can use it offline. To try local framework edits, use
`python3 -I Tests/run.py --dev validate` with `../rimworld-common` checked out.
Release checks still follow the selected mod revision's pin.

### Development workflow

Before the first release, add player-facing changes to the existing
`## 0.1.0` entry in [CHANGELOG.md](CHANGELOG.md). After that release,
keep the published version while fixes accumulate. Start a single
`## Unreleased` section above the numbered entries with the first change
players need to know about.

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

On macOS with the game and build tools installed, check the Workshop versions,
rehearse the release groups with a stand-in for RimWorld and test the shared
deployment targets on temporary copies. The mod's own deployment target stays
in its project file.

```bash
python3 -I Tests/run.py workshop status
python3 -I Tests/run.py test-runner --all
python3 -I Tests/run.py test-deploy
```

Close RimWorld for the real in-game tests. This runs all five scenarios
with no expansions, with all five and with each alone.

```bash
python3 -I Tests/run.py game
```

For a release, run `python3 -I Tests/run.py release check --worktree`
before committing. [Release qualification](Tests/Release/README.md) builds the DLL again,
compares it with the committed one and runs all 13 groups on the extracted
download. The [in-game guide](Tests/InGame/README.md) also covers optional
Workshop combinations, screenshots and the benchmark.

## Checking the docs

[rumdl](https://github.com/rvben/rumdl) checks the Markdown's formatting. [Vale](https://vale.sh) checks the spelling and wording of the Markdown docs, the mod's name and description in `About/About.xml`, the English strings in `Languages` and the comments in the C# code. Install both (`brew install rumdl vale` on macOS), then run these from the repository root:

```bash
rumdl check .
python3 .vale/lint.py
```

rumdl's settings in `.rumdl.toml` keep its default rules except line length, as each paragraph and list item is kept on one line. `rumdl fmt` fixes what it can.

With no arguments, `.vale/lint.py` checks every Markdown, XML and C# file in the repository, new ones not yet added to git included, except what git ignores; name files to check only those. It prints one line per alert, `file:line:column: level: rule: message`, and exits 1 if any alert is an error. Vale reads only prose, so the script also scans every text file in the repository, or each file named, for curly quotes, and reports them as errors, including those in code, strings, scripts and XML comments. The rules are for English, so language files in other languages, such as `Languages/German`, are never checked, even when named. It needs Python 3 and no packages. The script reads the C# comments itself, because Vale on its own skips the rest of a line after a `<see/>` or `<paramref/>` tag and all of `<param>` and `<returns>`. On Markdown and XML files, plain `vale` (`vale README.md`) works the same. For XML, Vale runs `xsltproc`, which macOS includes.

Vale's settings are in `.vale.ini`, as in [`rimworld-same-room-lovin`](https://github.com/githubcreaker/rimworld-same-room-lovin) and [`rimworld-more-or-less-rebuff`](https://github.com/githubcreaker/rimworld-more-or-less-rebuff). They use Vale's built-in rules and two of this repository's own, in `.vale/styles/OldWounds`, which keep quotes straight and spelling American, as in RimWorld and its API. Both report errors. Vale's own spelling check accepts British forms too, so `AmericanSpelling.yml` lists the common ones (`colour`, `grey`, `-ise` and so on). Vale doesn't read string literals in the code, such as the test harness's check names, so check those by eye. Nothing is downloaded, so don't run `vale sync`. Add words Vale doesn't know to `.vale/styles/config/vocabularies/OldWounds/accept.txt`, one per line. Vale then also holds the text to the case written there, so `GitHub` in that list flags `github` in the docs; write a word that can start a sentence as `[Hh]ediffs?`. Mark code names as code instead, with backticks in Markdown and `//` comments and `<c>` in `///` doc comments.

## Credits

Old Wounds was inspired by Tixiv's [Who shot my leg off?](https://steamcommunity.com/sharedfiles/filedetails/?id=3491552121). As its Workshop description explains, the game already saves each wound's battle log sentence and when the game added the wound, but stops showing the sentence once the fight leaves the battle log; that mod keeps the game's "Cause:" line showing, and says how long ago the game added the wound. It gives that time only with the game's sentence, on a row of the health tab that holds a single wound, and where the game recorded when it added the wound.

Old Wounds is a separate mod, written from scratch, and contains none of that mod's code.

The two mods do exactly two things the same way, because any mod that shows a wound's cause and age has to: they read the battle log's sentence that the game stores on each wound (`combatLogText`) and the time at which the game added the wound (`tickAdded`). Everything else is Old Wounds' own: recording each cause as the wound happens, keeping it in the save, and the tooltip. Both keep the game's sentence showing on conditions that aren't wounds, though Old Wounds leaves out a condition of a kind that can be hidden, which that mod still shows. Old Wounds records a cause of its own only for wounds. [DESIGN.md](DESIGN.md#7-relation-to-who-shot-my-leg-off) compares the two.

Uses [Harmony](https://github.com/pardeike/Harmony) by Andreas Pardeike.
