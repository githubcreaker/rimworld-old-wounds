"""Tests for workshop.py, with neither Steam nor the game: a fake Steam library and folders made for each test stand in
for them. From the repository root: python3 -m unittest discover -s Tests/Release"""

import contextlib
import ctypes
import io
import itertools
import subprocess
import tempfile
import typing
import unittest
from pathlib import Path
from unittest import mock

import release
import workshop
from release import Failure

HERE = Path(__file__).resolve().parent

SETTINGS = """
[mod]
folder = "Example"
package = "Example"
package_id = "someone.Example"
files = ["About/About.xml"]

[tests]
runner = ["bash", "Tests/run.sh"]
scenarios = ["main"]
runner_mods = ["test.harness"]
base_mods = [
    { workshop_id = "2009463077", package_id = "brrainz.harmony", name = "Harmony" },
]
tested_mods = "Tests/tested-mods.tsv"

[tests.configs]
core = []
Royalty = ["Royalty"]

# The groups: this comment is the section's own.
[[tests.groups]]
name = "first"
configs = ["core"]
mods = [
    { workshop_id = "111", package_id = "Some.Mod", name = "Some Mod" },
]

[[tests.groups]]
name = "baseline"
configs = ["core", "Royalty"]

# Two mods, one needing the other.
[[tests.groups]]
name = "pair"
configs = ["core"]
mods = [
    { workshop_id = "111", package_id = "Some.Mod", name = "Some Mod" },
    { workshop_id = "222", package_id = "Other.Mod", name = "Other Mod" },
]

[[tests.groups]]
name = "last"
configs = ["Royalty"]
mods = [
    { workshop_id = "333", package_id = "Last.Mod", name = "Last Mod" },
]
"""

ACF = """"AppWorkshop"
{
\t"appid"\t\t"294100"
\t"WorkshopItemsInstalled"
\t{
\t\t"111"
\t\t{
\t\t\t"size"\t\t"10"
\t\t\t"timeupdated"\t\t"1765990500"
\t\t\t"manifest"\t\t"42"
\t\t}
\t\t"222"
\t\t{
\t\t\t"manifest"\t\t"7"
\t\t}
\t}
\t"WorkshopItemDetails"
\t{
\t\t"111"
\t\t{
\t\t\t"manifest"\t\t"42"
\t\t\t"timeupdated"\t\t"1765990500"
\t\t\t"latest_manifest"\t\t"43"
\t\t}
\t\t"222"
\t\t{
\t\t\t"latest_manifest"\t\t"7"
\t\t}
\t}
}
"""

GAME_ACF = """"AppState"
{
\t"appid"\t\t"294100"
\t"buildid"\t\t"27448281"
\t"LastUpdated"\t\t"1765916040"
}
"""


def about(package_id, version="1.0", dependencies="", by_version="", supported=()):
    versions = "".join(f"<li>{v}</li>" for v in supported)
    return (
        f"<?xml version='1.0' encoding='utf-8'?>\n<ModMetaData><name>{package_id} by name</name>"
        f"<packageId>{package_id}</packageId><modVersion>{version}</modVersion>"
        f"<supportedVersions>{versions}</supportedVersions>"
        f"<modDependencies>{dependencies}</modDependencies>{by_version}</ModMetaData>"
    )


def needs(package_id, url="", alternatives=(), name=None, download=True):
    """A dependency, with a Workshop link where url gives one, else a download link, which the game wants one of."""
    alt = "".join(f"<li>{a}</li>" for a in alternatives)
    alt = f"<alternativePackageIds>{alt}</alternativePackageIds>" if alt else ""
    if url:
        link = f"<steamWorkshopUrl>{url}</steamWorkshopUrl>"
    else:
        link = (
            f"<downloadUrl>https://example.com/{package_id}</downloadUrl>"
            if download
            else ""
        )
    name = f"{package_id} by name" if name is None else name
    return f"<li><packageId>{package_id}</packageId><displayName>{name}</displayName>{alt}{link}</li>"


def write(path, text):
    path = Path(path)
    path.parent.mkdir(parents=True, exist_ok=True)
    if isinstance(text, bytes):
        path.write_bytes(text)
    else:
        path.write_text(text, encoding="utf-8")
    return path


class Steamless(unittest.TestCase):
    """A Steam library, a game and a repository, in a folder of their own."""

    def setUp(self):
        folder = tempfile.TemporaryDirectory()
        self.addCleanup(folder.cleanup)
        self.dir = Path(folder.name).resolve()
        steamapps = self.dir / "steamapps"
        self.rimworld = steamapps / "common/RimWorld"
        write(self.rimworld / "RimWorld.app/Version.txt", "1.7.5041 rev1065\r\nmore\n")
        write(self.rimworld / "RimWorld.app/Contents/MacOS/Assembly-CSharp.dll", b"dll")
        write(steamapps / "appmanifest_294100.acf", GAME_ACF)
        self.workshop = steamapps / "workshop/content/294100"
        write(steamapps / "workshop/appworkshop_294100.acf", ACF)
        write(self.workshop / "111/About/About.xml", about("Some.Mod"))
        write(
            self.workshop / "222/About/About.xml",
            about("Other.Mod", "2.0", needs("Some.Mod")),
        )
        write(
            self.workshop / "2009463077/About/About.xml",
            about("brrainz.harmony", "3.0"),
        )
        self.place = workshop.places({"RIMWORLD_DIR": str(self.rimworld)})
        self.root = self.dir / "repo"
        self.proj = self.project(SETTINGS)

    def project(self, text):
        write(self.root / "Tests/Release/release.toml", text)
        return workshop.Project(
            self.root, "Tests/Release/release.toml", text, release.load_config(text)
        )

    def quiet(self):
        return contextlib.redirect_stdout(io.StringIO())

    def output(self, function, *args):
        out = io.StringIO()
        with contextlib.redirect_stdout(out):
            result = function(*args)
        return result, out.getvalue()


class Records(unittest.TestCase):
    def test_items(self):
        record = workshop.parse_vdf(ACF)
        self.assertEqual(
            workshop.item_record(record, "111"),
            workshop.ItemRecord("42", "1765990500", "43"),
        )
        self.assertEqual(
            workshop.item_record(record, "222"), workshop.ItemRecord("7", None, "7")
        )
        self.assertEqual(workshop.item_record(record, "333"), workshop.ItemRecord())
        self.assertEqual(workshop.item_record({}, "111"), workshop.ItemRecord())

    def test_escapes_and_repeated_keys(self):
        self.assertEqual(
            workshop.parse_vdf(r'"a" { "b" "x\"y\\z" "b" "2" }'), {"a": {"b": "2"}}
        )
        self.assertEqual(workshop.parse_vdf(r'"b" "x\"y\\z"'), {"b": 'x"y\\z'})

    def test_broken_records_tell_nothing(self):
        with self.assertRaises(ValueError):
            workshop.parse_vdf("}")
        with self.assertRaises(ValueError):
            workshop.parse_vdf("{")
        self.assertEqual(workshop.read_vdf("/nonexistent/record.acf"), {})

    def test_utc_time(self):
        self.assertEqual(workshop.utc_time("0"), "1970-01-01 00:00")
        self.assertEqual(workshop.utc_time("1765990500"), "2025-12-17 16:55")
        for nothing in ("", None, "-1", "12a"):
            self.assertEqual(workshop.utc_time(nothing), "")


