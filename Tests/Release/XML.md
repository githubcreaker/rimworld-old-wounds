# Checking a mod's XML

`xmlcheck.py` checks the XML of a RimWorld mod's repository without the game: every XML file must be well-formed, and each mod folder's files must be what the game expects where they are. It is one file and needs only Python 3.9 or later, which Apple's Command Line Tools for Xcode include, so it runs the same on your Mac and on GitHub Actions. The release check, `release.py`, runs it first ([RELEASE.md](RELEASE.md)). Nothing in it is specific to Old Wounds, so you can copy it into another mod's repository as it is.

## Running it

From the repository root:

```bash
python3 Tests/Release/xmlcheck.py
```

It prints one problem per line, as `path:line: message`, then a count on stderr. It exits 1 if there are any problems, 2 on a wrong argument, and 0 otherwise. Name files or folders to see only their problems: `python3 Tests/Release/xmlcheck.py "Old Wounds"`. Every file is still read, so a file is checked with the rest of its mod, and a problem that involves several files, such as a key given twice in two translation files, a Def defined twice or a version that differs between About.xml and Manifest.xml, is reported whichever of them is named. A path that doesn't exist, lies outside the repository or holds no file the check reads is a wrong argument, as are a `--version-file` that can't be read and a `--mod` that isn't a mod's folder.

To check the version in a C# project file too, name the file, and name the mod folder it belongs to if the repository has more than one folder with `About/About.xml`, as this one does with the test mods:

```bash
python3 Tests/Release/xmlcheck.py --mod "Old Wounds" --version-file Source/OldWounds/OldWounds.csproj
```

## What it checks

It reads the files git lists, committed or not, except those git ignores. Outside a git repository it reads every file under the current folder, except hidden folders and `bin` and `obj`.

**Every XML file.** Files ending in `.xml`, `.xsl`, `.xslt`, `.csproj`, `.props`, `.targets`, `.resx` and `.nuspec` must be well-formed. The problem names the line and column. A declared encoding other than UTF-8 is a problem, as the game reads UTF-8, and so is a file in a mod saved as UTF-16 or UTF-32, whatever it declares. Project files must have a `<Project>` root, and stylesheets an XSL one.

**Each mod.** A mod is any folder holding `About/About.xml`, the repository root included, with `About.xml` named in any case, as the game finds it. Its files are checked by where they are, as the game reads them: `Defs`, `Patches` and `Languages` in any of the mod's load folders, such as `1.6/Defs`, `Common/Languages` or a folder `LoadFolders.xml` lists, as `Mods/Biotech/Patches`. The game skips files whose names start with a dot, such as the `._` files macOS leaves on other disks, and so does the check.

**Files loaded together.** For each supported version, the check works out the folders the game loads, as the game does: those `LoadFolders.xml` lists for that version, or for the newest version before it, or under `<default>`; without it, the version's folder, or the newest one before it, then `Common`, then the mod's top. Defs given twice, keys given twice, and a translation's keys and arguments are compared across the files of those folders together. A file a folder of higher priority gives again, under the same path, takes the other's place, as in the game. A folder loaded only with or without another mod, through `IfModActive`, `IfModActiveAll` or `IfModNotActive`, counts with the folders always loaded, not with another such folder, which may never load with it. A problem found for some of the supported versions but not all names them, as `, for 1.6`.

