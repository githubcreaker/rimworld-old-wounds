"""Tests of xmlcheck.py, each on a mod written for it in a folder of its own. Copy this file with xmlcheck.py.

python3 -m unittest discover -s <the folder holding both>
"""

import contextlib
import io
import os
import subprocess
import sys
import tempfile
import unittest
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
import xmlcheck

ABOUT = """<?xml version="1.0" encoding="utf-8"?>
<ModMetaData>
  <name>Example</name>
  <author>Someone</author>
  <packageId>someone.example</packageId>
  <modVersion>1.2.3</modVersion>
  <supportedVersions>
    <li>1.7</li>
  </supportedVersions>
  <modDependencies>
    <li>
      <packageId>brrainz.harmony</packageId>
      <displayName>Harmony</displayName>
      <steamWorkshopUrl>steam://url/CommunityFilePage/2009463077</steamWorkshopUrl>
    </li>
  </modDependencies>
  <loadAfter>
    <li>brrainz.harmony</li>
  </loadAfter>
  <description>An example.</description>
</ModMetaData>
"""
MANIFEST = """<Manifest>
  <identifier>Example</identifier>
  <version>1.2.3</version>
  <manifestUri>https://example.com/Manifest.xml</manifestUri>
</Manifest>
"""
KEYED = """<LanguageData>
  <Example.Hello>Hello, {NAME}.</Example.Hello>
  <Example.Count>{COUNT} {COUNT_multiple ? times : time}, by {PAWN_definite}</Example.Count>
</LanguageData>
"""


class Base(unittest.TestCase):
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory()
        self.root = Path(self.temp.name)

    def tearDown(self):
        self.temp.cleanup()

    def write(self, files):
        for path, text in files.items():
            target = self.root / path
            target.parent.mkdir(parents=True, exist_ok=True)
            target.write_bytes(text if isinstance(text, bytes) else text.encode())

    def mod(self, **changes):
        files = {
            "Mod/About/About.xml": ABOUT,
            "Mod/About/Manifest.xml": MANIFEST,
            "Mod/1.7/Assemblies/Example.dll": b"MZ",
            "Mod/Languages/English/Keyed/Example.xml": KEYED,
        }
        files.update(changes)
        self.write({p: t for p, t in files.items() if t is not None})

    def problems(self, **options):
        return [f"{p}:{n}: {m}" for p, n, m in xmlcheck.check(self.root, **options)]

    def about(self, old, new):
        self.assertIn(old, ABOUT)
        self.mod(**{"Mod/About/About.xml": ABOUT.replace(old, new)})
        return self.problems()


class Files(Base):
    def test_a_good_mod(self):
        self.mod()
        self.assertEqual(self.problems(), [])

    def test_any_xml_file_not_well_formed(self):
        self.mod(**{"Docs/notes.xml": "<a>\n<b></a>\n"})
        self.assertEqual(
            self.problems(),
            ["Docs/notes.xml:2: not well-formed XML: mismatched tag, column 6"],
        )

    def test_project_files_and_stylesheets(self):
        self.write(
            {
                "a.csproj": "<Projekt/>",
                "b.xsl": "<xsl:stylesheet xmlns:xsl='http://www.w3.org/1999/XSL/Transform'/>",
                "c.xsl": "<html/>",
            }
        )
        self.assertEqual(
            self.problems(),
            [
                "a.csproj:1: the root is <Projekt>, not <Project>",
                "c.xsl:1: the root is <html>, not an XSL stylesheet",
            ],
        )

    def test_another_encoding(self):
        self.mod(
            **{
                "Mod/Languages/English/Keyed/Other.xml": '<?xml version="1.0" encoding="ISO-8859-1"?>\n<LanguageData/>'.encode(
                    "latin-1"
                )
            }
        )
        self.assertEqual(
            self.problems(),
            [
                "Mod/Languages/English/Keyed/Other.xml:1: the encoding is ISO-8859-1, not UTF-8 as the game reads it"
            ],
        )

    def test_only_the_paths_given(self):
        self.mod(**{"Docs/notes.xml": "<a>"})
        self.assertEqual(self.problems(paths=["Mod"]), [])

    def test_files_git_ignores_are_left_out(self):
        self.mod(**{".gitignore": "ignored/\n", "ignored/x.xml": "<a>"})
        subprocess.run(["git", "init", "--quiet", str(self.root)], check=True)
        self.assertEqual(self.problems(), [])