class FolderSum(unittest.TestCase):
    PIPELINE = (
        'cd "$1" && find -L . -type f ! -name .DS_Store ! -path ./About/PublishedFileId.txt -print0 |'
        " LC_ALL=C sort -z | xargs -0 shasum -a 256 | shasum -a 256 | cut -d ' ' -f 1"
    )

    def test_matches_the_shell_pipeline(self):
        with tempfile.TemporaryDirectory() as d:
            mod = Path(d) / "mod"
            for name, data in {
                "About/About.xml": b"<ModMetaData/>",
                "About/PublishedFileId.txt": b"1",
                "Defs/PublishedFileId.txt": b"2",
                ".DS_Store": b"x",
                "Defs/.DS_Store": b"y",
                "Defs/a b.xml": b"<Defs/>",
                "Défs/ü.xml": b"u",
                "Textures/x.png": bytes(range(256)),
                "back\\slash.txt": b"b",
                "Z": b"",
                "a": b"lower case after upper",
            }.items():
                write(mod / name, data)
            write(Path(d) / "elsewhere/linked.txt", b"through a link")
            (mod / "Linked").symlink_to(Path(d) / "elsewhere")
            (mod / "file-link").symlink_to(mod / "Z")
            (mod / "broken").symlink_to(Path(d) / "nowhere")
            expected = subprocess.run(
                ["bash", "-c", self.PIPELINE, "_", str(mod)],
                check=True,
                capture_output=True,
                text=True,
            ).stdout.strip()
            self.assertRegex(expected, "^[0-9a-f]{64}$")
            self.assertEqual(workshop.folder_sum(mod), expected)
            (mod / "About/PublishedFileId.txt").write_bytes(b"another")
            self.assertEqual(workshop.folder_sum(mod), expected)
            (mod / "Z").write_bytes(b"changed")
            self.assertNotEqual(workshop.folder_sum(mod), expected)


class Lines(Steamless):
    def test_the_game(self):
        line, pending = workshop.game_line(self.place)
        self.assertEqual(
            line,
            (
                "ludeon.rimworld",
                "steam 294100",
                "1.7.5041 rev1065",
                "2025-12-16 20:14",
                "27448281",
                release.sha256(b"dll"),
            ),
        )
        self.assertFalse(pending)

    def test_a_game_outside_a_steam_library(self):
        place = workshop.places(
            {
                "RIMWORLD_DIR": str(self.dir / "elsewhere"),
                "WORKSHOP_DIR": str(self.workshop),
            }
        )
        self.assertIsNone(place.game_acf)
        self.assertEqual(
            place.workshop_acf, self.dir / "steamapps/workshop/appworkshop_294100.acf"
        )
        self.assertEqual(
            workshop.game_line(place)[0],
            ("ludeon.rimworld", "steam 294100", "", "", "", ""),
        )

    def test_a_workshop_item(self):
        line, pending = workshop.mod_line(self.place, "Some.Mod", self.workshop / "111")
        self.assertEqual(
            line,
            (
                "Some.Mod",
                "workshop 111",
                "1.0",
                "2025-12-17 16:55",
                "42",
                workshop.folder_sum(self.workshop / "111"),
            ),
        )
        self.assertTrue(
            pending, "Steam's record names a newer manifest than the one installed"
        )
        line, pending = workshop.mod_line(
            self.place, "Other.Mod", self.workshop / "222"
        )
        self.assertEqual(line[1:5], ("workshop 222", "2.0", "", "7"))
        self.assertFalse(pending)

    def test_through_a_link(self):
        (self.dir / "link").symlink_to(self.workshop / "111")
        line, _ = workshop.mod_line(self.place, "Some.Mod", self.dir / "link")
        self.assertEqual(line[1], "workshop 111")

    def test_a_folder_elsewhere(self):
        write(self.dir / "local/mod/About/About.xml", about("Local.Mod", "0.1\t"))
        line, pending = workshop.mod_line(
            self.place, "Local.Mod", self.dir / "local/mod/"
        )
        self.assertEqual(
            line[:5], ("Local.Mod", f"folder {self.dir / 'local/mod'}", "0.1", "", "")
        )
        self.assertFalse(pending)
        write(self.workshop / "444/inner/About/About.xml", about("Inner.Mod"))
        self.assertTrue(
            workshop.mod_line(self.place, "Inner.Mod", self.workshop / "444/inner")[0][
                1
            ].startswith("folder ")
        )

    def test_not_installed(self):
        line, pending = workshop.mod_line(self.place, "Gone.Mod", self.workshop / "555")
        self.assertEqual(line, ("Gone.Mod", "workshop 555", "", "", "", ""))
        self.assertFalse(pending)


class Status(unittest.TestCase):
    GAME = (
        "ludeon.rimworld",
        "steam 294100",
        "1.7.5041 rev1065",
        "2026-12-16 20:14",
        "27448281",
        "g" * 64,
    )
    MOD = ("Some.Mod", "workshop 111", "1.0", "2026-01-01 00:00", "42", "a" * 64)
    TESTED = (GAME, MOD)

    def status(self, line, pending=False, rows=TESTED):
        return workshop.mod_status(tuple(line), pending, rows, "tested.tsv")

    def changed(self, line, **fields):
        names = workshop.MOD_FIELDS
        return tuple(
            fields.get(name, value) for name, value in zip(names, line, strict=True)
        )

    def test_as_tested(self):
        self.assertEqual(
            self.status(self.changed(self.MOD, package_id="some.mod")), "as tested"
        )
        self.assertEqual(
            self.status(self.changed(self.MOD, steam_version="")), "as tested"
        )
        self.assertEqual(
            self.status(self.changed(self.MOD, steam_version="43")),
            "as tested (Steam republished it with the same files)",
        )
        self.assertEqual(self.status(self.GAME), "as tested")

    def test_changed(self):
        self.assertEqual(
            self.status(
                self.changed(
                    self.MOD, version="1.1", updated="2026-02-01 00:00", sha256="b" * 64
                )
            ),
            "changed since tested: its files differ; version 1.0 when tested, 1.1 now; published on Steam 2026-02-01"
            " 00:00, the tested one 2026-01-01 00:00",
        )
        self.assertEqual(
            self.status(
                self.changed(self.MOD, version="", updated="", sha256="b" * 64)
            ),
            "changed since tested: its files differ; version 1.0 when tested, none now; published on Steam at an"
            " unknown time, the tested one 2026-01-01 00:00",
        )
        self.assertEqual(
            self.status(self.changed(self.GAME, steam_version="1")),
            "changed since tested: build 27448281 when tested, 1 now",
        )
        self.assertEqual(
            self.status(
                self.changed(self.GAME, sha256="h" * 64, updated="2026-12-17 01:00")
            ),
            "changed since tested: its Assembly-CSharp.dll differs; installed by Steam 2026-12-17 01:00, the tested"
            " one 2026-12-16 20:14",
        )

    def test_others(self):
        self.assertEqual(
            self.status(("Some.Mod", "workshop 111", "", "", "", "")), "not installed"
        )
        self.assertEqual(
            self.status(self.changed(self.MOD, source="workshop 999")),
            "new: not in tested.tsv",
        )
        self.assertEqual(self.status(self.MOD, rows=None), "new: not in tested.tsv")
        self.assertEqual(
            self.status(self.changed(self.MOD, source="folder /x")),
            "not compared, as it isn't from Steam",
        )
        self.assertEqual(
            self.status(self.MOD, pending=True),
            "as tested; Steam has a newer version it hasn't downloaded yet",
        )

    def test_which_warn(self):
        for status, warns in (
            ("as tested", False),
            ("as tested (Steam republished it with the same files)", False),
            ("not compared, as it isn't from Steam", False),
            ("as tested; Steam has a newer version it hasn't downloaded yet", True),
            ("new: not in tested.tsv", True),
            ("not installed", True),
            ("changed since tested: its files differ", True),
            ("changed during the run: as tested", True),
        ):
            with self.subTest(status):
                self.assertEqual(workshop.warns(status), warns)


