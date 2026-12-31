"""Exercise the real Old Wounds hooks with synthetic logs and no game process."""

import argparse
import contextlib
import io
import os
import runpy
import subprocess
import sys
import tempfile
import tomllib
import unittest
from pathlib import Path
from types import SimpleNamespace
from unittest.mock import patch

GAME = Path(__file__).resolve().parents[1] / "InGame"
PROFILE = tomllib.loads((GAME / "runner.toml").read_text(encoding="utf-8"))


def write(path, text):
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_text(text, encoding="utf-8")


def scenario(mods, **fields):
    return SimpleNamespace(mods=mods, **fields)


def require(condition, message):
    if not condition:
        raise ValueError(message)


# Supply only the two imports used by the hooks. `test_repository` exercises
# the pinned runner and its option parser with `game --plan`.
with patch.dict(sys.modules, plan=SimpleNamespace(Scenario=scenario, require=require)):
    hooks = runpy.run_path(str(GAME / PROFILE["hooks"]))


def arguments(*args):
    parser = argparse.ArgumentParser()
    hooks["options"](parser)
    parser.set_defaults(
        config=[],
        scenarios=[],
        package=None,
        record_mods=False,
        without_dlc=[],
        headless=False,
        window=False,
    )
    return parser.parse_args(args)


