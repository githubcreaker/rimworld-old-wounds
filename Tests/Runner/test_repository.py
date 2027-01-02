"""Old Wounds' release settings and launch plans. No game or Steam installation needed."""

import json
import os
import re
import subprocess
import sys
import tempfile
import tomllib
import unittest
import xml.etree.ElementTree as ET
from pathlib import Path

TESTS = Path(__file__).resolve().parents[1]
ROOT = TESTS.parent
GAME = TESTS / "InGame"
CONFIG = tomllib.loads((TESTS / "Release/release.toml").read_text(encoding="utf-8"))
PROFILE = tomllib.loads((GAME / "runner.toml").read_text(encoding="utf-8"))
TEST = CONFIG["tests"]
EXPANSIONS = ["Royalty", "Ideology", "Biotech", "Anomaly", "Odyssey"]
HARMONY = "brrainz.harmony"
MOD = "githubcreaker.OldWounds"
PLAIN = "owtest.plain"
HARNESS = "owtest.harness"


def tools(*args):
    # Use the same verified revision as a real run, even without a sibling checkout.
    done = subprocess.run(
        [sys.executable, "-I", "Tests/run.py", *args],
        cwd=ROOT,
        text=True,
        capture_output=True,
        env={
            k: v
            for k, v in os.environ.items()
            if not k.startswith(("OW_TEST", "OW_PERF_"))
        },
        timeout=180,
        check=False,
    )
    if done.returncode:
        raise AssertionError(done.stdout + done.stderr)
    return done.stdout


def plan(*args):
    launches = []
    for line in tools("game", "--plan", *args).splitlines():
        if " -> " not in line:
            continue
        launch, _, mods = line.split(" | ")
        config, scenario, _, harness = launch.split()
        if scenario != harness:
            raise AssertionError(f"Unexpected scenario alias: {line}")
        launches.append((config, scenario, mods.split(", ")))
    return launches