class Listing(Steamless):
    def test_every_group_once_in_package_id_order(self):
        entries = workshop.entries_of(self.proj, None, self.place)
        self.assertEqual(
            [(p, f.name) for p, f in entries],
            [
                ("brrainz.harmony", "2009463077"),
                ("Last.Mod", "333"),
                ("Other.Mod", "222"),
                ("Some.Mod", "111"),
            ],
        )

    def test_the_folders_given(self):
        write(self.dir / "local/About/About.xml", about("a.local"))
        entries = workshop.entries_of(self.proj, [str(self.workshop / "222"), str(self.dir / "local"), str(self.workshop / "333")], self.place)  # fmt: skip
        self.assertEqual([p for p, _ in entries], ["a.local", "Last.Mod", "Other.Mod"])
        with self.assertRaisesRegex(Failure, "nothing isn't a mod's folder"):
            workshop.entries_of(self.proj, [str(self.dir / "nothing")], self.place)
        write(self.dir / "unnamed/About/About.xml", "<ModMetaData/>")
        with self.assertRaisesRegex(Failure, "has no packageId"):
            workshop.entries_of(self.proj, [str(self.dir / "unnamed")], self.place)

    def test_the_groups_with_a_base_mod_from_elsewhere(self):
        """A runner that loads Harmony from its own folder lists that folder in place of the Workshop item."""
        write(self.dir / "harmony/About/About.xml", about("brrainz.Harmony"))
        entries = workshop.entries_of(self.proj, [str(self.dir / "harmony")], self.place, groups=True)  # fmt: skip
        self.assertEqual(
            [(p, f.name) for p, f in entries],
            [
                ("brrainz.Harmony", "harmony"),
                ("Last.Mod", "333"),
                ("Other.Mod", "222"),
                ("Some.Mod", "111"),
            ],
        )
        # A group's mod given is listed once, from where it is given.
        entries = workshop.entries_of(self.proj, [str(self.workshop / "111")], self.place, groups=True)  # fmt: skip
        self.assertEqual(
            [f.name for _, f in entries], ["2009463077", "333", "222", "111"]
        )

    def test_the_list_and_what_it_says(self):
        write(self.root / "Tests/tested-mods.tsv", workshop.MOD_HEADER + "\n")
        listed, exists = workshop.mod_list(self.proj, None, self.place)
        self.assertTrue(exists)
        self.assertEqual([line[0] for line, _ in listed], ["ludeon.rimworld", "brrainz.harmony", "Last.Mod", "Other.Mod", "Some.Mod"])  # fmt: skip
        differ, out = self.output(workshop.show_list, self.proj, listed, exists)
        self.assertEqual(
            differ,
            ["ludeon.rimworld", "brrainz.harmony", "Last.Mod", "Other.Mod", "Some.Mod"],
        )
        self.assertIn("  ludeon.rimworld 1.7.5041 rev1065, Steam build 27448281, installed 2025-12-16: new: not in Tests/tested-mods.tsv\n", out)  # fmt: skip
        self.assertIn(
            "  Last.Mod (no version), Workshop item 333: not installed\n", out
        )
        self.assertIn(
            "  Some.Mod 1.0, Workshop item 111, published 2025-12-17: new: not in Tests/tested-mods.tsv; Steam has a"
            " newer version it hasn't downloaded yet\n",
            out,
        )
        (self.root / "Tests/tested-mods.tsv").unlink()
        _, out = self.output(
            workshop.show_list,
            self.proj,
            *workshop.mod_list(self.proj, None, self.place),
        )
        self.assertIn("isn't there yet: recording a run that passed writes it", out)

    def test_another_item_with_a_package_id_in_use(self):
        write(self.workshop / "999/About/About.xml", about("some.mod"))
        listed, _ = workshop.mod_list(self.proj, None, self.place)
        self.assertEqual(
            workshop.shared_package_ids(listed, self.place),
            [("some.mod", ["111", "999"], ["111"])],
        )
        with mock.patch.object(workshop, "project", return_value=self.proj), mock.patch.object(workshop, "places", return_value=self.place):  # fmt: skip
            result, out = self.output(workshop.main, ["status"])
        self.assertEqual(result, 1)
        self.assertRegex(out, r"Release/workshop.py unsubscribe 999\n")
        self.assertIn(
            "WARNING: Workshop items 111 and 999 are all some.mod, and the tests load 111: with more than one subscribed,"
            " the game logs an error as it starts, even with none active. Unsubscribe from those the tests don't load:"
            " python3 ",
            out,
        )

    def test_two_groups_items_with_one_package_id(self):
        """Two items the settings name, each in its own group, with one package ID: both are listed and warned of."""
        write(self.workshop / "333/About/About.xml", about("Other.Mod"))
        proj = self.project(
            SETTINGS.replace(
                '"333", package_id = "Last.Mod"', '"333", package_id = "Other.Mod"'
            )
        )
        listed, _ = workshop.mod_list(proj, None, self.place)
        self.assertEqual(
            workshop.shared_package_ids(listed, self.place),
            [("other.mod", ["222", "333"], ["222", "333"])],
        )

    def test_a_list_file_and_its_warnings(self):
        out_file = self.dir / "mods.tsv"
        args = mock.Mock(mod=None, out=str(out_file))
        with mock.patch.object(workshop, "project", return_value=self.proj), mock.patch.object(workshop, "places", return_value=self.place):  # fmt: skip
            self.assertEqual(self.output(workshop.command_list, args)[0], 0)
        rows = workshop.read_rows(out_file, workshop.LIST_HEADER)
        assert rows is not None
        self.assertEqual(len(rows), 5)
        result, out = self.output(workshop.main, ["differ", str(out_file)])
        self.assertEqual(
            (result, out),
            (0, "ludeon.rimworld, brrainz.harmony, Last.Mod, Other.Mod, Some.Mod\n"),
        )