class About(Base):
    def test_missing_elements(self):
        self.mod(**{"Mod/About/About.xml": "<ModMetaData><name>X</name></ModMetaData>"})
        self.assertEqual(
            self.problems(),
            [
                "Mod/About/About.xml:1: <author> or <authors> is missing",
                "Mod/About/About.xml:1: <description> is missing",
                "Mod/About/About.xml:1: <packageId> is missing",
                "Mod/About/About.xml:1: <supportedVersions> is missing",
                "Mod/About/About.xml:1: the version, 1.2.3, isn't given in About/About.xml <modVersion>",
            ],
        )

    def test_an_unknown_an_obsolete_and_a_repeated_element(self):
        problems = self.about(
            "<description>An example.</description>",
            "<description>A.</description><descripton/><targetVersion>1.7</targetVersion><name>Y</name>",
        )
        self.assertEqual(
            problems,
            [
                "Mod/About/About.xml:20: <ModMetaData> has an element <descripton> it doesn't take",
                "Mod/About/About.xml:20: <name> is given more than once",
                "Mod/About/About.xml:20: <targetVersion> is obsolete: the game ignores it: use <supportedVersions>",
            ],
        )

    def test_package_ids(self):
        for bad in (
            "someone",
            "someone..example",
            ".someone.example",
            "someone.example.",
            "some one.example",
            "a" * 61 + ".b",
            "someone.ludeon",
        ):
            with self.subTest(bad):
                problems = self.about(
                    "<packageId>someone.example</packageId>",
                    f"<packageId>{bad}</packageId>",
                )
                self.assertEqual(len(problems), 1, problems)
                self.assertIn("Mod/About/About.xml:5: the package ID", problems[0])

    def test_lists(self):
        problems = self.about(
            "<li>brrainz.harmony</li>\n  </loadAfter>",
            "<li>brrainz.harmony</li><li>Brrainz.Harmony</li><li/><li>Biotech</li><mod>x.y</mod>\n  </loadAfter>",
        )
        self.assertEqual(
            problems,
            [
                "Mod/About/About.xml:18: 'Biotech' in <loadAfter> isn't a package ID the game takes",
                "Mod/About/About.xml:18: <loadAfter> holds <mod>, not <li>",
                "Mod/About/About.xml:18: Brrainz.Harmony is given twice in <loadAfter>",
                "Mod/About/About.xml:18: an empty <li> in <loadAfter>",
            ],
        )

    def test_supported_versions(self):
        problems = self.about(
            "<li>1.7</li>", "<li>1.7</li><li>1.7.5028</li><li>1.7</li>"
        )
        self.assertEqual(
            problems,
            [
                "Mod/About/About.xml:8: 1.7 is given twice in <supportedVersions>",
                "Mod/About/About.xml:8: the version '1.7.5028' isn't the game's major.minor, as 1.6",
            ],
        )

    def test_a_version_folder_not_supported(self):
        self.mod(**{"Mod/1.6/Assemblies/Example.dll": b"MZ"})
        self.assertEqual(
            self.problems(),
            [
                "Mod/About/About.xml:7: the mod has a folder 1.6, a version <supportedVersions> doesn't list"
            ],
        )

    def test_dependencies(self):
        dependency = "<li><packageId>other.mod</packageId><displayName>Other</displayName><downloadUrl>https://example.com</downloadUrl></li>"
        problems = self.about(
            "  </modDependencies>",
            f"    {dependency}{dependency}<li><packageId>bad</packageId><downloadUrl>ftp://x</downloadUrl></li><li><displayName>X</displayName><url>y</url></li><li><packageId>someone.example</packageId><displayName>Me</displayName><steamWorkshopUrl>steam://x</steamWorkshopUrl></li>\n  </modDependencies>",
        )
        self.assertEqual(
            problems,
            [
                "Mod/About/About.xml:16: <downloadUrl> isn't a web address",
                "Mod/About/About.xml:16: <li> has an element <url> it doesn't take",
                "Mod/About/About.xml:16: a dependency without a <packageId>",
                "Mod/About/About.xml:16: the dependency  has neither <downloadUrl> nor <steamWorkshopUrl>",
                "Mod/About/About.xml:16: the dependency 'bad' isn't a package ID the game takes",
                "Mod/About/About.xml:16: the dependency bad has no <displayName>",
                "Mod/About/About.xml:16: the dependency other.mod is given twice",
                "Mod/About/About.xml:16: the mod depends on itself",
            ],
        )

    def test_contradictions(self):
        problems = self.about(
            "<description>",
            "<loadBefore><li>brrainz.harmony</li><li>someone.example</li></loadBefore><incompatibleWith><li>brrainz.harmony</li></incompatibleWith><description>",
        )
        self.assertEqual(
            problems,
            [
                "Mod/About/About.xml:20: <loadBefore> names this mod itself",
                "Mod/About/About.xml:20: brrainz.harmony is in <incompatibleWith> and also needed or ordered against",
                "Mod/About/About.xml:20: brrainz.harmony is in both <loadBefore> and <loadAfter>",
            ],
        )

    def test_by_version(self):
        problems = self.about(
            "<description>",
            "<descriptionsByVersion><v1.7>For 1.7.</v1.7><v1.6/><v1.7>Again</v1.7><version>x</version></descriptionsByVersion>"
            "<loadAfterByVersion><v1.7><li>bad</li></v1.7></loadAfterByVersion><description>",
        )
        self.assertEqual(
            problems,
            [
                "Mod/About/About.xml:20: 'bad' in <v1.7> isn't a package ID the game takes",
                "Mod/About/About.xml:20: <descriptionsByVersion> holds <version>, not a version as <v1.6>",
                "Mod/About/About.xml:20: <v1.6> is empty",
                "Mod/About/About.xml:20: <v1.7> is given twice in <descriptionsByVersion>",
            ],
        )

    def test_lists_as_the_game_reads_them_for_a_version(self):
        # An entry for the version the game runs takes the plain list's place, so its contradictions are the
        # version's own.
        problems = self.about(
            "<description>",
            "<incompatibleWithByVersion><v1.7><li>brrainz.harmony</li></v1.7></incompatibleWithByVersion>"
            "<loadBeforeByVersion><v1.7><li>brrainz.harmony</li></v1.7></loadBeforeByVersion><description>",
        )
        self.assertEqual(
            problems,
            [
                (
                    "Mod/About/About.xml:20: brrainz.harmony is in <incompatibleWith> and also needed or ordered"
                    " against, for 1.7"
                ),
                "Mod/About/About.xml:20: brrainz.harmony is in both <loadBefore> and <loadAfter>, for 1.7",
            ],
        )  # fmt: skip
        # An empty entry takes its place too, and one marked IsNull doesn't.
        conflict = "<incompatibleWith><li>brrainz.harmony</li></incompatibleWith>"
        self.assertEqual(
            self.about(
                "<description>",
                conflict + "<incompatibleWithByVersion><v1.7 /></incompatibleWithByVersion><description>",
            ),
            [],
        )  # fmt: skip
        self.assertEqual(
            self.about(
                "<description>",
                conflict + '<incompatibleWithByVersion><v1.7 IsNull="true" /></incompatibleWithByVersion><description>',
            ),
            ["Mod/About/About.xml:20: brrainz.harmony is in <incompatibleWith> and also needed or ordered against"],
        )  # fmt: skip
        # Marked IsNull, the whole element is ignored, and the plain lists don't conflict.
        self.assertEqual(
            self.about(
                "<description>",
                '<loadBeforeByVersion IsNull="true"><v1.7><li>brrainz.harmony</li></v1.7></loadBeforeByVersion><description>',
            ),
            [],
        )  # fmt: skip

    def test_a_description_for_a_version(self):
        self.assertEqual(
            self.about("<description>", "<descriptionsByVersion><v1.7>For 1.7.</v1.7></descriptionsByVersion><description>"),
            [],
        )  # fmt: skip

    def test_a_dependency_for_a_version_read_by_its_package_id(self):
        problems = self.about(
            "<description>",
            "<modDependenciesByVersion>\n    <v1.7>\n      <li>\n        <packageId>someone.example</packageId>\n"
            "        <displayName>Example</displayName>\n      </li>\n    </v1.7>\n  </modDependenciesByVersion>\n"
            "  <description>",
        )  # fmt: skip
        self.assertEqual(
            problems,
            [
                "Mod/About/About.xml:22: the dependency someone.example has neither <downloadUrl> nor <steamWorkshopUrl>",
                "Mod/About/About.xml:22: the mod depends on itself",
            ],
        )  # fmt: skip

    def test_an_empty_list_of_authors(self):
        self.assertEqual(
            self.about("<author>Someone</author>", "<authors/>"),
            ["Mod/About/About.xml:4: <authors> lists no author"],
        )
        self.assertEqual(self.about("<author>Someone</author>", "<authors><li>Someone</li></authors>"), [])  # fmt: skip

    def test_empty_text_and_a_bad_url(self):
        problems = self.about(
            "<description>An example.</description>", "<description/><url>none</url>"
        )
        self.assertEqual(
            problems,
            [
                "Mod/About/About.xml:20: <description> is empty",
                "Mod/About/About.xml:20: <url> isn't a web address: 'none'",
            ],
        )