| File | Checks |
| --- | --- |
| `About/About.xml` | The root is `<ModMetaData>`. The elements are those the game reads, each given once, and `<targetVersion>` is flagged as obsolete. `<name>`, `<packageId>`, `<description>`, `<supportedVersions>` and `<author>` or `<authors>` are there and not empty, and `<authors>` lists at least one author. The package ID is one the game takes and doesn't contain "Ludeon", with no spaces or line breaks around it, which the game keeps; the same goes for the package IDs the lists give. Each supported version is major.minor, as `1.7`. Every version folder, such as `1.6/`, is a supported version, unless `LoadFolders.xml` picks the folders. Lists hold only `<li>` items, none empty or given twice. Load-order and incompatibility lists hold valid package IDs. Each dependency has a valid `<packageId>`, a `<displayName>`, and a `<downloadUrl>` or `<steamWorkshopUrl>`, unless it is Ludeon's. No list names the mod itself, nor does a `...ByVersion` list. No mod is both needed and incompatible, or listed both before and after, for any supported version, with the lists as the game reads them for that version: a `...ByVersion` element's entry for the version, even an empty one, takes the plain list's place, unless it is marked `IsNull="true"`. The `...ByVersion` elements hold `<v1.6>`-style children, each version once. `<url>` is a web address. |
| `About/Manifest.xml` | The root is `<Manifest>`, with known elements only, each given once. `<identifier>` and `<version>` are there and not empty. The addresses are web addresses. Lists hold `<li>` items. Mod managers read this file, not the game. |
| `LoadFolders.xml` | Named in any case, as the game finds it. The root is `<loadFolders>`. Its children are versions, as `<v1.6>`, or `<default>`, each listing at least one folder, as the game loads nothing of the mod for a version with an empty list. Every folder listed exists, inside the mod, written with `/`, without spaces or line breaks around it and without a `/` before it, which the game would read from the disk's root; `/` alone is the mod's top. |
| `Defs/**/*.xml` | The root is `<Defs>`, and there is no `<!DOCTYPE>`, which makes the game skip the file. Each Def has a `defName` unless it is `Abstract`, and no `defName` is given twice for one type of Def among the files loaded together. A Def marked `Abstract` is only a parent, so its `defName` doesn't count; a `SongDef` and a `ScatterableDef` without one are named from their `clipPath` and `texturePath`, as the game names them. |
| `Patches/**/*.xml` | The root is `<Patch>`, holding `<Operation>` elements with a `Class`, and there is no `<!DOCTYPE>`. |
| `Languages/<language>/Keyed/*.xml` | The root is `<LanguageData>`, and each key holds text, isn't empty and is given only once across the language's files. The text's grammar is something the game can read: balanced braces, an argument as `{PAWN}` or `{PAWN_definite}`, a choice as `{COUNT_multiple ? times : time}`, or a function as `{lookup: ...}`. The game reads a name with any spaces in it, so `{ PAWN }`, `{PAWN_definite }` and `{ lookup: ...}` name nothing, and a function needs its `:` right after its name; spaces before a choice's `?` are fine. A gender choice gives 2 or 3 options and a `multiple` or `humanlike` one gives 2. A `{` inside braces is read only in a choice's options or a function's arguments, and `{{` shows a brace as text. A translation has only keys English has, and the same arguments, compared by name: `{PAWN_nameDef}` in French matches `{PAWN_definite}` in English. A translation with no English to follow is a problem too. |
| `Languages/<language>/DefInjected/**/*.xml` | The root is `<LanguageData>`, and each entry is given once and isn't empty. A list holds `<li>` items. The older form, `<rep><path>...</path><trans>...</trans></rep>`, is read too, and an entry ending `.slateRef` may hold XML, as the game allows. |

**The version.** About.xml's `<modVersion>`, Manifest.xml's `<version>` and the `<Version>` of each `--version-file` must be the same. If some of them give a version, every one must.

## What it doesn't check

It doesn't know what a Def's fields mean, only the shape the game expects of the files. It doesn't check what the game builds as it loads (a Def's parent, a patch's XPath, the Defs the game makes itself) or whether a `DefInjected` key names a real Def. Only the game knows those, so load the mod in the game, with developer mode on, and read the log. The rules are those of RimWorld 1.7. Where the game only logs a warning, as for a missing `<packageId>` or a dependency with no link, the check reports a problem, and it asks a little more than the game in places, such as an empty `<url>` or `<description>`, so that the mod list, the Workshop page and mod managers have what they need.

A mod's own rules are in the release check's settings, `release.toml`, not here: its package ID and identifier, the declarations reviewed, the files it ships and the keys its code uses. See [RELEASE.md](RELEASE.md).

## Using it in another mod

1. Copy `xmlcheck.py` and `test_xmlcheck.py` into the repository, for example into `Tools/`.
2. Run `python3 -m unittest discover -s Tools` to check that both run there.
3. Run `python3 Tools/xmlcheck.py` from the repository root and fix what it reports, or ask why if it seems wrong. Tried on 46 mods from the Steam Workshop, it found a malformed translation, keys that translations named but English didn't, translations that dropped an argument, translation entries given twice, empty descriptions, and URLs that read `none`. On the game's own Defs and translations, it finds only two keys that are given twice.

To run it on every push and pull request on GitHub, add `.github/workflows/xml.yml`:

```yaml
name: XML
on: [push, pull_request]
jobs:
  xml:
    runs-on: ubuntu-latest
    steps:
      - uses: actions/checkout@v4
      - run: python3 Tools/xmlcheck.py
```

GitHub's Ubuntu runners have Python 3 and git, which is all it needs. A problem fails the job, and the log lists each one with its path and line. Old Wounds' own workflow, [`.github/workflows/xml.yml`](../../.github/workflows/xml.yml), also runs the check's tests and compares the project's version.

To run it before every commit instead, add it to `.git/hooks/pre-commit`. Note that it checks the files as they are on disk, staged or not.