class Recording(Steamless):
    def rows(self, *rows):
        return [list(r) for r in rows]

    def test_what_a_run_records(self):
        game_old = (
            "ludeon.rimworld",
            "steam 294100",
            "1.7.1",
            "2026-01-01 00:00",
            "1",
            "g" * 64,
        )
        game_new = (
            "ludeon.rimworld",
            "steam 294100",
            "1.7.2",
            "2026-02-01 00:00",
            "2",
            "h" * 64,
        )
        harmony = (
            "brrainz.harmony",
            "workshop 2009463077",
            "3.0",
            "2026-01-01 00:00",
            "5",
            "a" * 64,
        )
        port_old = ("Port.Mod", "workshop 9", "1.0", "2026-01-01 00:00", "6", "b" * 64)
        port_new = ("Port.Mod", "workshop 8", "1.0", "2026-01-01 00:00", "7", "c" * 64)
        other = ("Other", "workshop 5", "1.0", "2026-01-01 00:00", "8", "d" * 64)
        rows = self.rows(game_old, harmony, port_old, other)
        listed = self.rows(
            (*game_new, "changed since tested: ..."),
            (*harmony, "as tested"),
            (*port_new, "new: not in tested.tsv"),
            (
                "Changed.Mod",
                "workshop 7",
                "1",
                "",
                "",
                "e" * 64,
                "changed during the run: as tested",
            ),
            ("Unloaded", "workshop 6", "1", "", "", "f" * 64, "new: not in tested.tsv"),
            (
                "Local",
                "folder /x",
                "1",
                "",
                "",
                "f" * 64,
                "not compared, as it isn't from Steam",
            ),
            ("Missing", "workshop 4", "", "", "", "", "not installed"),
        )
        loaded = {"brrainz.harmony", "port.mod", "changed.mod", "local", "missing"}
        lines, recorded, added, updated, left_out, ambiguous = workshop.record(
            rows, listed, loaded
        )
        self.assertEqual(lines, [game_new, harmony, other, port_new, port_old])
        self.assertEqual(recorded, ["ludeon.rimworld", "brrainz.harmony", "Port.Mod"])
        self.assertEqual(added, ["Port.Mod"])
        self.assertEqual(updated, ["ludeon.rimworld"])
        self.assertEqual(left_out, ["Changed.Mod"])
        self.assertEqual(ambiguous, [])
        self.assertEqual(workshop.record(None, listed[:1], set())[0], [game_new])

    def test_a_package_id_two_items_have(self):
        """With two listed items of one package ID, a launch that loaded it doesn't say which: neither is recorded."""
        one = (
            "Port.Mod",
            "workshop 8",
            "1.0",
            "",
            "7",
            "c" * 64,
            "new: not in tested.tsv",
        )
        two = (
            "port.mod",
            "workshop 9",
            "1.1",
            "",
            "8",
            "d" * 64,
            "new: not in tested.tsv",
        )
        local = (
            "Port.Mod",
            "folder /x",
            "1.2",
            "",
            "",
            "e" * 64,
            "not compared, as it isn't from Steam",
        )
        lines, recorded, _, _, _, ambiguous = workshop.record(
            None, self.rows(one, two, local), {"port.mod"}
        )
        self.assertEqual((lines, recorded), ([], []))
        self.assertEqual(ambiguous, ["Port.Mod (workshop 8)", "port.mod (workshop 9)"])
        # A folder given doesn't count, as it is never recorded.
        lines, recorded, *_ = workshop.record(None, self.rows(one, local), {"port.mod"})
        self.assertEqual(recorded, ["Port.Mod"])

    def test_the_command(self):
        results = self.dir / "results"
        tested = self.root / "Tests/tested-mods.tsv"
        write(tested, workshop.MOD_HEADER + "\nzz.kept\tworkshop 1\t1\t\t\tx\n")
        write(
            results / "mods.tsv",
            workshop.LIST_HEADER
            + "\nludeon.rimworld\tsteam 294100\t1.7\t\t1\tg\tnew: not in Tests/tested-mods.tsv"
            + "\nSome.Mod\tworkshop 111\t1.0\t\t42\ts\tnew: not in Tests/tested-mods.tsv\n",
        )
        outcome = "core\tmain\t{}\t3\t0\tludeon.rimworld,brrainz.harmony,some.mod,someone.example\t\t\n"
        write(results / "outcomes.tsv", release.OUTCOMES_HEADER + "\n" + outcome.format("PASSED") + outcome.format("FAILED"))  # fmt: skip
        with mock.patch.object(workshop, "project", return_value=self.proj):
            result, out = self.output(
                workshop.main, ["record", "--results", str(results)]
            )
            self.assertEqual(result, 1)
            self.assertIn("Nothing recorded: not every launch", out)
            self.assertEqual(
                tested.read_text(),
                workshop.MOD_HEADER + "\nzz.kept\tworkshop 1\t1\t\t\tx\n",
            )
            write(
                results / "outcomes.tsv",
                release.OUTCOMES_HEADER + "\n" + outcome.format("PASSED"),
            )
            result, out = self.output(
                workshop.main, ["record", "--results", str(results)]
            )
        self.assertEqual(result, 0)
        self.assertEqual(
            out,
            "Recorded as tested in Tests/tested-mods.tsv: ludeon.rimworld, Some.Mod.\n"
            "  New there: ludeon.rimworld, Some.Mod.\n",
        )
        self.assertEqual(
            tested.read_text(),
            workshop.MOD_HEADER
            + "\nludeon.rimworld\tsteam 294100\t1.7\t\t1\tg\nSome.Mod\tworkshop 111\t1.0\t\t42\ts\nzz.kept\tworkshop 1\t1\t\t\tx\n",
        )
        self.assertFalse((tested.parent / "tested-mods.tsv.new").exists())


