"""Tests of how Old Wounds uses release.py: its release.toml against the mod and the harness, and its test runner,
Tests/InGame/run.sh, against the contract RELEASE.md gives. Unlike test_release.py and test_xmlcheck.py, this file is
this repository's own: another mod writes its own, or leaves it out.

    python3 -m unittest discover -s Tests/Release
"""

import re
import subprocess
import sys
import tempfile
import tomllib
import unittest
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
import release
import workshop

ROOT = release.repository_root()
RUN_SH = ROOT / "Tests/InGame/run.sh"
# The harness skips the settings page only when run.sh's --headless starts the game with nothing drawn, which a
# release's tests never do.
NEVER_IN_A_RELEASE = {"the settings page"}


def settings():
    return release.read_config(ROOT, release.config_path(ROOT))


def run_sh_function(name):
    """One of run.sh's functions: all of a one-line one, or a longer one to the } that closes it, at a line's start."""
    found = re.search(
        rf"^{name}\(\) \{{(?: [^\n]*\}}\n|\n.*?^\}}\n)",
        RUN_SH.read_text(),
        re.MULTILINE | re.DOTALL,
    )
    if found is None:
        raise AssertionError(f"run.sh has no function {name}()")
    return found.group(0)


def bash(code, *args):
    return subprocess.run(
        ["bash", "-c", code, "bash", *args], check=False, capture_output=True, text=True
    )


class Settings(unittest.TestCase):
    def test_release_toml_names_what_is_here(self):
        config = settings()
        assert config.build is not None and config.tests is not None
        for path in config.files:
            self.assertTrue((ROOT / config.folder / path).is_file(), path)
        for path in config.copies.values():
            self.assertTrue((ROOT / path).is_file(), path)
        self.assertTrue((ROOT / config.build.project).is_file())
        self.assertTrue((ROOT / config.tests.runner[-1]).is_file())

    def test_every_skip_the_harness_can_log_is_listed(self):
        logged = set()
        for code in (ROOT / "Tests/InGame").rglob("*.cs"):
            logged |= set(re.findall(r'"SKIP ([^:"]+):', code.read_text()))
        tests = settings().tests
        assert tests is not None
        listed = set(tests.expansion_skips) | set(tests.mod_skips)
        self.assertEqual(logged - NEVER_IN_A_RELEASE, listed)

    def test_run_sh_takes_the_configurations_and_scenarios(self):
        script = RUN_SH.read_text()
        dlcs = re.search(r'^DLCS="([^"]*)"', script, re.MULTILINE)
        configs = re.search(r'^ALL_CONFIGS="([^"]*)"', script, re.MULTILINE)
        scenarios = re.search(r"^SCENARIOS=\(([^)]*)\)", script, re.MULTILINE)
        assert dlcs and configs and scenarios
        tests = settings().tests
        assert tests is not None
        self.assertEqual(
            configs.group(1).replace("$DLCS", dlcs.group(1)).split(),
            list(tests.configs),
        )
        self.assertEqual(tuple(scenarios.group(1).split()), tests.scenarios)
        for name, expansions in tests.configs.items():
            wanted = {"core": (), "all": tuple(dlcs.group(1).split())}.get(
                name, (name,)
            )
            self.assertEqual(expansions, wanted, name)


