# Releasing a RimWorld mod

`release.py` builds one release candidate of a RimWorld mod from a named commit. It runs the mod's in-game tests on the files of that candidate's download, so the files players get are the ones that were tested. Nothing here tags, pushes, uploads or changes your mods: publishing stays a step done by hand, at the end. It needs Python 3.11 or later and nothing to install.

Nothing in it is specific to one mod. What it needs to know of the mod is in `release.toml`, beside it: the mod's folder and package ID, the files it ships, how to build it and how to test it. It was written for Old Wounds, whose own settings and steps are in [README.md](README.md); this page describes the tool, for any mod.

The files that go together, in one folder:

| File | What it is |
| --- | --- |
| `release.py` | The tool. |
| `test_release.py` | Its tests, on a made-up mod. |
| `xmlcheck.py` | The XML check, its first stage, which also runs alone: see [XML.md](XML.md). |
| `test_xmlcheck.py` | The XML check's tests. |
| `workshop.py` | Keeps the Steam Workshop mods the tests load in step: the groups of tests, the Steam subscriptions they come from and the versions last tested. See [workshop.py](#workshoppy). |
| `test_workshop.py` | Its tests, with neither Steam nor the game. |
| `RELEASE.md`, `XML.md` | These pages. |
| `release.toml` | The mod's own settings. |

## Commands

From the repository root, with the folder as `Tools/Release`:

```bash
python3 Tools/Release/release.py check
python3 Tools/Release/release.py qualify --out ~/Releases/MyMod-1.0.0
python3 Tools/Release/release.py verify --report ~/Releases/MyMod-1.0.0/release-report.json
```

Each exits 2 when it can't do its work at all, as with settings it can't read, a `--out` folder it can't use, or a report, inventory or ZIP that isn't there.

To add a mod from the Steam Workshop to the in-game tests, or take one out, with `workshop.py`, where `ITEM` is its Workshop item ID:

```bash
python3 Tools/Release/workshop.py add ITEM --group new-group --config core
python3 Tools/Release/workshop.py status
python3 Tools/Release/workshop.py remove ITEM
```

Its own tests, and the XML check's, run in a few seconds, without the game:

```bash
python3 -m unittest discover -s Tools/Release
```

## check

`check` reads HEAD, or the commit `--commit` names, in a clone made for it, so edits not yet committed play no part: the settings in `release.toml` are also that commit's. So must the tool be: if the `release.py` or `xmlcheck.py` that runs differs from the commit's, the check fails, as the commit would be checked by another tool than its own. Commit them first. `--worktree` reads the files as they are instead, committed or not, which is handy while preparing a release: every file git lists or would add, leaving out a folder that is a repository of its own, which a commit couldn't hold. It takes a second or two and checks, in this order:

- **The XML**, with `xmlcheck.py`: every XML file well-formed, and each mod's files as the game expects them, as [XML.md](XML.md) describes. That includes the version, which must be the same in About.xml's `<modVersion>`, Manifest.xml's `<version>` and, for a mod with code, the project's `<Version>`.
- **The metadata.** About.xml's package ID is the settings', and so is Manifest.xml's identifier if the settings give one. The version is three numbers, as `1.2.3`. What the game reads from About.xml about the game and other mods (supported versions, dependencies, load order, incompatibilities) is what the settings list as reviewed, for every supported version. The game reads a `<...ByVersion>` element's entry for the version it runs in place of the plain list, even an empty entry, which drops the plain list for that version, so each version is compared as the game reads it. A change fails the check until someone reviews it and updates the settings. So does an attribute that makes what the game reads depend on more than the version, which the settings can't review: an entry marked `MayRequire` or `MayRequireAnyOf`, which the game reads only while other mods are active, or a list marked `IsNull`. The one allowed is `IsNull` on a `<...ByVersion>` element's entry for a version, which leaves the game the plain list. For a mod with code, the version is also the one MSBuild gives the Release build. MSBuild must give no other version that would end up in the DLL, `AssemblyVersion`, `FileVersion` or `InformationalVersion`, whether the project, a `Directory.Build.props` or anything else it imports sets it, and must not turn off `GenerateAssemblyInfo` or the attributes it writes. Every supported version needs a DLL in the `Assemblies` folder of a folder the game always loads for it, by the game's rules for load folders, which [XML.md](XML.md) describes: a folder loaded only with another mod active doesn't count.
- **The changelog**: one `## X.Y.Z` section per version, newest first, none twice. The first section is this version, and it isn't empty.
- **The tag**, if the release's tag exists yet: an annotated one, as `git tag -a` makes, pointing at this commit.
- **The files.** The mod's folder holds exactly the files the settings list, as plain files that aren't executable or links. The files read by name, `About/About.xml`, `About/Manifest.xml`, `About/Preview.png`, `About/ModIcon.png`, `About/PublishedFileId.txt` and `LoadFolders.xml`, have that case exactly, and no two paths are the same but for case, as macOS and Windows read them as one file. The checkout holds each file as git stores it: the checks read the checkout and the download is made from what git stores, so a Git filter, such as the one Git LFS installs, an `eol`, `text` or `ident` attribute, or `core.autocrlf`, which would make the two differ, fails the check. A copy the settings name, such as a `LICENSE.txt` of the repository's `LICENSE`, is the same as its original. `About/PublishedFileId.txt`, which the game writes when the mod is first uploaded to the Steam Workshop, is there only if the settings give the Workshop item a release updates, and then names that item; it stays out of the download. A Workshop ID is a number from 1 to 18446744073709551615, the largest the game reads: it takes any other for no item, and the upload would make a new one.
- **The translations**, if the settings give a key prefix: every key with that prefix the code names has an English text, and each folder `code` names holds C# code.
- **The docs**, with each lint command the settings give.

It prints each problem and exits 1 if there are any.

## qualify

`qualify` makes and tests a candidate in a new folder outside the repository, given with `--out`. It works on a clone of the commit there. With `--worktree` it uses a snapshot of the working tree instead, which can be tested but never published. In stages, each only if those before it passed:

1. **Checks:** those of `check`.
2. **Build**, for a mod with code: it deletes the committed DLL and runs the settings' build command. The new DLL must match the committed one byte for byte. The .NET SDK builds deterministically by default, so the same source, built against the same DLLs, gives the same bytes: a difference means the committed DLL wasn't built from this source, or was built against other DLLs. The build must change no other file. Its output is in `build.txt`.
3. **Download:** `<package>-<version>.zip`, with its checksum in `<package>-<version>.zip.sha256`, and `inventory.txt`, which lists each file's SHA-256, size and path. The ZIP holds one folder, named as the settings' `package`, with the mod's files, stored uncompressed, in sorted order and with fixed dates, so the same files always make the same ZIP. It is then checked as a stranger's download would be: no links, absolute paths, `..`, backslashes, folders of its own, duplicates, or names that differ only in case or Unicode form, and its files must be exactly those inventoried. It is extracted to `extracted/<package>`.
4. **Tests**, for a mod with in-game tests: the settings' test runner runs on that extracted folder, once per group of tests the settings list, as [The test runner](#the-test-runner) describes. A group with other mods takes them from the Steam Workshop folder, or from `--workshop DIR`, and you must be subscribed to them. Each group's work folder is `tests/<group>`, with `run.txt` its output. A runner that exits 2 stops the tests: the groups after it aren't run, as they would fail the same way. Every configuration of a group must run each scenario once, and each must pass. A launch that passed must have counted at least one check, given no problems, and loaded what it should: the configuration's expansions and no others, the group's mods, and the mod itself, except in a scenario `without_mod` names, which must not load it. Beyond those, it may load only the mod's dependencies and the mods the runner adds itself, `runner_mods`. A skipped check must be one the settings expect to skip there. Any error the engine logged before the mod's code started fails the group too. The run fails if the game, Harmony, the tools or a group's mods change while it runs, as when Steam updates one.

`--only GROUP` runs only that group, and `--no-game` stops before the tests, but neither run can be published. `RIMWORLD_DIR` and `HARMONY_DIR` give other places for the game and for Harmony; by default they are Steam's on macOS. They, `--workshop` and `--out` can be relative to the folder `release.py` runs in. `--out` must be a new or empty folder, outside the repository.

`release-report.json` records the commit, the version and tag, the Workshop item, the game, Steam build, Harmony and tools, the SHA-256 of the `release.py` and `xmlcheck.py` that ran, each file's hash, and each group's results. It ends with `eligible`, and `not_eligible_because` when it isn't. The command exits 0 only if the candidate is eligible, and then says how to publish it on the Steam Workshop, as a new item or as an update of the settings' one, and lists what is left to check by hand, from the settings. A mod without in-game tests can be eligible too, and is then also asked to load the download in the game by hand. The report names folders on your computer, so it stays private: don't publish it.

## verify

`verify` checks a qualified candidate again before it is published, without building or testing: the report says it is eligible, the tag exists, is annotated and points at the report's commit, the tool that qualified it is that commit's, and the ZIP, its checksum and the inventory are those in the report. The ZIP must still pass its checks, and the commit's files, read with its settings, must be those in the inventory, as must the files of `extracted/<package>`, the folder you publish.

`--staging DIR` checks the folder you are about to upload too, such as `RimWorld.app/Mods/<package>` in the game's folder: it must hold exactly the inventoried files, and, for an update, the `About/PublishedFileId.txt` that names the settings' Workshop item, or, for a first publication, none. Without it, `verify` asks you to run it again with the folder once it is in place.

## The settings

`release.toml` is read from the commit checked, at the same path as `release.py`. A setting the tool doesn't know, or one of the wrong type, stops it with the setting's name, so a typing slip can't pass unnoticed. Only `[mod]` is required. Without `[build]` the mod has no code to build. Without `[tests]` it has no in-game tests, and without `[translations]` no keys to look for in code.

```toml
[mod]
folder = "My Mod"                       # the mod's folder, from the repository's root
package = "MyMod"                       # the ZIP's top folder, and the start of its name
package_id = "someone.MyMod"            # About.xml's <packageId>
manifest_identifier = "MyMod"           # optional: Manifest.xml's <identifier>
workshop_id = "1234567890"              # optional: the Workshop item a release updates; none for the first
files = [                               # every file the mod ships, from its folder
    "1.5/Assemblies/MyMod.dll",
    "1.6/Assemblies/MyMod.dll",
    "About/About.xml",
    "About/Manifest.xml",
    "About/Preview.png",
    "LICENSE.txt",
]

[mod.copies]                            # optional: files that must be the same as one in the repository
"LICENSE.txt" = "LICENSE"

[mod.declarations]                      # what the game reads, for every supported version, as reviewed
supportedVersions = ["1.5", "1.6"]
modDependencies = ["brrainz.harmony"]   # by package ID
loadAfter = ["brrainz.harmony"]

[mod.declarations."1.5"]                # what the game reads for one version, where it differs
loadAfter = ["brrainz.harmony", "some.mod"]

[release]                               # optional, as are each of its settings
changelog = "CHANGELOG.md"              # the default
tag = "v{version}"                      # the default
manual_checks = ["The preview image reads well in the mod list."]
lint = [["rumdl", "check", "."]]        # commands run from the repository's root

[build]
project = "Source/MyMod/MyMod.csproj"
dll = "1.6/Assemblies/MyMod.dll"        # from the mod's folder: one of the files above
command = ["dotnet", "build", "Source/MyMod", "-c", "Release", "-p:GameDir={rimworld}"]

[translations]
key_prefix = "MyMod."                   # keys the code names with this start must have English text
code = ["Source"]                       # the folders of C# code to search

[tests]
runner = ["bash", "Tests/run.sh"]
scenarios = ["main", "load", "remove"]  # the launches each configuration runs
without_mod = ["remove"]                # optional: the scenarios that run without the mod itself
runner_mods = ["someone.mymodtests"]    # optional: the mods the runner loads itself, by package ID
base_mods = [                           # optional: the Workshop items every launch loads besides a group's
    { workshop_id = "2009463077", package_id = "brrainz.harmony", name = "Harmony" },
]
tested_mods = "Tests/tested-mods.tsv"   # optional: the versions last tested, which workshop.py keeps

[tests.configs]                         # each configuration, with the expansions it loads
core = []
all = ["Royalty", "Ideology", "Biotech", "Anomaly", "Odyssey"]

[tests.skips]                           # a skipped check, and where it is expected to skip
"the Biotech checks" = { expansion = "Biotech" }
"the Character Editor checks" = { mods = ["void.charactereditor"] }

[[tests.groups]]
name = "baseline"
configs = ["core", "all"]

[[tests.groups]]
name = "character-editor"
configs = ["core"]
mods = [{ workshop_id = "1874644848", package_id = "void.charactereditor", name = "Character Editor" }]
```

In more detail:

- **Names and paths.** `package`, the groups' names, the configurations and the scenarios are names `release.py` makes folders and files of, or passes on: letters, digits, `.`, `-` and `_`, starting with a letter or digit. The other paths are from the repository's root, or from the mod's folder for `files` and `dll`, and none can be absolute or hold `..`. A file the settings name that a link leads out of the repository is taken as missing.
- **`dll`** is the one DLL the build makes and `qualify` compares. A DLL for another version, built against that version's game, as `1.5/Assemblies/MyMod.dll` above, is checked only as a file the mod ships.
- **`workshop_id`** says which Steam Workshop item a release updates. Leave it out for the first publication, which makes a new item. Afterward, commit the `About/PublishedFileId.txt` the game writes, and give its ID here, so that each later release is checked to update that item and no other.
- **`declarations`** can name any of `supportedVersions`, `modDependencies`, `loadAfter`, `loadBefore`, `incompatibleWith`, `forceLoadAfter` and `forceLoadBefore`, each as the game reads it for every supported version. A table for one version, as `[mod.declarations."1.5"]`, gives what the game reads differently there, from a `<...ByVersion>` element: any of `modDependencies`, `loadAfter`, `loadBefore` and `incompatibleWith`. A dependency is given by its package ID, followed by any `<alternativePackageIds>` the game takes in its place, each after `or`, as `"brrainz.harmony or other.harmony"`.
- **`manual_checks`** are printed when a candidate qualifies, for whoever publishes it, and kept in the report.
- **`lint`** commands each fail the check on an exit status other than 0, or on a line of output that names a place in a file, as `path:3:7:`, since some linters exit 0 on a warning.
- **Commands** can hold `{python}`, the Python running `release.py`. The build command can also hold `{rimworld}`, the game's folder, `{managed}`, the folder of the game's own DLLs, and `{harmony}`, Harmony's folder. Nothing else in braces is changed.
- **A skip** is expected where the configuration lacks its `expansion`, or where the launch loads none of its `mods`, by package ID: none of the group's mods, of the other mods the launch loaded, or, in a launch with the mod, of `base_mods`. The expansion must be one a configuration in `tests.configs` loads, and `mods` must name at least one. A check the runner skips that isn't listed fails the group, as does a listed one skipped where it should run.
- **`runner_mods`** are the mods the runner adds to every launch itself, such as a mod that runs the tests in the game, by package ID. A launch that loads any other mod than the configuration's expansions, the group's mods, `base_mods`, the mod, its dependencies and these fails the group.
- **`base_mods`** are the Steam Workshop items the runner loads in every launch with the mod, besides a group's mods, as Harmony, each once; a scenario in `without_mod` can leave them out. A launch with the mod that doesn't load each of them fails the group, and a check skipped for want of one should have run there. `workshop.py` lists them with the groups' mods, and never adds them to a group or unsubscribes from them.
- **`tested_mods`** is the list of the versions of the game and the mods the tests last passed with, from the repository's root, which `workshop.py` keeps: see [workshop.py](#workshoppy). `workshop.py` needs it to list or record versions.
- **A group's mods** are Steam Workshop items, loaded in the order given, each item and each package ID once, as the game loads one mod of a package ID; a group names each configuration once too. The package ID is checked against the item's About.xml, as written but for case, so that another item can't be tested in its place. It must be one the game takes for a mod: 2 to 60 letters, digits and dots, as written, with a dot but not first or last, never two in a row, and without the word Ludeon, which the game keeps for its own content. An item has one package ID in `base_mods` and every group, so that `workshop.py remove` sees what needs it; two groups can test two items of one package ID, as a mod and its port.
- **`tag`** must hold `{version}`, which becomes the version in About.xml, and be a name git takes for a tag: letters, digits, `.`, `-`, `_` and `/`, with no part between slashes empty, starting with `.` or ending in `.lock`, and no `..` or `.` at the end.

## The test runner

The runner is the mod's own program for its in-game tests. `qualify` runs it from the root of the clone, once per group, as:

```text
<runner> --package DIR --inventory FILE --work DIR [--config NAME ...] [--with-mod DIR ...]
```

with `RIMWORLD_DIR` and `HARMONY_DIR` set. `--config` comes once for each of the group's configurations, in order, and `--with-mod` once for each of its mods, in order, with the mod's Workshop folder. Placed before the runner's own name in the settings, an interpreter, such as `bash`, needs no execute bit on the script.

The runner must:

1. Check, before anything else, that the folder `--package` names holds exactly the files `--inventory` lists, each with its size and SHA-256. Each line of the inventory is `<sha256> <size> <path>`, in path order.
2. Load that folder in the game unchanged, never the mod in the repository: copy it into the game's `Mods` folder, and check the copy against the inventory before each launch and after the last. Load the `--with-mod` mods in the order given, after Harmony and before the mod.
3. Confirm, in each launch, that the game loaded the mod from that copy.
4. Keep what it makes in the `--work` folder, and leave the game's install, the player's saves and the player's mod list as they were.
5. Write `results/outcomes.tsv` in the work folder, described below.
6. Exit with 0 only if every launch passed, and with 2 if it couldn't run the tests at all, as when the game doesn't load the mods it was given.

`outcomes.tsv` is text, in UTF-8, with a tab between fields. Its first line is exactly:

```text
config	scenario	outcome	checks	early_errors	mods	skipped	problems
```

Then one line per launch:

| Field | What it holds |
| --- | --- |
| `config` | The configuration, as `--config` gave it. |
| `scenario` | The scenario, one the settings list. |
| `outcome` | `PASSED`, or anything else for a launch that didn't pass, such as `FAILED`. |
| `checks` | How many checks passed: at least one in a launch that passed. |
| `early_errors` | How many errors the engine logged before the mod's code started: `0` or empty for none. |
| `mods` | The package IDs of the mods the game loaded, in load order, separated by commas, as the game gives them: its expansions as `ludeon.rimworld.biotech`. |
| `skipped` | Each check the tests skipped, separated by semicolons, by the name `[tests.skips]` gives it. Empty for none. |
| `problems` | What went wrong, on one line, for the report. Empty for none. |

A configuration that couldn't run at all, as one whose expansions aren't installed, has one line with `*` as its scenario and `NOT RUN` as its outcome. No field holds a tab or a line break.

## workshop.py

Steam updates the game, and every mod on the Steam Workshop, whenever a new version comes out, so a test run that passes doesn't say by itself which versions it tested. `workshop.py` keeps three things in step: the groups of tests in `release.toml`, the Steam subscriptions their mods come from, and the list of the versions the tests last passed with, which `tests.tested_mods` names. Like `release.py`, it needs Python 3.11 or later and nothing to install. Its commands, from the repository's root:

```bash
python3 Tools/Release/workshop.py add ITEM --group NAME [--config NAME ...]
python3 Tools/Release/workshop.py remove ITEM [--group NAME] [--keep-subscribed]
python3 Tools/Release/workshop.py status [--mod DIR ...] [--base DIR ...] [--groups]
python3 Tools/Release/workshop.py subscribe ITEM ...
python3 Tools/Release/workshop.py unsubscribe ITEM ...
```

- **`add`** subscribes to a Workshop item, waits until Steam has downloaded it, and adds it to a group: at the end of an existing group's `mods`, or in a new group after the last one, which needs its configurations, each with `--config`. Before it subscribes to anything, it checks that each mod of `base_mods` and of the group is installed with the package ID `release.toml` gives it, as an author can change a mod's, and stops if one isn't. It reads the item's About.xml for the mod's package ID, which must be one the game takes, as the settings' must, and the one `base_mods` or another group gives the item if it's there, and name, and for the mods it depends on, as the game reads them when it runs the installed game's version: the `<modDependenciesByVersion>` entry for that version, or, for a mod that supports no version the game takes, the one for the newest version it supports before that, else `<modDependencies>`, leaving out the entries the game drops, as one whose name or URLs are only spaces, tabs or line breaks, which the game reads as none. Each dependency comes first, subscribed to and added the same way, unless the group, `base_mods`, the mod itself or `runner_mods` has it already, by its package ID or one of its alternatives. Its Workshop item is the one another group tests with that package ID; else the one installed with it; else the one its About.xml entry names in `<steamWorkshopUrl>`, which can be out of date, as when a framework moves to a new item. That item's mod must have the dependency's package ID, which `add` checks before it reads the item's own dependencies. A dependency on an expansion must be one each of the group's configurations loads. It stops, and changes nothing, at a dependency that two groups' items or two installed items have, whose About.xml entry names no Workshop item, or whose item is another mod; at mods that need each other in a circle, by their package IDs, which it names; and at a mod whose package ID the group loads already, or would load twice. A configuration given twice stops it too. It then names the group's mods: run the group's tests, and record the versions they passed with, as [In a test runner](#in-a-test-runner) says.
- **`remove`** takes an item out of every group, or out of the one `--group` names, and changes nothing for an item that isn't there. A group left with no mods goes, with the comment above it, except the first group's, which can be the section's own and stays. It refuses while a mod left in the group needs the item, by that mod's About.xml, read as `add` reads it, whether by the item's package ID in `release.toml` or by the one its own About.xml gives now, or while a mod left has an About.xml it can't read or that gives another package ID than `release.toml` does. Once no group and no `base_mods` entry loads the item, it takes the item's line out of the list of the versions tested, unsubscribes from it unless `--keep-subscribed` is given, and lists the repository's lines that still name the item or its package ID, such as checks of the mod, skips in `[tests.skips]` or docs, to review by hand. It works out both files' new text first, and writes them only after the subscription has ended.
- **`status`** lists the game, `base_mods` and every group's mods, or the game and the mods in the folders `--mod` and `--base` give, or with `--groups` both. A `--base` folder, as when a runner loads Harmony from elsewhere, must have the package ID of an entry of `base_mods`, and takes that entry's place. Each is listed against the version last tested, as a runner's list does. It warns when one of them has a package ID that another installed Workshop item has too, as a port of a mod has, or as two groups' items can: with more than one subscribed, the game logs an error as it starts, even with none active. It advises unsubscribing only from those that no group and no `base_mods` entry names. It changes nothing, and exits with 0 when each is the version last tested and no package ID is shared, with 1 if not.
- **`subscribe`** and **`unsubscribe`** change only the subscriptions, and wait until Steam has done it: a subscription, until Steam has downloaded the item's newest version. `unsubscribe` refuses an item that a group or `base_mods` loads: `remove` it instead.

Each exits with 2 when it can't do its work, saying why. Ctrl-C, SIGTERM and SIGHUP stop it, with 128 and the signal's number, 130 for Ctrl-C. The commands that change subscriptions need the Steam client running and signed in, and RimWorld closed, as Steam removes an item's files when it's unsubscribed: they stop unless `pgrep` says RimWorld isn't running. Before each request to change a subscription, they note whether Steam had the item subscribed, and the request as outstanding until Steam has answered it and its state of the item shows it, as Steam answers a request later and can apply it later still. Until the answer comes, a state that matches may be another program's doing, so the state alone counts only once putting back, as below, has waited 30 seconds of its own for the answer, as Steam can lose an answer. If anything stops them, a failed download, an answer from Steam that never came or one of those signals, they try to put back each subscription they changed: they wait up to 30 seconds for a request still outstanding, then go by Steam's state of the item, and name, in a warning, each subscription they couldn't put back, or that Steam may yet change. A subscription made before stays. This is as far as they can go: a SIGKILL, a crash, or Steam quitting, leaves the subscriptions as they are, and a second Ctrl-C stops the putting back. They go through Steam's library in the game's own folder, `RimWorld.app/Contents/MacOS/libsteam_api.dylib`, or the one `STEAM_API_LIB` names, as the game and mod managers do, so Steam shows RimWorld as running while they work. `RIMWORLD_DIR` and `WORKSHOP_DIR` give other places for the game and for the Workshop's folder of RimWorld's items; by default they are Steam's on macOS.

Steam documents no limit on how fast a program may change subscriptions, but it has an answer for too many requests, result 84, apart from result 25, a limit reached, which may last. So the commands make one request at a time, each at least 2 seconds after the one before began, the first at once. After result 84, the same change is asked for again up to three times, after 15, 30 and then 60 seconds, or longer when the answer came late; at the fourth, the command stops. An item whose every request Steam refused isn't theirs to put back, so they leave it as it is, even when something else changed it meanwhile. To put back what they changed, they first wait for every request still outstanding, as Steam's answer can bring a pause. Then they take the items in turn, with any answer that has come since: an item whose request is still outstanding gets one more turn at the end, as Steam may yet carry it out, and for each of the others they wait out any pause and ask once; after a result 84 to one of these requests, they ask for no more. Last, with Steam's answers taken in once more, they name each subscription they couldn't put back, with Steam's last answer, its result number, and how to put it back once Steam takes requests again: the `workshop.py subscribe` or `unsubscribe` command, or unsubscribing on the item's Workshop page in Steam when `workshop.py unsubscribe` would refuse it, as for an item `release.toml`'s tests use by then, or with no `release.toml` it can read. So a command can wait some minutes when Steam asks for fewer requests: about 3 when `add` puts back a mod after its dependency was refused four times. The waits count only within one command, so run one at a time, not alongside a mod manager that changes subscriptions.

`add` and `remove` edit `release.toml` as text, so its comments stay, and need its groups laid out as in [The settings](#the-settings): a `[[tests.groups]]` table each, with `mods = [` on a line of its own and one mod's table a line. Before writing the file, they check that it reads as the change they meant and that `release.py` takes it. With another layout they stop, and the change is to make by hand. They write each file's new text into a new file beside it, then move it into place, so that a file is never half written, and try to write all the files or none: if anything stops them, those signals included, they put back the files they had replaced. A signal that comes while a file is moved into place waits until they have noted it as replaced, and until they have put files back. Once all the files are written, `add` and `remove` keep the subscriptions they changed, in the same step, so that a stop leaves both changed or neither. Nor do they write over an edit made to a file while they worked, as while Steam downloads a mod: they check each file again just before replacing it, and stop, saying which file changed. A file edited after they replaced it stays as edited, as does one edited while they put it back, and they name it. A SIGKILL, a crash or a full disk can still leave some files written and others not: check `git status` after one.

### The list of the versions tested

Each line of the list, and of a run's own list, has these fields, separated by tabs:

| Field | What it holds |
| --- | --- |
| `package_id` | The package ID; `ludeon.rimworld` for the game. |
| `source` | `steam 294100` for the game; `workshop <item>` for a mod whose folder, its links followed, is directly in the Workshop's folder; or `folder <path>` for any other, which is listed but never compared or recorded. |
| `version` | The first line of the game's `Version.txt`, or the mod's `<modVersion>`. Empty when a mod gives none. |
| `updated` | In UTC, as `2026-12-17 14:55`: when Steam installed the game's build, or when the item's maker published its version. |
| `steam_version` | Steam's ID for that version: the game's build ID, or the item's content manifest ID. |
| `sha256` | The SHA-256 of the game's `Assembly-CSharp.dll`, or of the mod's files: of a list of its files, each with its own SHA-256, in the order of their paths, as `find -L . -type f \| LC_ALL=C sort \| xargs shasum -a 256 \| shasum -a 256` gives it, leaving out `About/PublishedFileId.txt` and the `.DS_Store` files Finder adds. `workshop.py sum DIR` gives it. Empty when a mod isn't installed. |

The list of the versions tested starts with a line of the fields' names, then has the game's line, then the mods' in the order of their package IDs, case ignored, and sources. Each Workshop item has a line of its own, even where two share a package ID.

A mod is the version last tested when it has the same files, and the game when it has the same build and the same `Assembly-CSharp.dll`. The mod's `<modVersion>` is shown too, but many mods don't give one, and some don't change it. Each line's status is one of:

- `as tested`, or `as tested (Steam republished it with the same files)`.
- `changed since tested`, with how: its files, the game's build or DLL, the version, and when the item was published, or when Steam installed the game.
- `new: not in <list>`, or `not installed`.
- `not compared, as it isn't from Steam`, for a folder elsewhere.

Any of them can end with `; Steam has a newer version it hasn't downloaded yet`: Steam downloads updates only while the game isn't running. All but `as tested` and `not compared` call for a warning, as does one with an update not yet downloaded.

### In a test runner

A runner keeps the list with these commands, run from the repository's root, with `RIMWORLD_DIR` and `WORKSHOP_DIR` set where they aren't Steam's places:

1. Before its first launch, `workshop.py list --out FILE --base DIR --mod DIR ...`, with a `--base` for each base mod's folder, such as Harmony's, and a `--mod` for each other mod the run loads besides the mod itself and the runner's own, such as a group's mods. It prints the list with each line's status, and writes it to FILE with the status as a seventh field, `status`, after a first line of the fields' names. `workshop.py differ FILE` then names, separated by commas, those that call for a warning. Keep FILE with the run's results, as `results/mods.tsv` beside `outcomes.tsv`.
2. If a mod or the game changes during the run, as when Steam updates one after the list was made, put `changed during the run:` and a space before its status in `mods.tsv`. `workshop.py sum DIR` gives a mod folder's SHA-256 as it is now, and `workshop.py game` the game's line.
3. Once the run has passed, `workshop.py record --results DIR`, with the folder of `outcomes.tsv` and `mods.tsv`. Only if every launch in `outcomes.tsv` passed, it writes into the list of the versions tested the game's line and the line of each mod from Steam that a launch loaded, by `outcomes.tsv`'s `mods`, in place of their earlier lines, leaving out those `mods.tsv` marks as changed during the run, and those with a package ID that another installed copy in `mods.tsv` has, a Workshop item or a folder, as `outcomes.tsv` doesn't say which of them a launch loaded. The lines of the mods the run didn't load stay, as each group tests its own mods. It prints which lines are new there or at another version, and which it left out.

Old Wounds' runner, `Tests/InGame/run.sh`, does all three, the last with `--record-mods`, and its `--check-mods` runs `status`.

## Using it in another mod

1. Copy the eight files above, all from one commit, into one folder of the repository, such as `Tools/Release`. Say in the commit which commit of Old Wounds they came from, so that a later fix can be copied again the same way.
2. Write `release.toml` beside them. Start with `[mod]` alone, with every file the mod ships in `files`, then add `[mod.declarations]` as `check` reports them, `[release]` with the name of the changelog and the docs' lint commands, `[build]` for a mod with code and `[translations]` for keys named in code.
3. Run `python3 -m unittest discover -s Tools/Release`, then `python3 Tools/Release/release.py check --worktree`, and fix what it reports, or ask why if it seems wrong.
4. If the mod has in-game tests, make its runner keep the contract above, then add `[tests]`. To keep track of the versions of the game and the mods the tests passed with, give `tested_mods`, and `base_mods` for Harmony or any other mod every launch loads, have the runner call `workshop.py` as [In a test runner](#in-a-test-runner) says, and add each group's mods with `workshop.py add`. Tests of its own, such as Old Wounds' `test_repository.py`, which checks that its runner writes the outcomes' first line as `release.py` reads it and that its list of the versions tested is in order, can sit in the same folder. The eight files' own tests need none of the mod's settings.
5. Run `qualify` on a commit, with RimWorld closed.

To run the XML check on every push on GitHub, see [XML.md](XML.md).

## Releasing, by hand

Advance the branch last. If Manifest.xml's `<manifestUri>` points at a branch, mod managers read the new version from it as soon as the version's commit is pushed there, and would offer an update that can't be downloaded yet. So publish on the Workshop and on GitHub first, from the tag, and push the branch once both are out.

1. Set the new version everywhere it is written: About.xml, and Manifest.xml and the project if the mod has them. Add its section to the changelog. Build the DLL, run `check --worktree`, then commit, without pushing.

2. Run `qualify --out DIR` on that commit, with RimWorld closed.

3. Tag the commit with an annotated tag, as `git tag -a v1.0.0 -m "My Mod 1.0.0"`, without pushing it, then run `verify --report DIR/release-report.json`.

4. Copy `DIR/extracted/<package>` into RimWorld's `Mods` folder, `RimWorld.app/Mods` in the game's folder from 1.7.5031, in place of any copy of the mod already there. For an update, copy the committed `About/PublishedFileId.txt` into it too, or the game makes a new Workshop item. Then check that folder:

   ```bash
   python3 Tools/Release/release.py verify --report DIR/release-report.json --staging "/path/to/RimWorld/RimWorld.app/Mods/<package>"
   ```

5. Upload that folder from the game's mod list, in developer mode.

6. Push the tag alone, as `git push origin v1.0.0`, and make a GitHub release for it with the ZIP and its `.sha256` file, as `gh release create v1.0.0 DIR/<package>-1.0.0.zip DIR/<package>-1.0.0.zip.sha256 --verify-tag`.

7. Push the branch.

8. After a first publication, commit the `About/PublishedFileId.txt` the game wrote into the uploaded folder, give its ID as `workshop_id` in `release.toml`, and push.