class Settings(Steamless):
    def groups(self, config):
        return {g.name: [m.workshop_id for m in g.mods] for g in config.tests.groups}

    def test_adding_to_a_group(self):
        mods = [release.Mod("444", "New.Mod", 'A "quoted" name')]
        text, config = workshop.add_to_settings(self.proj, "pair", ("core",), mods)
        self.assertEqual(self.groups(config)["pair"], ["111", "222", "444"])
        self.assertIn(
            '    { workshop_id = "222", package_id = "Other.Mod", name = "Other Mod" },\n'
            '    { workshop_id = "444", package_id = "New.Mod", name = "A \\"quoted\\" name" },\n]\n',
            text,
        )
        self.assertEqual(text.replace(workshop.mod_entry(mods[0]) + "\n", ""), SETTINGS)

    def test_adding_to_a_group_without_mods(self):
        text, config = workshop.add_to_settings(
            self.proj, "baseline", (), [release.Mod("444", "New.Mod", "New")]
        )
        self.assertEqual(self.groups(config)["baseline"], ["444"])
        self.assertIn(
            'configs = ["core", "Royalty"]\nmods = [\n    { workshop_id = "444"', text
        )

    def test_a_new_group(self):
        mods = [
            release.Mod("444", "New.Mod", "New"),
            release.Mod("555", "Newer.Mod", "Newer"),
        ]
        text, config = workshop.add_to_settings(
            self.proj, "new", ("core", "Royalty"), mods
        )
        self.assertEqual(config.tests.groups[-1].name, "new")
        self.assertEqual(config.tests.groups[-1].configs, ("core", "Royalty"))
        self.assertTrue(
            text.startswith(
                SETTINGS.rstrip("\n") + '\n\n[[tests.groups]]\nname = "new"\n'
            )
        )

    def test_taking_one_out(self):
        text, config, left, removed = workshop.remove_from_settings(
            self.proj, "111", "pair"
        )
        self.assertEqual((left, removed), (["pair"], []))
        self.assertEqual(self.groups(config)["pair"], ["222"])
        self.assertEqual(self.groups(config)["first"], ["111"])
        self.assertEqual(
            text,
            SETTINGS.replace(
                '    { workshop_id = "111", package_id = "Some.Mod", name = "Some Mod" },\n    { workshop_id = "222"',
                '    { workshop_id = "222"',
            ),
        )

    def test_a_group_left_with_none_goes(self):
        text, config, left, removed = workshop.remove_from_settings(self.proj, "333")
        self.assertEqual((left, removed), ([], ["last"]))
        self.assertNotIn("last", self.groups(config))
        self.assertEqual(
            text, SETTINGS[: SETTINGS.index('\n[[tests.groups]]\nname = "last"')]
        )

    def test_the_first_group_keeps_the_section_s_comment(self):
        text, config, left, removed = workshop.remove_from_settings(self.proj, "111")
        self.assertEqual((left, removed), (["pair"], ["first"]))
        self.assertIn(
            '# The groups: this comment is the section\'s own.\n[[tests.groups]]\nname = "baseline"',
            text,
        )
        self.assertIn(
            '\n# Two mods, one needing the other.\n[[tests.groups]]\nname = "pair"',
            text,
        )
        self.assertEqual(list(self.groups(config)), ["baseline", "pair", "last"])

    def test_a_layout_it_can_t_edit(self):
        one_line = SETTINGS.replace(
            'mods = [\n    { workshop_id = "333", package_id = "Last.Mod", name = "Last Mod" },\n]',
            'mods = [{ workshop_id = "333", package_id = "Last.Mod", name = "Last Mod" }, { workshop_id = "444", package_id = "x", name = "x" }]',
        )  # fmt: skip
        proj = self.project(one_line)
        with self.assertRaisesRegex(Failure, "take it out by hand"):
            workshop.remove_from_settings(proj, "333")
        with self.assertRaisesRegex(Failure, "Make the change by hand"):
            workshop.add_to_settings(proj, "last", (), [release.Mod("555", "y", "y")])

    def test_release_py_checks_the_new_settings(self):
        for old, new, message in (
            (
                'workshop_id = "2009463077"',
                'workshop_id = "x"',
                "tests.base_mods[0].workshop_id",
            ),
            (
                'tested_mods = "Tests/tested-mods.tsv"',
                'tested_mods = "../x.tsv"',
                "tests.tested_mods",
            ),
            (
                'tested_mods = "Tests/tested-mods.tsv"',
                "tested_mods = 1",
                "tests.tested_mods",
            ),
            (
                SETTINGS[
                    SETTINGS.index("base_mods = [") : SETTINGS.index("tested_mods")
                ],
                "base_mods = 1\n",
                "tests.base_mods must be a list of tables",
            ),
        ):
            with (
                self.subTest(new),
                self.assertRaisesRegex(
                    Failure, message.replace("[", r"\[").replace(".", r"\.")
                ),
            ):
                release.load_config(SETTINGS.replace(old, new))
        tests = release.load_config(SETTINGS).tests
        assert tests is not None
        self.assertEqual(
            tests.base_mods, (release.Mod("2009463077", "brrainz.harmony", "Harmony"),)
        )
        self.assertEqual(tests.tested_mods, "Tests/tested-mods.tsv")


class Dependencies(unittest.TestCase):
    def root(self, text):
        root = release.parse_xml(text.encode())
        assert root is not None
        return root

    def test_what_a_mod_needs(self):
        root = self.root(
            about(
                "A.Mod",
                dependencies=needs(
                    "brrainz.harmony", "steam://url/CommunityFilePage/2009463077"
                )
                + needs(
                    "B.Mod",
                    "https://steamcommunity.com/sharedfiles/filedetails/?id=123",
                    ["B.Alt"],
                )
                + needs(
                    "C.Mod",
                    "https://steamcommunity.com/workshop/filedetails/?id=456&amp;searchtext=",
                )
                + needs("D.Mod", "https://example.com/d")
                + needs("E.Mod"),
                by_version="<modDependenciesByVersion><v1.6>"
                + needs("F.Mod")
                + "</v1.6><v1.5 IsNull='True'/></modDependenciesByVersion>",
            )
        )
        self.assertEqual(
            workshop.dependencies(root, (1, 7)),
            [
                workshop.Dependency(
                    ("brrainz.harmony",), "brrainz.harmony by name", "2009463077"
                ),
                workshop.Dependency(("b.mod", "b.alt"), "B.Mod by name", "123"),
                workshop.Dependency(("c.mod",), "C.Mod by name", "456"),
                workshop.Dependency(("d.mod",), "D.Mod by name", None),
                workshop.Dependency(("e.mod",), "E.Mod by name", None),
            ],
        )
        self.assertEqual(
            workshop.dependencies(root, (1, 6)),
            [workshop.Dependency(("f.mod",), "F.Mod by name", None)],
        )
        self.assertEqual(len(workshop.dependencies(root, (1, 5))), 5)

    def test_a_mod_for_an_earlier_version(self):
        """A mod that supports no version the game takes gets the dependencies of the newest one it supports before."""
        by_version = (
            "<modDependenciesByVersion><V1.5>" + needs("Five.Mod") + "</V1.5><v1.6>" + needs("Six.Mod")
            + "</v1.6><v1.6>" + needs("Second.Six") + "</v1.6><v1.8>" + needs("Eight.Mod")
            + "</v1.8></modDependenciesByVersion>"
        )  # fmt: skip
        for supported, game, wanted in (
            (("1.5", "1.6"), (1, 7), "six.mod"),
            (("1.5", "1.6.4", "1.8"), (1, 7), "six.mod"),
            (("1.5",), (1, 7), "five.mod"),
            (("1.6", "1.7"), (1, 7), "plain.mod"),
            (("1.8",), (1, 7), "plain.mod"),
            ((), (1, 7), "plain.mod"),
            (("1.5", "1.6"), (1, 5), "five.mod"),
            (("x", "1"), (1, 7), "plain.mod"),
        ):
            with self.subTest(supported=supported, game=game):
                root = self.root(about("A.Mod", dependencies=needs("Plain.Mod"), by_version=by_version, supported=supported))  # fmt: skip
                found = workshop.dependencies(root, game)
                self.assertEqual([d.package_ids[0] for d in found], [wanted])

    def test_what_the_game_drops(self):
        root = self.root(
            about(
                "A.Mod",
                dependencies=needs("No.Link", download=False)
                + needs("Ludeon.RimWorld.Biotech", download=False)
                + needs("No.Name", name="")
                + needs("Bad..Id")
                + needs("nodot")
                + needs("")
                + needs("Kept.Mod"),
            )
        )
        self.assertEqual(
            [d.package_ids[0] for d in workshop.dependencies(root, (1, 7))],
            ["ludeon.rimworld.biotech", "kept.mod"],
        )

    def test_package_ids_the_game_takes(self):
        for text, valid in (
            ("a.b", True),
            ("Some.Mod2", True),
            ("a" * 58 + ".b", True),
            ("a" * 59 + ".b", False),
            ("ab", False),
            (".a.b", False),
            ("a..b", False),
            ("a.b.", False),
            ("a_b.c", False),
            ("a.é", False),
        ):
            with self.subTest(text):
                self.assertEqual(workshop.valid_package_id(text), valid)

    def test_versions(self):
        for text, wanted in (
            ("1.6", (1, 6)),
            (" 1.6.4500 ", (1, 6)),
            ("1", None),
            ("1.x", None),
            ("1.-1", None),
            ("", None),
        ):
            with self.subTest(text):
                self.assertEqual(workshop.release_of(text), wanted)

    def test_every_subscribed_mod_reads(self):
        folder = workshop.places().workshop
        if not folder.is_dir():
            self.skipTest(f"no Workshop folder at {folder}")
        for about_xml in sorted(folder.glob("*/About/About.xml")):
            root = workshop.about(about_xml.parent.parent)
            if root is not None:
                for dependency in workshop.dependencies(root, (1, 7)):
                    self.assertTrue(dependency.package_ids, about_xml)