class Versions(Base):
    def test_manifest(self):
        self.mod(
            **{
                "Mod/About/Manifest.xml": "<Manifest><identifier/><version>1.2.3</version><manifestUri>none</manifestUri><dependencies><li/></dependencies><other/></Manifest>"
            }
        )
        self.assertEqual(
            self.problems(),
            [
                "Mod/About/Manifest.xml:1: <Manifest> has an element <other> it doesn't take",
                "Mod/About/Manifest.xml:1: <identifier> is missing or empty",
                "Mod/About/Manifest.xml:1: <manifestUri> isn't a web address",
                "Mod/About/Manifest.xml:1: an empty <li> in <dependencies>",
            ],
        )

    def test_a_version_bumped_in_one_place(self):
        self.mod(**{"Mod/About/Manifest.xml": MANIFEST.replace("1.2.3", "1.2.4")})
        self.assertEqual(
            self.problems(),
            [
                "Mod/About/About.xml:1: the version differs: About/About.xml <modVersion>: 1.2.3; About/Manifest.xml <version>: 1.2.4"
            ],
        )

    def test_a_project_file_s_version(self):
        self.mod(
            **{
                "Example.csproj": "<Project><PropertyGroup><Version>1.2.4</Version></PropertyGroup></Project>"
            }
        )
        self.assertEqual(
            self.problems(version_files=["Example.csproj"]),
            [
                "Mod/About/About.xml:1: the version differs: About/About.xml <modVersion>: 1.2.3; About/Manifest.xml <version>: 1.2.3; Example.csproj <Version>: 1.2.4"
            ],
        )
        self.write(
            {
                "Example.csproj": "<Project><PropertyGroup><Version>1.2.3</Version><Version>1.2.3</Version></PropertyGroup></Project>"
            }
        )
        self.assertEqual(
            self.problems(version_files=["Example.csproj"])[0],
            "Example.csproj:1: <Version> is given 2 times, not once",
        )

    def test_which_mod_the_versions_are(self):
        self.mod(
            **{
                "Tests/Helper/About/About.xml": ABOUT.replace(
                    "someone.example", "someone.helper"
                ).replace("<modVersion>1.2.3</modVersion>", ""),
                "Example.csproj": "<Project><Version>1.2.3</Version></Project>",
            }
        )
        with self.assertRaises(ValueError):
            self.problems(version_files=["Example.csproj"])
        self.assertEqual(self.problems(mod="Mod", version_files=["Example.csproj"]), [])