class Runner(unittest.TestCase):
    """run.sh's side of the contract, its helpers run as bash runs them."""

    def test_the_outcomes_header(self):
        found = re.search(
            r"printf '(config\\t[^']*)\\n' >\"\$OUTCOMES\"", RUN_SH.read_text()
        )
        assert found
        self.assertEqual(found.group(1).replace("\\t", "\t"), release.OUTCOMES_HEADER)

    def test_the_skipped_checks(self):
        found = re.search(r"^ *(skipped=\$\(.*\))$", RUN_SH.read_text(), re.MULTILINE)
        assert found
        with tempfile.TemporaryDirectory() as temp:
            log = Path(temp) / "core-main.log"
            log.write_bytes(
                b"x [OWTEST] PASS one\r\n"
                b"y [OWTEST] SKIP the Royalty checks: they need Royalty\r\n"
                b"z [OWTEST] SKIP the checks of another mod's weapons: run.sh --with-mod <x>: loads\n"
            )
            done = bash(
                f'log_copy=$1; {found.group(1)}; printf "%s" "${{skipped%;}}"', str(log)
            )
        self.assertEqual(
            done.stdout, "the Royalty checks;the checks of another mod's weapons"
        )

    def test_run_sh_inventories_a_folder_as_release_py_does(self):
        function = run_sh_function("inventory")
        files = {
            "About/About.xml": b"<ModMetaData/>",
            "Languages/English/Keyed/A b.xml": b"spaced",
            "a-b/c": b"",
            "a/b": b"1",
        }
        with tempfile.TemporaryDirectory() as temp:
            folder = Path(temp) / "mod"
            for path, content in files.items():
                (folder / path).parent.mkdir(parents=True, exist_ok=True)
                (folder / path).write_bytes(content)
            done = bash(function + 'inventory "$1"', str(folder))
            self.assertEqual(done.stdout, release.folder_inventory(folder))
            (folder / "link").symlink_to("a/b")
            self.assertNotEqual(
                bash(function + 'inventory "$1"', str(folder)).returncode, 0
            )

    def test_the_load_order_leaves_out_the_game_and_its_expansions(self):
        code = (
            run_sh_function("lower") + run_sh_function("other_mods") + 'other_mods "$1"'
        )
        given = "Ludeon.RimWorld,brrainz.harmony,ludeon.rimworld.biotech,V1024.EBFramework,GithubCreaker.OldWounds"
        self.assertEqual(
            bash(code, given).stdout,
            "brrainz.harmony,v1024.ebframework,githubcreaker.oldwounds",
        )

    def test_a_mod_changed_during_the_run_is_marked_for_workshop_py(self):
        with tempfile.TemporaryDirectory() as results:
            listed = Path(results) / "mods.tsv"
            listed.write_text(
                workshop.LIST_HEADER
                + "\nludeon.rimworld\tsteam 294100\t1.7\t\t1\tg\tas tested"
                + "\nSome.Mod\tworkshop 1\t1.0\t\t2\ts\tnew: not in the list\n"
            )
            code = run_sh_function("lower") + run_sh_function("mark_changed")
            code += 'RESULTS=$1; changed_in_run=; mark_changed Some.Mod; mark_changed ludeon.rimworld; echo "$changed_in_run"'
            done = bash(code, results)
            self.assertEqual(
                (done.returncode, done.stdout), (0, "Some.Mod, ludeon.rimworld\n")
            )
            rows = workshop.read_rows(listed, workshop.LIST_HEADER)
            assert rows is not None
            self.assertEqual(
                [row[6] for row in rows],
                [
                    "changed during the run: as tested",
                    "changed during the run: new: not in the list",
                ],
            )
            self.assertTrue(
                all(row[6].startswith(workshop.CHANGED_IN_RUN) for row in rows)
            )
            lines, *_ = workshop.record(None, rows, {"some.mod"})
            self.assertEqual(lines, [])

    def test_run_sh_names_the_list_release_toml_does(self):
        tests = settings().tests
        assert tests is not None
        self.assertEqual(tests.tested_mods, "Tests/InGame/tested-mods.tsv")
        self.assertIn("brrainz.harmony", {m.package_id for m in tests.base_mods})
        text = RUN_SH.read_text()
        self.assertIn("Tests/InGame/tested-mods.tsv", text)
        self.assertIn('"$ROOT/Tests/Release/workshop.py"', text)


class Workshop(unittest.TestCase):
    """workshop.py on this repository's own settings and list of the versions tested."""

    def test_the_committed_list_is_in_order(self):
        proj = workshop.project()
        rows = workshop.read_rows(proj.tested_path, workshop.MOD_HEADER)
        assert rows is not None
        self.assertEqual(rows[0][0], workshop.GAME_ID)
        self.assertEqual(rows, sorted(rows, key=workshop.order_key))
        self.assertTrue(
            all(row[1] and row[5] for row in rows),
            "every line has a source and a SHA-256",
        )

    def test_it_can_edit_the_settings(self):
        """Taking each mod out of each group, and adding a group, change only that in release.toml."""
        proj = workshop.project()
        tested = tomllib.loads(proj.text)
        for group in proj.tests.groups:
            for mod in group.mods:
                with self.subTest(group=group.name, item=mod.workshop_id):
                    _, config, _, _ = workshop.remove_from_settings(
                        proj, mod.workshop_id, group.name
                    )
                    assert config.tests is not None
                    self.assertNotIn(mod.workshop_id, {m.workshop_id for g in config.tests.groups if g.name == group.name for m in g.mods})  # fmt: skip
        text, _ = workshop.add_to_settings(
            proj, "zz-new", ("core",), [release.Mod("1", "a.b", "c")]
        )
        self.assertEqual(
            tomllib.loads(text)["tests"]["groups"][:-1], tested["tests"]["groups"]
        )


if __name__ == "__main__":
    unittest.main()