class FakeSteam:
    """Subscribes to the mods made in a folder, by item, as the Steam class does; on_subscribe and on_unsubscribe run
    before each, as for what a user does meanwhile."""

    def __init__(self, folders, already=()):
        self.folders = folders
        self.held = set(already)
        self.subscribed, self.unsubscribed = [], []
        self.on_subscribe = self.on_unsubscribe = lambda item: None

    def __enter__(self):
        return self

    def __exit__(self, *exc):
        return False

    def subscribe(self, item, timeout=600):
        self.on_subscribe(item)
        self.subscribed.append(item)
        new = item not in self.held
        self.held.add(item)
        return new, self.folders[item]

    def unsubscribe(self, item, timeout=60):
        self.on_unsubscribe(item)
        self.unsubscribed.append(item)
        held = item in self.held
        self.held.discard(item)
        return held


class Adding(Steamless):
    def mod(self, item, package_id, dependencies=""):
        write(
            self.dir / f"items/{item}/About/About.xml",
            about(package_id, dependencies=dependencies),
        )
        return self.dir / f"items/{item}"

    def planner(self, steam, configs=("core",), group_mods=None):
        if group_mods is None:
            group_mods = self.proj.tests.groups[0].mods
        return workshop.Planner(
            self.proj, steam, self.place, group_mods, configs, (1, 7)
        )

    def plan(self, steam, item, configs=("core",), group_mods=None):
        planner = self.planner(steam, configs, group_mods)
        with self.quiet():
            planner.add(item)
        return planner.planned

    def command(self, steam, *args):
        with mock.patch.object(workshop, "project", return_value=self.proj), mock.patch.object(workshop, "places", return_value=self.place), mock.patch.object(workshop, "Steam", return_value=steam):  # fmt: skip
            return self.output(workshop.main, list(args))

    def test_dependencies_first(self):
        steam = FakeSteam({
            "100": self.mod("100", "Top.Mod", needs("brrainz.harmony", "steam://url/CommunityFilePage/2009463077")
                            + needs("ludeon.rimworld") + needs("Ludeon.RimWorld.Royalty")
                            + needs("Lib.Mod", "steam://url/CommunityFilePage/101") + needs("Some.Mod", "steam://url/CommunityFilePage/111")
                            + needs("someone.Example") + needs("test.harness") + needs("Gone.Mod", alternatives=["some.mod"])),
            "101": self.mod("101", "Lib.Mod", needs("Base.Lib", "https://steamcommunity.com/sharedfiles/filedetails/?id=102")),
            "102": self.mod("102", "Base.Lib"),
        })  # fmt: skip
        with self.assertRaisesRegex(Failure, "Top.Mod by name needs Ludeon.RimWorld.Royalty by name, which configuration core doesn't load"):  # fmt: skip
            self.plan(steam, "100")
        steam.subscribed = []
        self.assertEqual(
            self.plan(steam, "100", ("Royalty",)),
            [
                release.Mod("102", "Base.Lib", "Base.Lib by name"),
                release.Mod("101", "Lib.Mod", "Lib.Mod by name"),
                release.Mod("100", "Top.Mod", "Top.Mod by name"),
            ],
        )
        self.assertEqual(steam.subscribed, ["100", "101", "102"])
        self.assertEqual(self.plan(steam, "111"), [])

    def test_a_dependency_from_where_the_tests_have_it(self):
        """A mod's About.xml can name an item that is out of date: a group's item, else the installed one, comes first."""
        stale = "steam://url/CommunityFilePage/999"
        steam = FakeSteam({
            "100": self.mod("100", "Top.Mod", needs("Other.Mod", stale)),
            "111": self.workshop / "111",
            "222": self.workshop / "222",
            "300": self.mod("300", "Uses.Installed", needs("Installed.Lib", stale)),
            "555": self.workshop / "555",
        })  # fmt: skip
        write(self.workshop / "555/About/About.xml", about("installed.lib"))
        planned = self.plan(steam, "100", group_mods=())
        self.assertEqual([m.workshop_id for m in planned], ["111", "222", "100"])
        self.assertNotIn("999", steam.subscribed)
        planned = self.plan(steam, "300", group_mods=())
        self.assertEqual([m.workshop_id for m in planned], ["555", "300"])
        write(self.workshop / "556/About/About.xml", about("Installed.Lib"))
        with self.assertRaisesRegex(Failure, r"needs Installed.Lib by name \(installed.lib\), which more than one installed Workshop item has: 555 and 556\."):  # fmt: skip
            self.plan(steam, "300", group_mods=())

    def test_mods_that_need_each_other(self):
        steam = FakeSteam({
            "500": self.mod("500", "Cyc.A", needs("Cyc.B", "steam://url/CommunityFilePage/501")),
            "501": self.mod("501", "Cyc.B", needs("Cyc.A", "steam://url/CommunityFilePage/500")),
        })  # fmt: skip
        with self.assertRaisesRegex(
            Failure,
            r"in a circle, Cyc.A by name \(Workshop item 500\) needs Cyc.B by name \(Workshop item 501\) needs Cyc.A by"
            r" name \(Workshop item 500\)",
        ):
            self.plan(steam, "500")

    def test_what_it_can_t_add(self):
        steam = FakeSteam({
            "100": self.mod("100", "Top.Mod", needs("Lib.Mod")),
            "200": self.mod("200", "Top.Mod", needs("Lib.Mod", "steam://url/CommunityFilePage/201")),
            "201": self.mod("201", "Not.Lib"),
            "300": self.mod("300", "some.mod"),
        })  # fmt: skip
        for item, message in (
            (
                "100",
                (
                    r"needs Lib.Mod by name \(lib.mod\), which no group tests and isn't installed, and its About.xml names no"
                    " Workshop item for it"
                ),
            ),
            (
                "200",
                "needs lib.mod, but Workshop item 201, which its About.xml names, is another mod",
            ),
            ("300", "is some.mod, which the group loads already from another item"),
        ):
            with self.subTest(item), self.assertRaisesRegex(Failure, message):
                self.plan(steam, item)

    def test_adding_a_group(self):
        steam = FakeSteam(
            {
                "100": self.mod(
                    "100",
                    "Top.Mod",
                    needs("Other.Mod", "steam://url/CommunityFilePage/999"),
                ),
                "111": self.workshop / "111",
                "222": self.workshop / "222",
            },
            already={"111", "222"},
        )
        result, out = self.command(
            steam, "add", "100", "--group", "fresh", "--config", "core"
        )
        self.assertEqual(result, 0, out)
        self.assertIn("Group fresh in Tests/Release/release.toml, with core, now loads: Some.Mod by name, Other.Mod by name, Top.Mod by name.", out)  # fmt: skip
        tests = release.load_config(
            (self.root / "Tests/Release/release.toml").read_text()
        ).tests
        assert tests is not None
        self.assertEqual(
            [m.workshop_id for m in tests.groups[-1].mods], ["111", "222", "100"]
        )
        self.assertEqual(steam.unsubscribed, [])

    def test_a_failed_add_undoes_its_subscriptions(self):
        settings = self.root / "Tests/Release/release.toml"
        steam = FakeSteam(
            {
                "200": self.mod(
                    "200",
                    "Top.Mod",
                    needs("Lib.Mod", "steam://url/CommunityFilePage/201"),
                ),
                "201": self.mod("201", "Not.Lib"),
                "300": self.mod(
                    "300",
                    "Fine.Mod",
                    needs("Other.Mod", "steam://url/CommunityFilePage/222"),
                ),
                "111": self.workshop / "111",
                "222": self.workshop / "222",
            },
            already={"111", "222"},
        )
        result, out = self.command(
            steam, "add", "200", "--group", "fresh", "--config", "core"
        )
        self.assertEqual(result, 2)
        self.assertIn("is another mod", out)
        self.assertEqual(steam.unsubscribed, ["201", "200"])
        self.assertIn(
            "Unsubscribed from Workshop item 200 again, as the command failed.", out
        )
        self.assertEqual(settings.read_text(), SETTINGS)
        # An edit to release.toml made while Steam downloads: nothing is written over it, and the subscriptions go.
        steam.unsubscribed = []
        steam.on_subscribe = lambda item: write(settings, SETTINGS + "\n# edited\n")
        result, out = self.command(
            steam, "add", "300", "--group", "fresh", "--config", "core"
        )
        self.assertEqual(result, 2)
        self.assertIn(
            "release.toml changed while workshop.py worked, so it wrote nothing", out
        )
        self.assertEqual(settings.read_text(), SETTINGS + "\n# edited\n")
        self.assertEqual(steam.unsubscribed, ["300"])

    def test_what_stops_it_before_steam(self):
        with mock.patch.object(workshop, "project", return_value=self.proj), mock.patch.object(workshop, "places", return_value=self.place), mock.patch.object(workshop, "Steam") as steam:  # fmt: skip
            for args, message in (
                (
                    ["add", "444", "--group", "pair", "--config", "core"],
                    "group pair is there already, with core: leave out --config",
                ),
                (
                    ["add", "444", "--group", "new"],
                    "group new is new: give its configurations with --config, from core, Royalty",
                ),
                (
                    ["add", "444", "--group", "new", "--config", "all"],
                    "there's no configuration all",
                ),
                (
                    ["add", "444", "--group", "a/b", "--config", "core"],
                    "can't name a group",
                ),
                (["add", "x", "--group", "pair"], "'x' isn't"),
                (
                    ["unsubscribe", "222"],
                    "Workshop item 222 is in release.toml's tests: take it out first",
                ),
                (
                    ["unsubscribe", "2009463077"],
                    "Workshop item 2009463077 is in release.toml's tests",
                ),
                (["remove", "111", "--group", "nope"], "there's no group nope"),
                (
                    ["remove", "999"],
                    (
                        "Workshop item 999 isn't in any group in Tests/Release/release.toml, so nothing changed. To"
                        " unsubscribe from an item no group loads: python3 "
                    ),
                ),
                (
                    ["remove", "333", "--group", "pair"],
                    "Workshop item 333 isn't in group pair",
                ),
                (
                    ["remove", "2009463077"],
                    "Workshop item 2009463077 isn't in any group",
                ),
            ):
                with self.subTest(args):
                    result, out = self.output(workshop.main, args)
                    self.assertEqual(result, 2)
                    self.assertIn(message, out)
            steam.assert_not_called()
        self.assertEqual(
            (self.root / "Tests/Release/release.toml").read_text(), SETTINGS
        )

    def test_removing_what_another_mod_needs(self):
        with mock.patch.object(workshop, "project", return_value=self.proj), mock.patch.object(workshop, "places", return_value=self.place), mock.patch.object(workshop, "Steam") as steam:  # fmt: skip
            result, out = self.output(
                workshop.main, ["remove", "111", "--group", "pair"]
            )
            self.assertEqual(result, 2)
            self.assertIn("these need Workshop item 111: Other Mod in group pair", out)
            (self.workshop / "222/About/About.xml").unlink()
            result, out = self.output(
                workshop.main, ["remove", "111", "--group", "pair"]
            )
            self.assertEqual(result, 2)
            self.assertIn(
                f"can't tell whether these need Workshop item 111: Other Mod in group pair, whose {self.workshop}/222/About/About.xml"
                " is missing or isn't a mod's. Nothing changed",
                out,
            )
            self.assertEqual(
                (self.root / "Tests/Release/release.toml").read_text(), SETTINGS
            )
            result, out = self.output(
                workshop.main, ["remove", "111", "--group", "first"]
            )
            self.assertEqual(result, 0)
            self.assertIn("Removed group first", out)
            self.assertIn("Another group still loads it", out)
            steam.assert_not_called()

    def repository(self):
        tested = write(self.root / "Tests/tested-mods.tsv", workshop.MOD_HEADER + "\nLast.Mod\tworkshop 333\t1\t\t\tx\nSome.Mod\tworkshop 111\t1\t\t\ty\n")  # fmt: skip
        subprocess.run(["git", "init", "-q", str(self.root)], check=True)
        write(
            self.root / "Tests/Harness/Checks.cs",
            '// "the Last Mod checks" need last.mod\n',
        )
        subprocess.run(["git", "-C", str(self.root), "add", "."], check=True)
        return tested

    def test_removing_the_last_use(self):
        tested = self.repository()
        steam = mock.MagicMock()
        steam.__enter__.return_value.unsubscribe.return_value = True
        result, out = self.command(steam, "remove", "333")
        self.assertEqual(result, 0, out)
        steam.__enter__.return_value.unsubscribe.assert_called_once_with("333")
        self.assertEqual(
            tested.read_text(),
            workshop.MOD_HEADER + "\nSome.Mod\tworkshop 111\t1\t\t\ty\n",
        )
        self.assertNotIn(
            "Last.Mod", (self.root / "Tests/Release/release.toml").read_text()
        )
        self.assertIn("Unsubscribed from Workshop item 333.", out)
        self.assertIn("Tests/Harness/Checks.cs:1:", out)

    def test_a_failed_remove_changes_nothing(self):
        tested = self.repository()
        settings = self.root / "Tests/Release/release.toml"
        before = tested.read_text()
        # Without Steam: neither file changes.
        result, out = self.command(mock.MagicMock(__enter__=mock.Mock(side_effect=Failure("Steam isn't running"))), "remove", "333")  # fmt: skip
        self.assertEqual(result, 2)
        self.assertIn("Steam isn't running", out)
        self.assertEqual((settings.read_text(), tested.read_text()), (SETTINGS, before))
        # An edit made while Steam unsubscribes: nothing is written over it, and the subscription comes back.
        steam = FakeSteam({"333": self.workshop / "333"}, already={"333"})
        steam.on_unsubscribe = lambda item: write(
            tested, before + "Added.Mod\tworkshop 9\t1\t\t\tz\n"
        )
        result, out = self.command(steam, "remove", "333")
        self.assertEqual(result, 2)
        self.assertIn("tested-mods.tsv changed while workshop.py worked", out)
        self.assertIn(
            "Subscribed to Workshop item 333 again, as the command failed.", out
        )
        self.assertEqual(steam.subscribed, ["333"])
        self.assertEqual(settings.read_text(), SETTINGS)