class Hooks(unittest.TestCase):
    def setUp(self):
        self.root = Path(self.enterContext(tempfile.TemporaryDirectory())).resolve()
        self.work = self.root / "shots"
        self.enterContext(contextlib.redirect_stdout(io.StringIO()))
        self.enterContext(patch.dict(os.environ))
        for key in ("COLONISTS", "RAIDERS", "TICKS"):
            os.environ.pop("OW_PERF_" + key, None)
        self.launch = SimpleNamespace(config="core", name="main", args=[])
        self.runplan = SimpleNamespace(
            inputs=GAME,
            assets=self.root / "InGame",
            savedata=self.root / "savedata",
            results=self.root / "results",
            selected=["core"],
            extras={},
            scenarios={
                "main": scenario(["$mod"]),
                "remove": scenario(list(PROFILE["scenario"]["remove"]["mods"])),
            },
            exit_grace=PROFILE.get("exit_grace", 15),
            proj=SimpleNamespace(
                tests=SimpleNamespace(expansion_skips={}, mod_skips={})
            ),
        )

    def test_combat_extended_language_errors(self):
        class Records(list):
            early = 1

        own = "GenericAmmo-Gun_Revolver already has short hash."
        startup = (0, ["An error before the game starts"])

        def count(
            name,
            *messages,
            mods=("CETeam.CombatExtended",),
            level="ERROR",
            caller="Verse.ShortHashGiver.GiveShortHash",
        ):
            launch = SimpleNamespace(name=name, mods=list(mods))
            records = Records([startup])
            log = ""
            for message in messages:
                lines = [message, f"    at {caller}()"]
                records.append((len(log), lines))
                log += (
                    f"2026-12-29 18:48:47.015 {level} [Verse] "
                    + "\n".join(lines)
                    + "\n"
                )
            return hooks["errors"](launch, log, records)

        self.assertEqual(count("language", own, own), [])
        for family in ("Drugs", "Meal", "Medicine", "RawFood"):
            self.assertEqual(
                count("language", f"Generic{family} already has short hash."), []
            )
        for message in (
            "GenericUnrelatedThing already has short hash.",
            "GenericAmmo- already has short hash.",
            "Exception: " + own,
        ):
            self.assertEqual(
                count("language", message), ["1 error record(s) in the log"]
            )
        self.assertTrue(count("language", own, caller="OtherMod.GiveShortHash"))
        self.assertTrue(count("language", own, level="FATAL"))
        self.assertEqual(
            count(
                "language",
                own,
                "Cut already has short hash.",
                "Exception: " + own + " x",
            ),
            ["2 error record(s) in the log"],
        )
        # None leaves the count to the runner.
        self.assertIsNone(count("german", own))
        self.assertIsNone(count("language", own, mods=["other.mod"]))

    def test_benchmark_timeout_default_and_explicit_override(self):
        run = self.runplan
        run.args = arguments("--perf", "1")
        os.environ.pop("OW_TEST_TIMEOUT", None)
        hooks["prepare"](run)
        self.assertEqual(int(run.timeout), 900)
        os.environ["OW_TEST_TIMEOUT"] = "1200"
        hooks["prepare"](run)
        self.assertEqual(int(run.timeout), 1200)

    def test_large_benchmark_has_a_colony_of_at_least_100(self):
        run = self.runplan
        os.environ.pop("OW_TEST_TIMEOUT", None)
        run.args = arguments("--perf", "1")
        hooks["prepare"](run)
        # The loader's own sizes, 40 colonists against 80 raiders.
        self.assertEqual(run.scenarios["perf-setup"].args, [])
        run.args = arguments("--perf", "1", "--large")
        hooks["prepare"](run)
        self.assertEqual(int(run.timeout), 1800)
        for name in ("perf-setup", "perf-on-1", "perf-off-1", "perf-probe"):
            self.assertEqual(
                run.scenarios[name].args,
                ["-owperfcolonists=100", "-owperfraiders=200", "-owperfticks=5000"],
            )
        with patch.dict(os.environ, OW_PERF_COLONISTS="150"):
            hooks["prepare"](run)
            self.assertIn("-owperfcolonists=150", run.scenarios["perf-setup"].args)
        with (
            patch.dict(os.environ, OW_PERF_COLONISTS="99"),
            self.assertRaisesRegex(ValueError, "at least 100 colonists"),
        ):
            hooks["prepare"](run)

    def test_missing_battle_logs_leave_no_pair(self):
        self.runplan.args = arguments("--perf", "2")
        self.assertEqual(hooks["matching_saves"](self.runplan, "core"), {})

    def test_benchmark_cannot_record_mod_versions(self):
        # --plan and --record-mods are mutually exclusive at the CLI.
        self.runplan.args = arguments("--perf", "1")
        self.runplan.args.record_mods = True
        with self.assertRaisesRegex(ValueError, "no tests, package or recording"):
            hooks["prepare"](self.runplan)

    def test_invalid_options(self):
        for args, reason in (
            (["--grouped"], "with --preview"),
            (["--mouse", "10", "--preview", "shots"], "--mouse X,Y"),
            (["--preview", "shots", "--headless"], "needs graphics"),
            (["--perf", "0"], "1 through 99"),
            (["--perf", "1", "--window"], "without --window"),
            (["--large"], "--large with --perf"),
            (["--large", "--preview", "shots"], "--large with --perf"),
            (["--perf", "1", "--without-dlc", "Biotech"], "--without-dlc"),
            (["--preview", "shots", "--without-dlc", "Biotech"], "--without-dlc"),
        ):
            with self.subTest(args=args):
                # Exercise the actual argument parser through the pinned launcher.
                done = subprocess.run(
                    [sys.executable, "-I", "Tests/run.py", "game", "--plan", *args],
                    cwd=GAME.parents[1],
                    capture_output=True,
                    text=True,
                    timeout=180,
                    check=False,
                )
                self.assertEqual(done.returncode, 2, done.stdout + done.stderr)
                self.assertIn(reason, done.stdout + done.stderr)

    def test_pairs_matching_battles_and_moves_coverage(self):
        run = self.runplan
        run.args = arguments("--perf", "2")
        hooks["prepare"](run)
        self.assertEqual(run.exit_grace, 15)
        for name, battle in (("on-1", "830"), ("off-1", "799"), ("off-2", "830")):
            write(
                run.results / f"core-perf-{name}.log",
                f"[OWTEST] PERF stats battle={battle}\n",
            )
        self.assertEqual(
            hooks["matching_saves"](run, "core"),
            {"on": "OWPerf_After_perf-on-1", "off": "OWPerf_After_perf-off-2"},
        )
        self.launch.name = "main"
        original = run.savedata / "owtest-coverage.tsv"
        write(original, "report")
        hooks["after"](run, self.launch)
        self.assertFalse(original.exists())
        self.assertEqual((run.results / "core-coverage.tsv").read_text(), "report")

    def test_loads_only_matched_battles_and_probes_the_on_save(self):
        run = self.runplan
        run.args = arguments("--perf", "2")
        with patch.dict(
            os.environ, OW_PERF_COLONISTS="9", OW_PERF_RAIDERS="18", OW_PERF_TICKS="600"
        ):
            hooks["prepare"](run)
        self.assertTrue(run.args.headless)
        self.assertEqual(
            list(run.scenarios)[1:5],
            ["perf-on-1", "perf-off-1", "perf-off-2", "perf-on-2"],
        )
        self.assertIn("$mod", run.scenarios["perf-on-1"].mods)
        self.assertNotIn("$mod", run.scenarios["perf-off-1"].mods)
        self.assertEqual(
            run.scenarios["perf-setup"].args,
            ["-owperfcolonists=9", "-owperfraiders=18", "-owperfticks=600"],
        )

        def launch_args(name):
            self.launch.name = name
            self.launch.args = []
            self.launch.measure = False
            hooks["before"](run, self.launch)
            self.assertTrue(self.launch.measure)
            return self.launch.args

        # Only the last battle in a log counts. Ignore missing or aborted runs.
        write(
            run.results / "core-perf-on-1.log",
            "[OWTEST] PERF a battle=799\n[OWTEST] PERF b battle=830\n",
        )
        write(run.results / "core-perf-off-1.log", "[OWTEST] PERF a battle=799\n")
        write(run.results / "core-perf-on-2.log", "aborted\n")
        self.assertEqual(launch_args("perf-load-on-1"), [])
        write(run.results / "core-perf-off-2.log", "[OWTEST] PERF a battle=830\n")
        self.assertEqual(launch_args("perf-on-1"), [])
        for name, save in (("on-2", "on-1"), ("off-1", "off-2"), ("probe", "on-1")):
            with self.subTest(name=name):
                self.assertEqual(
                    launch_args("perf-load-" + name),
                    ["-owperfsave=OWPerf_After_perf-" + save],
                )

    def test_reports_benchmark_failure(self):
        run = self.runplan
        run.args = arguments("--perf", "1")
        run.names = ["perf-setup", "perf-on-1", "perf-off-1"]
        with patch.object(subprocess, "call", return_value=1) as report:
            with self.assertRaisesRegex(ValueError, "Benchmark reporting failed"):
                hooks["finish"](run)
            report.assert_called_once_with(
                ["bash", run.inputs / "report.sh", run.results, "core", *run.names]
            )
            run.args = arguments()
            hooks["finish"](run)
            self.assertEqual(report.call_count, 1)

    def test_preview_and_screenshot_paths(self):
        run = self.runplan
        main = run.scenarios["main"]
        run.args = arguments(
            "--preview", str(self.work), "--mouse", "120,50", "--grouped"
        )
        hooks["prepare"](run)
        self.assertEqual(run.screen, (1920, 1200))
        self.assertEqual(run.scenarios, {"preview": main})
        self.launch.name = "preview"
        self.launch.args = []
        hooks["before"](run, self.launch)
        folder = self.work / "core"
        self.assertTrue(folder.is_dir())
        self.assertEqual(
            self.launch.args,
            [f"-owtestshots={folder}", "-owpreviewmouse=120,50", "-owpreviewgrouped"],
        )
        for name in ("second.png", "first.png", "notes.txt"):
            (folder / name).touch()
        with contextlib.redirect_stdout(io.StringIO()) as out:
            hooks["after"](run, self.launch)
        self.assertEqual(
            out.getvalue().splitlines(),
            [
                f"Screenshot folder: {folder}",
                f"Screenshot: {folder}/first.png",
                f"Screenshot: {folder}/second.png",
            ],
        )
        self.launch.name = "main"
        run.args = arguments("--shots", str(self.work / "bad=path"))
        with self.assertRaisesRegex(ValueError, "screenshot path"):
            hooks["before"](run, self.launch)
        self.assertFalse((self.work / "bad=path").exists())

    def test_shots_keep_normal_scenarios_and_clear_stale_coverage(self):
        run = self.runplan
        run.args = arguments("--shots", str(self.work))
        hooks["prepare"](run)
        self.assertEqual(run.scenarios["remove"].mods, ["$extras", "owtest.plain"])
        run.extras["other.mod"] = self.root / "extra"
        hooks["prepare"](run)
        self.assertEqual(
            run.scenarios["remove"].mods, ["brrainz.harmony", "$extras", "owtest.plain"]
        )
        for name, shots in [
            ("load", False),
            ("german", True),
            ("language", True),
            ("main", True),
        ]:
            with self.subTest(name=name):
                self.launch.name = name
                self.launch.args = []
                hooks["before"](run, self.launch)
                self.assertEqual(
                    self.launch.args,
                    [f"-owtestshots={self.work}/core"] if shots else [],
                )
        stale = run.results / "core-coverage.tsv"
        write(stale, "previous run")
        hooks["after"](run, self.launch)
        self.assertFalse(stale.exists())

    def test_skip_scan_checks_the_shared_reporter_against_release_rules(self):
        write(
            self.runplan.assets / "Harness/Check.cs",
            'testChecks.Skip(\n    "optional", "not installed");',
        )
        with self.assertRaisesRegex(ValueError, "optional"):
            hooks["validate"](self.runplan)
        self.runplan.proj.tests.mod_skips = {"optional": ["example.mod"]}
        hooks["validate"](self.runplan)

    def test_skip_scan_ignores_generated_code(self):
        for directory in ("bin", "obj"):
            write(
                self.runplan.assets / "Harness" / directory / "Generated.cs",
                '"SKIP generated: test"',
            )
        hooks["validate"](self.runplan)
        write(self.runplan.assets / "Harness/Real.cs", '"SKIP missing: test"')
        with self.assertRaisesRegex(ValueError, "missing"):
            hooks["validate"](self.runplan)
