# Releasing Old Wounds

`release.py` builds one release candidate from a named commit. It runs the in-game tests on the files of that candidate's download, so the files players get are the ones that were tested. Nothing here tags, pushes, uploads or changes your mods: publishing stays a step done by hand, at the end. It needs Python 3.11 or later and nothing to install; the in-game tests need what [Tests/InGame/README.md](../InGame/README.md) lists.

The tool isn't specific to Old Wounds: [RELEASE.md](RELEASE.md) describes what it checks, its settings, what it asks of the test runner, and how to use it in another mod. Its first stage, the XML check, is described in [XML.md](XML.md). Old Wounds' settings are in [`release.toml`](release.toml), and this page gives what they mean for this mod.

From the repository root:

```bash
python3 Tests/Release/release.py check
python3 Tests/Release/release.py qualify --out ~/OldWounds-release/0.1.0
python3 Tests/Release/release.py verify --report ~/OldWounds-release/0.1.0/release-report.json
```

The tests of the tool, of the XML check and of how this repository uses them run in a few seconds, without the game:

```bash
python3 -m unittest discover -s Tests/Release
```

## What Old Wounds' settings say

- **The metadata.** The package ID is `githubcreaker.OldWounds` and the Manifest's identifier `OldWounds`. The version is in three places, which must agree: `<modVersion>` in `Old Wounds/About/About.xml`, `<version>` in `About/Manifest.xml` and `<Version>` in `Source/OldWounds/OldWounds.csproj`. About.xml declares support for 1.7, needs Harmony and loads after it, with no `<...ByVersion>` element to change any of these for a version.

- **The files.** The DLL, About.xml, Manifest.xml, the preview image, the English text and `LICENSE.txt`, which is the repository's `LICENSE`. Old Wounds isn't on the Steam Workshop yet, so `release.toml` gives no `workshop_id`, and there is no `About/PublishedFileId.txt`: the first release makes the item.

- **The changelog**, [CHANGELOG.md](../../CHANGELOG.md), and the tag, `v<version>`.

- **The translations.** Every `OldWounds.` key the code in `Source` names has an English text.