class Translations(Base):
    def test_keys_twice_empty_or_holding_elements(self):
        self.mod(
            **{
                "Mod/Languages/English/Keyed/More.xml": "<LanguageData>\n<Example.Hello>Again</Example.Hello>\n<Example.Empty> </Example.Empty>\n<Example.Nested><li>x</li></Example.Nested>\n</LanguageData>"
            }
        )
        self.assertEqual(
            self.problems(),
            [
                "Mod/Languages/English/Keyed/More.xml:2: Example.Hello is given twice, first in Mod/Languages/English/Keyed/Example.xml:2",
                "Mod/Languages/English/Keyed/More.xml:3: Example.Empty is empty",
                "Mod/Languages/English/Keyed/More.xml:4: Example.Nested holds elements, not text",
            ],
        )

    def test_grammar(self):
        self.assertEqual(
            xmlcheck.grammar_problems(
                "{A} {B_definite} {C_x ? {C} hits : one hit} {lookup: {D}; x} {0}"
            ),
            [],
        )
        self.assertEqual(
            xmlcheck.grammar_problems("{A {} } {B ? yes} {two words} x}"),
            [
                "a } with no { before it",
                "an empty {}",
                "{A {} } isn't an argument, a choice or a function",
                "{B ? yes} has a ? with no : after it",
                "{two words} isn't an argument, a choice or a function",
            ],
        )
        self.assertEqual(xmlcheck.grammar_problems("{A"), ["a { that isn't closed"])
        self.assertEqual(
            xmlcheck.arguments("{A} {B_definite} {C_x ? {D} : e} {lookup: {E}}"),
            {"A", "B", "C", "D", "E"},
        )

    def test_another_language(self):
        french = "<LanguageData>\n<Example.Hello>Bonjour, {NAME_definite}.</Example.Hello>\n<Example.Count>{COUNTS} fois</Example.Count>\n<Example.Gone>x</Example.Gone>\n</LanguageData>"
        self.mod(**{"Mod/Languages/French/Keyed/Example.xml": french})
        self.assertEqual(
            self.problems(),
            [
                "Mod/Languages/French/Keyed/Example.xml:3: Example.Count leaves out English's arguments: COUNT, PAWN",
                "Mod/Languages/French/Keyed/Example.xml:3: Example.Count uses arguments English doesn't: COUNTS",
                "Mod/Languages/French/Keyed/Example.xml:4: Example.Gone isn't an English key",
            ],
        )

    def test_a_translation_without_english(self):
        self.mod(
            **{
                "Mod/Languages/English/Keyed/Example.xml": None,
                "Mod/1.7/Languages/French/Keyed/Example.xml": KEYED,
            }
        )
        self.assertEqual(
            self.problems(),
            [
                "Mod/1.7/Languages/French/Keyed/Example.xml:2: a French translation with no English to follow"
            ],
        )

    def test_english_at_the_top_counts_for_a_version_folder(self):
        french = "<LanguageData><Example.Hello>Bonjour, {NAME}.</Example.Hello></LanguageData>"
        self.mod(
            **{
                "Mod/1.7/Languages/French/Keyed/Example.xml": french,
                "Mod/1.7/Languages/German/Keyed/Empty.xml": "<LanguageData/>",
            }
        )
        self.assertEqual(self.problems(), [])

    def test_every_language_without_english(self):
        self.mod(
            **{
                "Mod/Languages/English/Keyed/Example.xml": None,
                "Mod/Languages/French/Keyed/A.xml": KEYED,
                "Mod/Languages/German/Keyed/A.xml": KEYED,
            }
        )
        self.assertEqual(
            self.problems(),
            [
                "Mod/Languages/French/Keyed/A.xml:2: a French translation with no English to follow",
                "Mod/Languages/German/Keyed/A.xml:2: a German translation with no English to follow",
            ],
        )

    def test_def_injected(self):
        injected = "<LanguageData>\n<Thing.label>chose</Thing.label>\n<Thing.label>encore</Thing.label>\n<Thing.empty></Thing.empty>\n<Thing.rules><li>a</li><x>b</x></Thing.rules>\n</LanguageData>"
        self.mod(**{"Mod/Languages/French/DefInjected/ThingDef/Things.xml": injected})
        self.assertEqual(
            self.problems(),
            [
                "Mod/Languages/French/DefInjected/ThingDef/Things.xml:3: Thing.label is given twice, first in Mod/Languages/French/DefInjected/ThingDef/Things.xml:2",
                "Mod/Languages/French/DefInjected/ThingDef/Things.xml:4: Thing.empty is empty",
                "Mod/Languages/French/DefInjected/ThingDef/Things.xml:5: Thing.rules holds <x>, not <li>",
            ],
        )


