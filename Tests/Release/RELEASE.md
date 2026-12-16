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
- **A skip** is expected where the configuration lacks its `expansion`, or where the group loads none of its `mods`, by package ID. The expansion must be one a configuration in `tests.configs` loads, and `mods` must name at least one. A check the runner skips that isn't listed fails the group, as does a listed one skipped where it should run.
- **`runner_mods`** are the mods the runner adds to every launch itself, such as a mod that runs the tests in the game, by package ID. A launch that loads any other mod than the configuration's expansions, the group's mods, the mod, its dependencies and these fails the group.
- **A group's mods** are Steam Workshop items, loaded in the order given. The package ID is checked against the item's About.xml, case ignored, so that another item can't be tested in its place.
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

## Using it in another mod

1. Copy the six files above, all from one commit, into one folder of the repository, such as `Tools/Release`. Say in the commit which commit of Old Wounds they came from, so that a later fix can be copied again the same way.
2. Write `release.toml` beside them. Start with `[mod]` alone, with every file the mod ships in `files`, then add `[mod.declarations]` as `check` reports them, `[release]` with the name of the changelog and the docs' lint commands, `[build]` for a mod with code and `[translations]` for keys named in code.
3. Run `python3 -m unittest discover -s Tools/Release`, then `python3 Tools/Release/release.py check --worktree`, and fix what it reports, or ask why if it seems wrong.
4. If the mod has in-game tests, make its runner keep the contract above, then add `[tests]`. Tests of its own, such as Old Wounds' `test_repository.py`, which checks that its runner writes the outcomes' first line as `release.py` reads it, can sit in the same folder.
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