class FakeLibrary:
    """Steam's library as the Steam class calls it: subscriptions answer on the next callback run, and a download takes
    two runs."""

    def __init__(self, folder):
        self.folder = folder
        self.states = {}
        self.answers = {}
        self.handles = itertools.count(1)
        self.downloads = {}
        self.result = 1
        self.never_downloads = False

    def SteamAPI_RunCallbacks(self):
        for item in list(self.downloads):
            self.downloads[item] -= 1
            if self.downloads[item] <= 0 and not self.never_downloads:
                del self.downloads[item]
                self.states[item] = workshop.ITEM_SUBSCRIBED | workshop.ITEM_INSTALLED

    def SteamAPI_ISteamUGC_GetItemState(self, ugc, item):
        return self.states.get(item, 0)

    def answer(self, callback, item, change):
        handle = next(self.handles)
        self.answers[handle] = (callback, self.result, item)
        if self.result == 1:
            change()
        return handle

    def SteamAPI_ISteamUGC_SubscribeItem(self, ugc, item):
        return self.answer(workshop.SUBSCRIBE_RESULT, item, lambda: self.states.__setitem__(item, workshop.ITEM_SUBSCRIBED))  # fmt: skip

    def SteamAPI_ISteamUGC_UnsubscribeItem(self, ugc, item):
        return self.answer(
            workshop.UNSUBSCRIBE_RESULT, item, lambda: self.states.pop(item, None)
        )

    def SteamAPI_ISteamUGC_DownloadItem(self, ugc, item, high_priority):
        self.downloads[item] = 2
        self.states[item] = self.states.get(item, 0) | workshop.ITEM_DOWNLOADING
        return True

    def SteamAPI_ISteamUGC_GetItemDownloadInfo(self, ugc, item, done, total):
        return False

    def SteamAPI_ISteamUtils_IsAPICallCompleted(self, utils, handle, failed):
        return handle in self.answers

    def SteamAPI_ISteamUtils_GetAPICallResult(
        self, utils, handle, buffer, size, callback, failed
    ):
        expected, result, item = self.answers[handle]
        if callback != expected:
            return False
        ctypes.memmove(buffer, workshop.CALL_RESULT.pack(result, item), size)
        return True

    def SteamAPI_ISteamUGC_GetItemInstallInfo(
        self, ugc, item, size, folder, length, stamp
    ):
        if not self.states.get(item, 0) & workshop.ITEM_INSTALLED:
            return False
        folder.value = str(self.folder / str(item)).encode()
        return True