class DefsAndPatches(Base):
    def test_defs(self):
        defs = "<Defs>\n<ThingDef><defName>A</defName></ThingDef>\n<ThingDef><defName>A</defName></ThingDef>\n<ThingDef Name='Base' Abstract='True'/>\n<ThingDef/>\n<HediffDef><defName>A</defName></HediffDef>\n</Defs>"
        self.mod(
            **{
                "Mod/1.7/Defs/Things.xml": defs,
                "Mod/1.6/Defs/Things.xml": "<Defs><ThingDef><defName>A</defName></ThingDef></Defs>",
            }
        )
        self.assertEqual(
            self.problems(),
            [
                "Mod/1.7/Defs/Things.xml:3: the ThingDef A is defined twice, first in Mod/1.7/Defs/Things.xml:2",
                "Mod/1.7/Defs/Things.xml:5: a <ThingDef> with no <defName>, and not Abstract",
                "Mod/About/About.xml:7: the mod has a folder 1.6, a version <supportedVersions> doesn't list",
            ],
        )

    def test_patches(self):
        patch = "<Patch>\n<Operation Class='PatchOperationAdd'/>\n<Operation/>\n<Add/>\n</Patch>"
        self.mod(**{"Mod/Patches/P.xml": patch, "Mod/Defs/D.xml": "<Patch/>"})
        self.assertEqual(
            self.problems(),
            [
                "Mod/Defs/D.xml:1: the root is <Patch>, not <Defs>",
                "Mod/Patches/P.xml:3: an <Operation> with no Class",
                "Mod/Patches/P.xml:4: <Patch> holds <Add>, not <Operation>",
            ],
        )

    def test_load_folders(self):
        folders = "<loadFolders>\n<v1.7><li>/</li><li>1.7</li><li>Missing</li></v1.7>\n<v1.6><li>1.6</li></v1.6>\n<latest/>\n</loadFolders>"
        self.mod(
            **{"Mod/LoadFolders.xml": folders, "Mod/1.6/Assemblies/Example.dll": b"MZ"}
        )
        self.assertEqual(
            self.problems(),
            [
                "Mod/LoadFolders.xml:2: the folder 'Missing' isn't in the mod",
                "Mod/LoadFolders.xml:4: <latest> isn't a version, as <v1.6>, or <default>",
            ],
        )


