# Checking a mod's XML

`xmlcheck.py` checks the XML of a RimWorld mod's repository without the game: every XML file must be well-formed, and each mod folder's files must be what the game expects where they are. It is one file and needs only Python 3.9 or later, which Apple's Command Line Tools for Xcode include, so it runs the same on your Mac and on GitHub Actions. The release check, `release.py`, runs it first ([RELEASE.md](RELEASE.md)). Nothing in it is specific to Old Wounds, so you can copy it into another mod's repository as it is.

## Running it

From the repository root:

```bash
python3 Tests/Release/xmlcheck.py
```

It prints one problem per line, as `path:line: message`, then a count on stderr. It exits 1 if there are any problems, 2 on a wrong argument, and 0 otherwise. Name files or folders to see only their problems: `python3 Tests/Release/xmlcheck.py "Old Wounds"`. Every file is still read, so a file is checked with the rest of its mod, and a problem that involves several files, such as a key given twice in two translation files, a Def defined twice or a version that differs between About.xml and Manifest.xml, is reported whichever of them is named. A path that doesn't exist, lies outside the repository or holds no file the check reads is a wrong argument.

To check the version in a C# project file too, name the file, and name the mod folder it belongs to if the repository has more than one folder with `About/About.xml`, as this one does with the test mods:

```bash
python3 Tests/Release/xmlcheck.py --mod "Old Wounds" --version-file Source/OldWounds/OldWounds.csproj
```

## What it checks

It reads the files git lists, committed or not, except those git ignores. Outside a git repository it reads every file under the current folder, except hidden folders and `bin` and `obj`.

**Every XML file.** Files ending in `.xml`, `.xsl`, `.xslt`, `.csproj`, `.props`, `.targets`, `.resx` and `.nuspec` must be well-formed. The problem names the line and column. A declared encoding other than UTF-8 is a problem, as the game reads UTF-8. Project files must have a `<Project>` root, and stylesheets an XSL one.

**Each mod.** A mod is any folder holding `About/About.xml`, the repository root included. Its files are checked by where they are, as the game reads them. `Defs`, `Patches` and `Languages` count both at the mod's top and in a version folder, such as `1.6/Defs`.

| File | Checks |
| --- | --- |
| `About/About.xml` | The root is `<ModMetaData>`. The elements are those the game reads, each given once, and `<targetVersion>` is flagged as obsolete. `<name>`, `<packageId>`, `<description>`, `<supportedVersions>` and `<author>` or `<authors>` are there and not empty, and `<authors>` lists at least one author. The package ID is one the game takes and doesn't contain "Ludeon". Each supported version is major.minor, as `1.7`. Every version folder, such as `1.6/`, is a supported version, unless `LoadFolders.xml` picks the folders. Lists hold only `<li>` items, none empty or given twice. Load-order and incompatibility lists hold valid package IDs. Each dependency has a valid `<packageId>`, a `<displayName>`, and a `<downloadUrl>` or `<steamWorkshopUrl>`, unless it is Ludeon's. No list names the mod itself. No mod is both needed and incompatible, or listed both before and after, for any supported version, with the lists as the game reads them for that version: a `...ByVersion` element's entry for the version, even an empty one, takes the plain list's place, unless it is marked `IsNull="true"`. The `...ByVersion` elements hold `<v1.6>`-style children, each version once. `<url>` is a web address. |
| `About/Manifest.xml` | The root is `<Manifest>`, with known elements only, each given once. `<identifier>` and `<version>` are there and not empty. The addresses are web addresses. Lists hold `<li>` items. Mod managers read this file, not the game. |
| `LoadFolders.xml` | The root is `<loadFolders>`. Its children are versions, as `<v1.6>`, or `<default>`, and every folder they list exists. |
| `Defs/**/*.xml` | The root is `<Defs>`. Each Def has a `defName` unless it is `Abstract`, and no `defName` is given twice for one type of Def within one version folder. |
| `Patches/**/*.xml` | The root is `<Patch>`, holding `<Operation>` elements with a `Class`. |
| `Languages/<language>/Keyed/*.xml` | The root is `<LanguageData>`, and each key holds text, isn't empty and is given only once across the language's files. The text's grammar is something the game can read: balanced braces, an argument as `{PAWN}` or `{PAWN_definite}`, a choice as `{COUNT_multiple ? times : time}`, or a function as `{lookup: ...}`. A translation has only keys English has, and the same arguments, compared by name: `{PAWN_nameDef}` in French matches `{PAWN_definite}` in English. A translation with no English to follow is a problem too. |
| `Languages/<language>/DefInjected/**/*.xml` | The root is `<LanguageData>`, and each entry is given once and isn't empty. A list holds `<li>` items. |

**The version.** About.xml's `<modVersion>`, Manifest.xml's `<version>` and the `<Version>` of each `--version-file` must be the same. If some of them give a version, every one must.

## What it doesn't check

It doesn't know what a Def's fields mean, only the shape the game expects of the files. It doesn't check what the game builds as it loads (a Def's parent, a patch's XPath, the Defs the game makes itself) or whether a `DefInjected` key names a real Def. Only the game knows those, so load the mod in the game, with developer mode on, and read the log. The rules are those of RimWorld 1.7. Where the game only logs a warning, as for a missing `<packageId>` or a dependency with no link, the check reports a problem, and it asks a little more than the game in places, such as an empty `<url>` or `<description>`, so that the mod list, the Workshop page and mod managers have what they need.

A mod's own rules are in the release check's settings, `release.toml`, not here: its package ID and identifier, the declarations reviewed, the files it ships and the keys its code uses. See [RELEASE.md](RELEASE.md).

## Using it in another mod

1. Copy `xmlcheck.py` and `test_xmlcheck.py` into the repository, for example into `Tools/`.
2. Run `python3 -m unittest discover -s Tools` to check that both run there.
3. Run `python3 Tools/xmlcheck.py` from the repository root and fix what it reports, or ask why if it seems wrong. Tried on 46 mods from the Steam Workshop, it found a malformed translation, keys that translations named but English didn't, translations that dropped an argument, empty descriptions, and URLs that read `none`.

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