class Settings(unittest.TestCase):
    def test_publication_metadata(self):
        self.assertEqual(
            CONFIG["mod"]["metadata"],
            {
                "name": "Old Wounds",
                "github": "githubcreaker/rimworld-old-wounds",
                "manifest_branch": "main",
                "preview_ratio": [16, 9],
            },
        )

    def test_selected_icon_artwork(self):
        self.assertEqual(
            CONFIG["mod"]["copies"]["About/ModIcon.png"],
            "Assets/Icons/ModIcon.png",
        )

    def test_old_wounds_profile(self):
        self.assertIs(TEST["standard_configs"], True)
        self.assertEqual(PROFILE["hooks"], "hooks.py")
        self.assertEqual(PROFILE["prefix"], "OW")
        self.assertEqual(PROFILE["dll_field"], "oldwounds")
        self.assertTrue(PROFILE["ignore_workshop_duplicates"])
        self.assertTrue(PROFILE.get("check_mod_order", True))

    def test_every_skip_the_harness_can_log_is_listed(self):
        logged = set()
        for code in GAME.glob("*/*.cs"):
            logged.update(
                re.findall(
                    r'\btestChecks\.Skip\(\s*"([^"]+)"',
                    code.read_text(encoding="utf-8"),
                )
            )
        # The settings page is skipped only in a headless game. Releases draw it.
        self.assertEqual(logged, set(TEST["skips"]) | {"the settings page"})

    def test_seven_configurations_and_six_scenarios(self):
        self.assertEqual(
            {
                key: value
                for key, value in TEST["configs"].items()
                if key not in ("core", "all")
            },
            {name: [name] for name in EXPANSIONS},
        )
        self.assertEqual(
            TEST["scenarios"],
            ["main", "load", "german", "language", "remove", "reinstall"],
        )
        self.assertEqual(TEST["without_mod"], ["remove"])
        self.assertEqual(TEST["runner_mods"], [HARNESS, PLAIN])
        self.assertEqual(
            PROFILE["local"], {"OWTest_Harness": "Harness", "OWTest_Plain": "Plain"}
        )
        for folder, pid in [("Harness", HARNESS), ("Plain", PLAIN)]:
            self.assertEqual(
                ET.parse(GAME / folder / "About/About.xml")
                .findtext("packageId", "")
                .lower(),
                pid,
            )
        self.assertEqual(
            TEST["groups"][0],
            {"name": "baseline", "configs": ["core", "all", *EXPANSIONS]},
        )

    def test_psycasts_runs_with_royalty_alone_and_with_all_expansions(self):
        groups = {group["name"]: group["configs"] for group in TEST["groups"]}
        self.assertEqual(groups["psycasts"], ["Royalty", "all"])

    def test_quality_colors_runs_its_checks_on_core_and_all(self):
        group = next(g for g in TEST["groups"] if g["name"] == "quality-colors")
        self.assertEqual(group["configs"], ["core", "all"])
        (item,) = group["mods"]
        self.assertEqual(item["workshop_id"], "3513846773")
        self.assertEqual(
            TEST["skips"]["the Quality Colors checks"],
            {"mods": [item["package_id"].lower()]},
        )

    def test_only_main_starts_a_new_colony(self):
        self.assertFalse(PROFILE["defaults"]["quick"])
        self.assertEqual(PROFILE["scenario"]["main"], {"quick": True})
        for child, parent in [
            ("load", "main"),
            ("german", "main"),
            ("language", "main"),
            ("remove", "main"),
            ("reinstall", "remove"),
        ]:
            sc = PROFILE["scenario"][child]
            self.assertEqual(sc["parent"], parent)
            self.assertFalse(sc.get("quick"))

    def test_only_german_starts_in_another_language(self):
        scenarios = PROFILE["scenario"]
        self.assertNotIn("language", PROFILE["defaults"])
        self.assertEqual(
            {
                name: sc["language"]
                for name, sc in scenarios.items()
                if "language" in sc
            },
            {"german": "German (Deutsch)"},
        )
        self.assertEqual(PROFILE["overlays"], {"OWTest_Harness/Languages": "Languages"})
        # The overlay gives the harness the tests' German. The mod ships none of it.
        files = [p for p in (GAME / "Languages").rglob("*") if p.is_file()]
        german = GAME / "Languages/German/Keyed/OldWounds.xml"
        self.assertEqual([p for p in files if p.name != ".DS_Store"], [german])
        english = (
            ROOT / CONFIG["mod"]["folder"] / "Languages/English/Keyed/OldWounds.xml"
        )
        keys = {node.tag for node in ET.parse(german).getroot()}
        self.assertEqual(len(keys), 8)
        self.assertIn("OldWounds.Settings.Title", keys)
        self.assertNotIn("OldWounds.CauseLine", keys)
        # The scenario needs some texts left in English.
        self.assertLess(keys, {node.tag for node in ET.parse(english).getroot()})

    def test_language_switch_and_both_loaders_use_the_shared_checks(self):
        self.assertIs(PROFILE["check_language"], True)
        self.assertNotIn("switch_language", PROFILE["defaults"])
        self.assertEqual(
            {
                name: sc["switch_language"]
                for name, sc in PROFILE["scenario"].items()
                if "switch_language" in sc
            },
            {"language": "German (Deutsch)"},
        )
        # The full harness inherits the shared sources. The plain loader
        # needs language checks and reporting alone, even for a removal without Harmony.
        plain = "TestLanguage.cs;TestLog.cs;TestChecks.cs"
        for folder, sources in (("Harness", None), ("Plain", plain)):
            project = ET.parse(GAME / folder / f"OWTest{folder}.csproj")
            self.assertEqual(
                project.findtext(".//TestBuildTargets"),
                "$(RimWorldCommonTests)/InGame/Harness.targets",
            )
            self.assertIsNotNone(project.find("Import[@Project='$(TestBuildTargets)']"))
            self.assertEqual(project.findtext(".//HarnessSources"), sources)

    def test_mod_build_uses_harmony_and_keeps_symbols_outside_release(self):
        project = ET.parse(ROOT / CONFIG["build"]["project"])
        self.assertEqual(project.findtext(".//RimWorldUseHarmony"), "true")
        self.assertEqual(project.findtext(".//RimWorldKeepDebugSymbols"), "true")
        self.assertEqual(
            [item.get("Include") for item in project.iter("InternalsVisibleTo")],
            ["OWTestHarness"],
        )

    def test_only_the_full_harness_references_the_mod_and_harmony(self):
        plain = ET.parse(GAME / "Plain/OWTestPlain.csproj")
        self.assertFalse(plain.findall(".//ProjectReference"))
        self.assertFalse(plain.findall(".//Reference"))
        harness = ET.parse(GAME / "Harness/OWTestHarness.csproj")
        self.assertEqual(
            [
                (item.get("Include"), item.findtext("Private"))
                for item in harness.iter("ProjectReference")
            ],
            [("../../../" + CONFIG["build"]["project"], "false")],
        )
        self.assertEqual(
            [
                (item.get("Include"), item.get("HintPath"), item.get("Private"))
                for item in harness.iter("Reference")
            ],
            [("0Harmony", "$(HarmonyAssembly)", "false")],
        )

    def test_examples_compile_the_modders_guide_against_the_built_dll(self):
        project = ET.parse(TESTS / "Examples/OWExamples.csproj")
        self.assertEqual(
            [item.get("Include") for item in project.iter("Example")],
            ["../../MODDERS.md"],
        )
        self.assertEqual(
            project.findtext(".//ExampleUsings"),
            "System,OldWounds,RimWorld.Planet,Verse",
        )
        self.assertEqual(
            project.findtext(".//ExampleModDll"),
            "$(MSBuildThisFileDirectory)../../Old Wounds/1.7/Assemblies/OldWounds.dll",
        )
        self.assertFalse(project.findall(".//ProjectReference"))

    def test_coverage_lists_are_embedded_in_the_harness(self):
        project = ET.parse(GAME / "Harness/OWTestHarness.csproj")
        resources = {
            node.get("LogicalName"): node.get("Include")
            for node in project.iter("EmbeddedResource")
        }
        for name in ("coverage.tsv", "coverage-mods.tsv"):
            self.assertEqual(resources[name], name)
            self.assertTrue((GAME / "Harness" / name).is_file())