class CommandLine(Base):
    def run_main(self, *args):
        out, err = io.StringIO(), io.StringIO()
        here = os.getcwd()
        os.chdir(self.root)
        try:
            with contextlib.redirect_stdout(out), contextlib.redirect_stderr(err):
                status = xmlcheck.main(list(args))
        finally:
            os.chdir(here)
        return status, out.getvalue(), err.getvalue()

    def test_problems_exit_1_one_a_line(self):
        self.mod(**{"Docs/a.xml": "<a>"})
        self.assertEqual(
            self.run_main(),
            (
                1,
                "Docs/a.xml:1: not well-formed XML: no element found, column 4\n",
                "xmlcheck: 1 problem(s)\n",
            ),
        )

    def test_a_clean_repository_exits_0(self):
        self.mod()
        self.write({"Example.csproj": "<Project><Version>1.2.3</Version></Project>"})
        self.assertEqual(
            self.run_main("--version-file", "Example.csproj"),
            (0, "", "xmlcheck: 0 problem(s)\n"),
        )

    def test_a_version_file_named_either_way(self):
        # The review's case: the project's version differs, and only the project is named, with --version-file
        # absolute. The paths are read from the root whichever way they are given, --mod's too.
        self.mod()
        self.write({"Example.csproj": "<Project><Version>1.2.4</Version></Project>"})
        absolute = str(self.root.resolve() / "Example.csproj")
        line = (
            "Mod/About/About.xml:1: the version differs: About/About.xml <modVersion>: 1.2.3;"
            " About/Manifest.xml <version>: 1.2.3; Example.csproj <Version>: 1.2.4\n"
        )
        for selected, version_file in (
            ("Example.csproj", absolute),
            (absolute, "./Example.csproj"),
            ("Example.csproj", "Example.csproj"),
        ):
            with self.subTest(selected=selected, version_file=version_file):
                status, out, _ = self.run_main(
                    selected,
                    "--version-file",
                    version_file,
                    "--mod",
                    str(self.root / "Mod"),
                )
                self.assertEqual((status, out), (1, line))

    def test_a_selection_checks_its_files_with_the_rest_of_the_mod(self):
        # A key given twice in one translation file, found whichever way the file is named.
        twice = KEYED.replace(
            "</LanguageData>",
            "  <Example.Hello>Again.</Example.Hello>\n</LanguageData>",
        )
        self.mod(**{"Mod/Languages/English/Keyed/Example.xml": twice})
        line = (
            "Mod/Languages/English/Keyed/Example.xml:4: Example.Hello is given twice, first in"
            " Mod/Languages/English/Keyed/Example.xml:2"
        )
        for args in ((), ("Mod",), ("Mod/Languages",), ("Mod/Languages/English/Keyed/Example.xml",), (".",),
                     ("./Mod/",), (str(self.root.resolve() / "Mod"),)):  # fmt: skip
            with self.subTest(args):
                status, out, _ = self.run_main(*args)
                self.assertEqual((status, out), (1, line + "\n"))
        # Problems outside the selection aren't reported.
        self.assertEqual(self.run_main("Mod/About")[:2], (0, ""))

    def test_a_problem_across_files_under_each_of_them(self):
        keyed, defs = (
            "Mod/Languages/English/Keyed/",
            "<Defs>\n  <ThingDef><defName>Twice</defName></ThingDef>\n</Defs>\n",
        )
        self.mod(**{
            keyed + "A.xml": "<LanguageData>\n  <Example.Twice>One.</Example.Twice>\n</LanguageData>\n",
            keyed + "B.xml": "<LanguageData>\n  <Example.Twice>Two.</Example.Twice>\n</LanguageData>\n",
            "Mod/About/Manifest.xml": MANIFEST.replace("1.2.3", "1.2.4"),
            "Mod/Defs/A.xml": defs,
            "Mod/Defs/B.xml": defs,
            "Mod/Languages/French/Keyed/Example.xml": "<LanguageData>\n  <Example.Hello>Bonjour.</Example.Hello>\n</LanguageData>\n",
            "Mod/1.5/Defs/Other.xml": "<Defs/>\n",
        })  # fmt: skip
        cases = {
            "Example.Twice is given twice": [keyed + "A.xml", keyed + "B.xml"],
            "the version differs": ["Mod/About/Manifest.xml", "Mod/About/About.xml"],
            "the ThingDef Twice is defined twice": ["Mod/Defs/A.xml", "Mod/Defs/B.xml"],
            "Example.Hello leaves out English's arguments": [keyed + "Example.xml", "Mod/Languages/French"],
            "the mod has a folder 1.5": ["Mod/1.5/Defs/Other.xml", "Mod/About/About.xml"],
        }  # fmt: skip
        for problem, paths in cases.items():
            for path in paths:
                with self.subTest(problem=problem, path=path):
                    found = self.problems(paths=[path])
                    self.assertTrue(any(problem in p for p in found), found)
        self.assertEqual(self.problems(paths=["Mod/Defs/A.xml"]), [line for line in self.problems() if "ThingDef" in line])  # fmt: skip

    def test_a_path_that_isn_t_there_or_is_outside(self):
        self.mod()
        for given, message in (
            ("Mdo", "Mdo doesn't exist"),
            ("..", "is outside"),
        ):
            with self.subTest(given):
                status, out, err = self.run_main(given)
                self.assertEqual((status, out), (2, ""))
                self.assertIn(message, err)


if __name__ == "__main__":
    unittest.main()
