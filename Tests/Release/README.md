# Releasing Old Wounds

The [pinned launcher](../run.py) uses the revision and checksums in `common.sha256`. The release tool builds the download from a commit and runs the in-game tests against the extracted files. Publishing is a separate manual step. Use Git and Python 3.14 or newer. See [the in-game tests](../InGame/README.md) for the game and build requirements.

See the shared [release guide](https://github.com/githubcreaker/rimworld-common/blob/main/Tests/Release/RELEASE.md) and [XML checks](https://github.com/githubcreaker/rimworld-common/blob/main/Tests/Release/XML.md). This mod keeps its release settings in [release.toml](release.toml) and its scenario settings in [runner.toml](../InGame/runner.toml).

## Workshop images and descriptions

Run `python3 -I Tests/run.py --dev xml` to test the Workshop checks in the
neighboring `rimworld-common` checkout before updating the pin. CI and
release commands use the pinned revision.

The shared XML check compares the display name, repository address and
source link with the values in [release.toml](release.toml). It also checks
that the manifest links to itself on `main` and to the repository.

The baseline group also runs each expansion on its own. The standard
profile checks that `core` has no expansions and `all` has all five.

Keep `About/Preview.png` at 16:9 and below 1 MiB (1,048,576 bytes). RimWorld uses it
on the Mods page and uploads it to the Workshop.

Copy `Assets/Icons/ModIcon.png` to `About/ModIcon.png`
when updating the icon. The release check uses `[mod.copies]` to compare
the two files byte for byte. Only the copy under `About/` ships.
Check that the icon is clear in the loading screen's mod list and in
**Options > Mod options**.

To use a texture instead, set `<modIconPath>`
to its key under `Textures/`, without the extension. Include each image
in `mod.files`. The checker verifies PNG structure and checks that each
supported game version loads the named texture.

Keep each Workshop description within 8,000 UTF-8 bytes, including spaces.
The checker counts each line break as two bytes (`CRLF`), even when the
XML file uses `LF`. RimWorld sends the description only on the first upload.

## Development and release checks

Run the development check from the repository root as you work.

```bash
python3 -I Tests/run.py release check --development --worktree
```

- **Between releases**, leave the published version and tag in place. Add player-facing notes under one nonempty `## Unreleased` heading above the numbered entries in [CHANGELOG.md](../../CHANGELOG.md). Commit and push fixes as usual while the manifest version stays the same.
- **When preparing an update**, choose the new version, rename the draft to `## X.Y.Z` using that number and update the project and both XML files. Keep the version change local until the download is available, as [the publishing steps](#releasing-by-hand) explain.

`--worktree` includes local edits and uses the working tree's pin. Omit it to check the latest commit and its pin. With `--development`, the newest numbered entry still matches the mod version. An existing version tag must be annotated and point to the selected commit or an ancestor. For the working tree, the check uses HEAD. The launcher's separate `--dev` option selects local tools.

For every release, run the strict check without `--development` before committing. It requires the numbered entry first and rejects a working tree whose version already has a tag. Run `qualify` on the release commit and `verify` after tagging it. Only `check` accepts `--development`.

```bash
python3 -I Tests/run.py release check --worktree
python3 -I Tests/run.py release qualify --out ~/OldWounds-release/1.1.0
python3 -I Tests/run.py release verify --report ~/OldWounds-release/1.1.0/release-report.json
```

To check the settings and run the [repository tests](../Runner/test_repository.py) without starting the game, use the following commands.

```bash
python3 -I Tests/run.py validate
python3 -I -m unittest discover -s Tests/Runner
```

## What Old Wounds' settings say

- **The metadata.** The package ID is `githubcreaker.OldWounds` and the Manifest's identifier `OldWounds`. The version is in three places, which must agree: `<modVersion>` in `Old Wounds/About/About.xml`, `<version>` in `About/Manifest.xml` and `<Version>` in `Source/OldWounds/OldWounds.csproj`. About.xml declares support for 1.7, needs Harmony and loads after it, with no `<...ByVersion>` element to change any of these for a version.

- **The files.** The DLL, About.xml, Manifest.xml, `About/ModIcon.png`, `About/Preview.png`, the English text and `LICENSE.txt`, which is the repository's `LICENSE`. `About/PublishedFileId.txt` holds the ID of [the mod's Workshop item](https://steamcommunity.com/sharedfiles/filedetails/?id=3863397236), the same as `workshop_id` in `release.toml`. It stays out of the download, and an upload needs it to update that item.

- **The changelog**, [CHANGELOG.md](../../CHANGELOG.md), and the tag, `v<version>`.

- **The translations.** Every `OldWounds.` key in `Source` or the [list the game tests use](../InGame/Harness/Translations/TranslationKeys.cs) must have English text. Include keys the code builds from parts when updating the list. The check skips comments and saved field names in `Scribe_*.Look`. The XML check compares shipped translations and [test translations](../InGame/Languages) with English separately. See [TRANSLATING.md](../../TRANSLATING.md).

- **The docs**, with rumdl and the shared `vale --only required` command, as the [main README](../../README.md#checking-the-docs) says.

- **The build**, run again by `qualify` to compare the DLL with the committed one:

  ```text
  dotnet build Source/OldWounds -c Release --disable-build-servers --no-incremental -warnaserror -nologo -p:DeployToRimWorld=false
  ```

  with the game's DLLs and Harmony's from the places the in-game tests use.

## The tests

The shared runner takes `--package`, `--inventory` and `--work` as described in the [runner contract](https://github.com/githubcreaker/rimworld-common/blob/main/Tests/Release/RELEASE.md#the-test-runner). Each configuration runs six scenarios. The first, `main`, wounds test pawns and saves the colony, `load` loads it with the mod, `german` does so after starting in German, `language` after switching from English to German (in the groups with other mods it stops at the menu, before loading), `remove` loads it without the mod and saves it again, and `reinstall` loads that with the mod. `release.toml` lists `remove` in `without_mod`, so a `remove` launch that loaded Old Wounds fails. It lists the test mods the runner adds in `runner_mods`: `owtest.harness`, which runs the checks, and `owtest.plain`, which saves the colony in `remove`. A launch that loads any other mod than these, Harmony, the configuration's expansions and the group's mods fails. The groups:

| Group | Configurations | Other mods |
| --- | --- | --- |
| `baseline` | all seven | none |
| `quality-colors` | `core`, `all` | Quality Colors (Continued) |
| `ebf-mse2` | `core` | Elite Bionics Framework, Medical System Expansion 2 |
| `character-editor` | `core`, `all` | Character Editor |
| `outposts` | `core`, `all` | Vanilla Expanded Framework, Vanilla Outposts Expanded |
| `ebsg` | `core`, `all` | EBSG Framework |
| `character-development` | `core`, `all` | Character Development |
| `psycasts` | `Royalty`, `all` | Vanilla Expanded Framework, Vanilla Psycasts Expanded |
| `alpha-animals` | `core`, `all` | Vanilla Expanded Framework, Alpha Animals |
| `psycasts-alpha-animals` | `Royalty`, `all` | Vanilla Expanded Framework, Vanilla Psycasts Expanded, Alpha Animals |
| `who-shot` | `core`, `all` | Who shot my leg off? |
| `epoe-ebf` | `core`, `all` | Elite Bionics Framework, Expanded Prosthetics and Organ Engineering - Forked |
| `weapons` | `core`, `all` | Vanilla Expanded Framework, Vanilla Weapons Expanded, Vanilla Weapons Expanded - Heavy Weapons |
| `combat-extended` | `core`, `all` | Combat Extended |
| `combat-extended-weapons` | `core` | Vanilla Expanded Framework, Vanilla Weapons Expanded, Vanilla Weapons Expanded - Heavy Weapons, Combat Extended |

Each of the 198 scenario results must pass, in one run or [over several of the same download](#when-a-test-fails-by-chance). The runner pairs `main` and `load` in 31 of the 33 group and configuration combinations for 167 launches. The baseline keeps six separate starts each for `core` and `all`. Add `--standalone` to `release qualify` for 198 fresh starts. Each skipped check needs a matching rule in `[tests.skips]`. For example, skipping the weapon color checks in `quality-colors` or the porcupine quill checks with Odyssey active fails the group. `validate` checks the harness skip names, files and tested versions. It also adds a trial group and exercises each group's removals in memory. The repository tests check the planned launches, dependencies and the special modes for this mod.

`qualify` lists the steps for publishing on the Steam Workshop. Check the preview image, the mod icon and the wording of the changelog by hand.

## When a test fails by chance

Each launch has a new map and new colonists, so a test can fail although nothing is wrong with the mod. That doesn't need another full run. A fix that changes only the tests leaves the download the same, and the results it already has still count.

1. Let the run finish, so that it finds every failure. Then find the cause of each in `DIR/tests/<group>/results`. If the mod is at fault, fix it: the download changes, so its earlier results no longer count.

2. Fix the test, commit, and run only what failed again, into a new folder.

   ```bash
   python3 -I Tests/run.py release qualify --only GROUP --config NAME --out NEW_DIR
   ```

3. Write down the cause of every failure in `causes-X.Y.Z.toml`, beside this page. A failure with no cause blocks the release.

4. Tag the release commit and verify all the reports of the download together, those with failures too:

   ```bash
   python3 -I Tests/run.py release verify \
       --report DIR/release-report.json \
       --report NEW_DIR/release-report.json \
       --explained Tests/Release/causes-X.Y.Z.toml
   ```

The shared guide shows how to write the causes file and has [the rules for several reports](https://github.com/githubcreaker/rimworld-common/blob/main/Tests/Release/RELEASE.md#several-reports).

## Adding and removing a mod

The [shared Workshop tool](https://github.com/githubcreaker/rimworld-common/blob/main/Tests/Release/RELEASE.md#workshoppy) changes the test groups and Steam subscriptions together. Close RimWorld and leave Steam running. To add a group called `new-group` for `core` and `all`, replace `ITEM` with the Workshop item ID from the end of the mod's Workshop address.

```bash
python3 -I Tests/run.py workshop add ITEM --group new-group --config core --config all
```

That subscribes to the item and to the Workshop items it depends on, waits for Steam to download them, and adds them to the group in `release.toml`. A dependency comes from the item another group tests it with, or else the one installed, before the one the mod's About.xml names, which can be out of date. Without `--config`, it adds them to a group already there. If anything stops it before it writes `release.toml`, it tries to put back the subscriptions it changed, as Steam has them, leaves `release.toml` as it was, and names any subscription it couldn't put back. A stop while it writes the file leaves the whole change made, the file and the subscriptions. If Steam answers that it has had too many requests, `add` waits and asks again, which can take a few minutes, and names any subscription it couldn't put back, with how to put it back. Then:

1. Run the group with `--record-mods`, as [Tests/InGame/README.md](../InGame/README.md#the-versions-of-the-game-and-the-mods) says, so that `Tests/InGame/tested-mods.tsv` lists the versions it passed with.
2. Add the group to the table above, update the counts of results and launches under it, and add the group to [Tests/InGame/README.md](../InGame/README.md)'s recipes. Checks of the mod's own conditions go in the harness, with their skip in `[tests.skips]`, so that the groups without the mod expect it.

To take a mod out of every group, or out of one with `--group`:

```bash
python3 -I Tests/run.py workshop remove ITEM
```

It changes nothing for an item that isn't in a group, or while a mod left in a group needs it or has an About.xml it can't read. A group left with no mods goes. Once no group loads the mod, its line leaves `tested-mods.tsv` and the subscription ends, unless `--keep-subscribed` is given, and the command lists the lines of the repository that still name it, such as the harness's checks, the skips and these pages, to review by hand.

## Releasing, by hand

Push `main` last: Manifest.xml's `<manifestUri>` points at it, so mod managers would offer the new version as soon as its commit is there, before it can be downloaded. The Workshop item and the GitHub release come first, from the tag.

1. Confirm that the first changelog heading matches the version in `Source/OldWounds/OldWounds.csproj`, `About/About.xml` and `About/Manifest.xml`. Build the DLL and run `python3 -I Tests/run.py release check --worktree`. Then check whether Steam has updated the game, Harmony or a group's mods since they were last tested.

   ```bash
   python3 -I Tests/run.py workshop status
   ```

   It warns too about a subscribed Workshop item with the package ID of a tested one, which makes the game log an error: unsubscribe from it. If anything differs, run with `--record-mods`, with RimWorld closed, each group that loads it, or every group when the game or Harmony differs, as [Tests/InGame/README.md](../InGame/README.md#the-versions-of-the-game-and-the-mods) says, and fix what fails. Once they pass, `Tests/InGame/tested-mods.tsv` lists the new versions, and it goes in the commit. Then commit, without pushing.

2. Run `qualify --out DIR` on that commit, with RimWorld closed. Each group's log warns about anything that differs from the versions `tested-mods.tsv` lists, and `DIR/tests/<group>/results/mods.tsv` lists the versions of the game and the mods it tested with. If a test fails by chance, [run only that part again](#when-a-test-fails-by-chance).

3. Tag the commit with an annotated tag, as `git tag -a v1.1.0 -m "Old Wounds 1.1.0"`, without pushing it, then run `verify --report DIR/release-report.json`. With several reports, give each of them and the causes, here and in the next step. If none is of the tagged commit, also run `release check --commit v1.1.0`.

4. Copy `DIR/extracted/OldWounds` into RimWorld's `Mods` folder, in place of the copy a deploy put there. Copy the committed `Old Wounds/About/PublishedFileId.txt` into its `About` folder too, or the game makes a new Workshop item. Then check the copy, here with Steam's folder for the game on macOS:

   ```bash
   python3 -I Tests/run.py release verify --report DIR/release-report.json --staging "$HOME/Library/Application Support/Steam/steamapps/common/RimWorld/RimWorld.app/Mods/OldWounds"
   ```

5. Upload that folder from the game's mod list, in developer mode. The change note the game writes for an update gives only the date, so replace it on the item's Change Notes tab with the version's changelog entry, in Steam's formatting (`[b]`, `[list]`, `[*]`).

6. Push the tag alone, as `git push origin v1.1.0`, and make a GitHub release for it with the ZIP and its `.sha256` file, as `gh release create v1.1.0 DIR/OldWounds-1.1.0.zip DIR/OldWounds-1.1.0.zip.sha256 --verify-tag`.

7. Push `main`.