class SteamCalls(unittest.TestCase):
    def setUp(self):
        folder = tempfile.TemporaryDirectory()
        self.addCleanup(folder.cleanup)
        self.dir = Path(folder.name)
        write(self.dir / "123/About/About.xml", about("Some.Mod"))
        self.lib = FakeLibrary(self.dir)
        self.steam = workshop.Steam("libsteam_api.dylib", wait=0, clock=itertools.count().__next__, sleep=lambda _: None)  # fmt: skip
        self.steam.lib, self.steam.ugc, self.steam.utils = (
            typing.cast(ctypes.CDLL, self.lib),
            1,
            2,
        )

    def test_subscribing_waits_for_the_download(self):
        with contextlib.redirect_stdout(io.StringIO()):
            self.assertEqual(self.steam.subscribe("123"), (True, self.dir / "123"))
        self.assertEqual(
            self.lib.states[123], workshop.ITEM_SUBSCRIBED | workshop.ITEM_INSTALLED
        )
        self.assertEqual(self.steam.subscribe("123"), (False, self.dir / "123"))

    def test_unsubscribing(self):
        self.lib.states[123] = workshop.ITEM_SUBSCRIBED | workshop.ITEM_INSTALLED
        self.assertTrue(self.steam.unsubscribe("123"))
        self.assertFalse(self.steam.unsubscribe("123"))

    def test_what_steam_refuses(self):
        self.lib.result = 9
        with self.assertRaisesRegex(
            Failure, "subscribing to Workshop item 123: there is no such item"
        ):
            self.steam.subscribe("123")
        self.lib.result = 77
        with self.assertRaisesRegex(Failure, "Steam answered with result 77"):
            self.steam.subscribe("123")
        self.lib.SteamAPI_ISteamUGC_SubscribeItem = lambda ugc, item: 0
        with self.assertRaisesRegex(Failure, "Steam refused the request"):
            self.steam.subscribe("123")

    def test_a_download_that_never_ends(self):
        self.lib.never_downloads = True
        with contextlib.redirect_stdout(io.StringIO()) as out, self.assertRaisesRegex(Failure, "downloading Workshop item 123: Steam didn't finish within 30 s"):  # fmt: skip
            self.steam.subscribe("123", timeout=30)
        self.assertIn("item 123: waiting for Steam to download it", out.getvalue())

    def test_an_item_with_no_mod(self):
        self.lib.folder = self.dir / "elsewhere"
        with self.assertRaisesRegex(Failure, "its About/About.xml isn't in"):
            self.steam.subscribe("123")

    def test_starting(self):
        with mock.patch.object(workshop, "game_running", return_value=True), self.assertRaisesRegex(Failure, "RimWorld is running"):  # fmt: skip
            workshop.Steam(self.dir / "libsteam_api.dylib").__enter__()
        with mock.patch.object(workshop, "game_running", return_value=False), self.assertRaisesRegex(Failure, "couldn't load Steam's library"):  # fmt: skip
            workshop.Steam(self.dir / "libsteam_api.dylib").__enter__()

    def test_the_library_s_place(self):
        place = workshop.places({"RIMWORLD_DIR": "/games/RimWorld"})
        self.assertEqual(workshop.steam_library(place, {}), Path("/games/RimWorld/RimWorld.app/Contents/MacOS/libsteam_api.dylib"))  # fmt: skip
        self.assertEqual(
            workshop.steam_library(place, {"STEAM_API_LIB": "/x.dylib"}),
            Path("/x.dylib"),
        )


class CommandLine(unittest.TestCase):
    def test_sum(self):
        with tempfile.TemporaryDirectory() as d:
            write(Path(d) / "About/About.xml", "x")
            out = io.StringIO()
            with contextlib.redirect_stdout(out):
                self.assertEqual(workshop.main(["sum", d]), 0)
            self.assertEqual(out.getvalue(), workshop.folder_sum(d) + "\n")
            with contextlib.redirect_stdout(out):
                self.assertEqual(workshop.main(["sum", str(Path(d) / "none")]), 2)

    def test_the_documented_commands(self):
        doc = workshop.__doc__ or ""
        for command in (
            "status",
            "add",
            "remove",
            "subscribe",
            "unsubscribe",
            "list",
            "record",
            "sum",
            "game",
            "differ",
        ):
            self.assertIn(f"workshop.py {command}", doc)
        self.assertIn("workshop.py", (HERE / "RELEASE.md").read_text())


if __name__ == "__main__":
    unittest.main()