- **The docs**, with rumdl and `.vale/lint.py`, as the [main README](../../README.md#checking-the-docs) says.

- **The build**, run again by `qualify` to compare the DLL with the committed one:

  ```text
  dotnet build Source/OldWounds -c Release --disable-build-servers --no-incremental -warnaserror -nologo -p:DeployToRimWorld=false
  ```

  with the game's DLLs and Harmony's from the places the in-game tests use.

## The tests

The runner is [`Tests/InGame/run.sh`](../InGame/run.sh), which keeps the contract [RELEASE.md](RELEASE.md#the-test-runner) gives with `--package`, `--inventory` and `--work`. Each launch is one of four scenarios: `main` wounds test pawns and saves the colony, `load` loads it with the mod, `remove` loads it without the mod and saves it again, and `reinstall` loads that with the mod. `release.toml` lists `remove` in `without_mod`, so a `remove` launch that loaded Old Wounds fails. It lists the test mods `run.sh` adds in `runner_mods`: `owtest.harness`, which runs the checks, and `owtest.plain`, which saves the colony in `remove`. A launch that loads any other mod than these, Harmony, the configuration's expansions and the group's mods fails. The groups:

| Group | Configurations | Other mods |
| --- | --- | --- |
| `baseline` | all seven | none |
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

That is 104 launches, about 25 minutes. A skipped check must be one the configuration explains: the Anomaly checks without Anomaly, the Character Editor checks without Character Editor. A check skipped where it should run, such as the porcupine quill checks with Odyssey, fails the group. [`test_repository.py`](test_repository.py) checks that `release.toml` lists every check the harness can skip, and that `run.sh` writes its outcomes as `release.py` reads them.

`qualify` says how to publish on the Steam Workshop, and lists what is left to check by hand: the preview image and the wording of the changelog.

## Adding and removing a mod

[`workshop.py`](workshop.py) adds a mod from the Steam Workshop to the tests and takes one out, changing the Steam subscriptions with them, as [RELEASE.md](RELEASE.md#workshoppy) describes. Run it with RimWorld closed and Steam running. To test Old Wounds with another mod in a group of its own, `new-group`, with `core` and `all`, where `ITEM` is the mod's Workshop item ID, the number at the end of its Workshop page's address:

```bash
python3 Tests/Release/workshop.py add ITEM --group new-group --config core --config all
```

That subscribes to the item and to the Workshop items it depends on, waits for Steam to download them, and adds them to the group in `release.toml`. A dependency comes from the item another group tests it with, or else the one installed, before the one the mod's About.xml names, which can be out of date. Without `--config`, it adds them to a group already there. If anything stops it before it writes `release.toml`, it tries to put back the subscriptions it changed, as Steam has them, leaves `release.toml` as it was, and names any subscription it couldn't put back. A stop while it writes the file leaves the whole change made, the file and the subscriptions. If Steam answers that it has had too many requests, `add` waits and asks again, which can take a few minutes, and names any subscription it couldn't put back with the command that does. Then:

1. Run the group with `--record-mods`, as [Tests/InGame/README.md](../InGame/README.md#the-versions-of-the-game-and-the-mods) says, so that `Tests/InGame/tested-mods.tsv` lists the versions it passed with.
2. Add the group to the table above, with the count of launches, and to [Tests/InGame/README.md](../InGame/README.md)'s recipes. Checks of the mod's own conditions go in the harness, with their skip in `[tests.skips]`, so that the groups without the mod expect it.

To take a mod out of every group, or out of one with `--group`:

```bash
python3 Tests/Release/workshop.py remove ITEM
```

It changes nothing for an item that isn't in a group, or while a mod left in a group needs it or has an About.xml it can't read. A group left with no mods goes. Once no group loads the mod, its line leaves `tested-mods.tsv` and the subscription ends, unless `--keep-subscribed` is given, and the command lists the lines of the repository that still name it, such as the harness's checks, the skips and these pages, to review by hand.

## Releasing, by hand

Push `main` last: Manifest.xml's `<manifestUri>` points at it, so mod managers would offer the new version as soon as its commit is there, before it can be downloaded. The Workshop item and the GitHub release come first, from the tag.

1. Set the new version in `Source/OldWounds/OldWounds.csproj`, `About/About.xml` and `About/Manifest.xml`. Add its section to the changelog. Build the DLL and run `check --worktree`. Then check whether Steam has updated the game, Harmony or a group's mods since they were last tested:

   ```bash
   python3 Tests/Release/workshop.py status
   ```

   It warns too about a subscribed Workshop item with the package ID of a tested one, which makes the game log an error: unsubscribe from it. If anything differs, run with `--record-mods`, with RimWorld closed, each group that loads it, or every group when the game or Harmony differs, as [Tests/InGame/README.md](../InGame/README.md#the-versions-of-the-game-and-the-mods) says, and fix what fails. Once they pass, `Tests/InGame/tested-mods.tsv` lists the new versions, and it goes in the commit. Then commit, without pushing.

2. Run `qualify --out DIR` on that commit, with RimWorld closed. Each group's log warns about anything that differs from the versions `tested-mods.tsv` lists, and `DIR/tests/<group>/results/mods.tsv` lists the versions of the game and the mods it tested with.

3. Tag the commit with an annotated tag, as `git tag -a v0.1.0 -m "Old Wounds 0.1.0"`, without pushing it, then run `verify --report DIR/release-report.json`.

4. Copy `DIR/extracted/OldWounds` into RimWorld's `Mods` folder, in place of the copy a deploy put there. For an update, copy the committed `About/PublishedFileId.txt` into it too, or the game makes a new Workshop item. Then check that folder, here with Steam's folder for the game on macOS:

   ```bash
   python3 Tests/Release/release.py verify --report DIR/release-report.json --staging "$HOME/Library/Application Support/Steam/steamapps/common/RimWorld/RimWorld.app/Mods/OldWounds"
   ```

5. Upload that folder from the game's mod list, in developer mode.

6. Push the tag alone, as `git push origin v0.1.0`, and make a GitHub release for it with the ZIP and its `.sha256` file, as `gh release create v0.1.0 DIR/OldWounds-0.1.0.zip DIR/OldWounds-0.1.0.zip.sha256 --verify-tag`.

7. Push `main`.

8. After the first publication, commit the `About/PublishedFileId.txt` the game wrote into the uploaded folder, give its ID as `workshop_id` in `release.toml`, and push.