class Workshop(unittest.TestCase):
    def test_workshop_record_path_and_harmony_dependency(self):
        self.assertEqual(TEST["tested_mods"], "Tests/InGame/tested-mods.tsv")
        self.assertEqual(
            TEST["base_mods"],
            [{"workshop_id": "2009463077", "package_id": HARMONY, "name": "Harmony"}],
        )
        self.assertTrue((ROOT / TEST["tested_mods"]).is_file())

    def test_it_can_edit_the_settings(self):
        # validate adds a probe group and tries every real group removal in memory.
        count = sum(len(g["configs"]) for g in TEST["groups"]) * len(TEST["scenarios"])
        groups = sum(len(g["configs"]) for g in TEST["groups"])
        starts = count - (groups - 2)
        report = tools("validate")
        self.assertIn(f"{count} results in {starts} processes", report)
        self.assertIn(f"{starts} launches", report)


class Runner(unittest.TestCase):
    def test_only_main_and_load_share_outside_the_two_controls(self):
        data = json.loads(tools("game", "--plan-json"))
        self.assertEqual(data, json.loads(tools("game", "--batch", "--plan-json")))
        separate = json.loads(tools("game", "--standalone", "--plan-json"))
        self.assertEqual((separate["scenarios"], separate["processes"]), (42, 42))
        self.assertEqual((data["scenarios"], data["processes"]), (42, 37))
        self.assertEqual(
            [
                (p["config"], p["scenarios"])
                for p in data["plan"]
                if len(p["scenarios"]) > 1
            ],
            [(name, ["main", "load"]) for name in EXPANSIONS],
        )

    def test_both_german_paths_reuse_one_english_save_per_configuration(self):
        data = json.loads(
            tools(
                "game",
                "--plan-json",
                "--config",
                "core",
                "--config",
                "all",
                "german",
                "language",
            )
        )
        self.assertEqual(
            [(p["config"], p["scenarios"]) for p in data["plan"]],
            [
                (config, [scenario])
                for config in ("core", "all")
                for scenario in ("main", "german", "language")
            ],
        )

    def test_baseline_removes_harmony_with_old_wounds(self):
        expected = []
        for name in ("core", "all", *EXPANSIONS):
            for scenario in (
                "main",
                "load",
                "german",
                "language",
                "remove",
                "reinstall",
            ):
                mods = [PLAIN] if scenario == "remove" else [HARMONY, MOD, HARNESS]
                expected.append((name, scenario, mods))
        self.assertEqual(plan(), expected)

    def test_reinstall_keeps_harmony_and_extras_for_the_plain_loader(self):
        with tempfile.TemporaryDirectory() as tmp:
            flags = []
            for name in ("example.first", "example.second"):
                folder = Path(tmp) / name
                (folder / "About").mkdir(parents=True)
                (folder / "About/About.xml").write_text(
                    f"<ModMetaData><packageId>{name}</packageId></ModMetaData>",
                    encoding="utf-8",
                )
                flags.extend(["--with-mod", str(folder)])
            launches = plan("--config", "Biotech", *flags, "reinstall")
        common = [HARMONY, "example.first", "example.second"]
        self.assertEqual(
            launches,
            [
                ("Biotech", "main", [*common, MOD, HARNESS]),
                ("Biotech", "remove", [*common, PLAIN]),
                ("Biotech", "reinstall", [*common, MOD, HARNESS]),
            ],
        )

    def test_grouped_preview_is_one_core_launch(self):
        with tempfile.TemporaryDirectory() as tmp:
            self.assertEqual(
                plan("--preview", tmp, "--grouped", "--mouse", "720,274"),
                [("core", "preview", [HARMONY, MOD, HARNESS])],
            )
            self.assertEqual(list(Path(tmp).iterdir()), [])

    def test_benchmark_alternates_sides_and_probes_with_old_wounds(self):
        names = [
            "setup",
            "on-1",
            "off-1",
            "off-2",
            "on-2",
            "load-on-1",
            "load-off-1",
            "load-off-2",
            "load-on-2",
            "probe",
            "load-probe",
        ]
        expected = []
        for name in names:
            on = name not in ("setup", "off-1", "off-2", "load-off-1", "load-off-2")
            expected.append(
                (
                    "core",
                    "perf-" + name,
                    [HARMONY, MOD, PLAIN] if on else [HARMONY, PLAIN],
                )
            )
        self.assertEqual(plan("--perf", "2"), expected)


if __name__ == "__main__":
    unittest.main()
