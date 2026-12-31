"""Old Wounds' screenshot, coverage and battle benchmark conventions."""

import os
import re
import subprocess
from pathlib import Path

from plan import Scenario, require

# The scenarios that take screenshots.
SHOTS = ("main", "german", "language", "preview")

# The battle of --perf --large. OW_PERF_COLONISTS, OW_PERF_RAIDERS and OW_PERF_TICKS
# still change it, but it keeps a colony of at least LARGE_COLONY.
LARGE = {"COLONISTS": "100", "RAIDERS": "200", "TICKS": "5000"}
LARGE_COLONY = 100

# Combat Extended makes these definitions as the game starts, and again where the
# language changes without a restart, which the game logs as an error for each.
VERSE_ERROR = re.compile(r"\d{4}-\d\d-\d\d [0-9:.]+ +ERROR \[Verse\] ")
COMBAT_EXTENDED = re.compile(
    r"Generic(?:Ammo-\S+|Drugs|Meal|Medicine|RawFood) already has short hash\."
)


def options(parser):
    modes = parser.add_mutually_exclusive_group()
    modes.add_argument("--preview", type=Path)
    modes.add_argument("--shots", type=Path)
    modes.add_argument("--perf", type=int, metavar="N")
    parser.add_argument("--large", action="store_true")
    parser.add_argument("--mouse", metavar="X,Y")
    parser.add_argument("--grouped", action="store_true")


def prepare(run):
    a = run.args
    if a.mouse or a.grouped:
        require(
            a.preview and (not a.mouse or re.fullmatch(r"\d+,\d+", a.mouse)),
            "Use --mouse X,Y and --grouped with --preview",
        )
    require(not a.large or a.perf is not None, "Use --large with --perf")
    if run.extras:
        run.scenarios["remove"].mods.insert(0, "brrainz.harmony")
    if not a.preview and a.perf is None:
        return
    require(
        not a.without_dlc,
        "Use --config instead of --without-dlc with --preview or --perf",
    )
    require(
        not (a.record_mods or a.package or a.scenarios or len(a.config) > 1),
        "Use one configuration and no tests, package or recording with --preview or --perf",
    )
    run.selected = a.config or ["core"]
    if a.preview:
        require(not a.headless, "The preview needs graphics")
        run.screen = (1920, 1200)
        run.scenarios = {"preview": run.scenarios["main"]}
        return
    require(
        not a.window and 1 <= a.perf <= 99, "Use --perf 1 through 99 without --window"
    )
    a.headless = True
    run.timeout = os.environ.get("OW_TEST_TIMEOUT") or (1800 if a.large else 900)
    args = []
    for key, large in LARGE.items():
        if value := os.environ.get("OW_PERF_" + key) or (a.large and large):
            require(re.fullmatch("[1-9][0-9]*", value), f"Invalid OW_PERF_{key}")
            require(
                not a.large or key != "COLONISTS" or int(value) >= LARGE_COLONY,
                f"--large needs at least {LARGE_COLONY} colonists",
            )
            args.append(f"-owperf{key.lower()}={value}")
    names = ["perf-setup"]
    for kind in ("", "load-"):
        for i in range(1, a.perf + 1):
            for mode in ("on", "off") if i % 2 else ("off", "on"):
                names.append(f"perf-{kind}{mode}-{i}")
    names.extend(["perf-probe", "perf-load-probe"])
    run.scenarios = {}
    for name in names:
        setup = name == "perf-setup"
        mods = ["brrainz.harmony", "$extras"]
        if not setup and "-off-" not in name:
            mods.append("$mod")
        run.scenarios[name] = Scenario(
            [*mods, "owtest.plain"],
            quick=setup,
            args=args,
            parent="" if setup else "perf-setup",
        )


def matching_saves(run, config):
    matches = {}
    for mode in ("on", "off"):
        for i in range(1, run.args.perf + 1):
            label = f"perf-{mode}-{i}"
            log = run.results / f"{config}-{label}.log"
            try:
                text = log.read_text(errors="replace")
            except FileNotFoundError:
                continue
            battles = re.findall(r"\[OWTEST\] PERF .* battle=(\S+)", text)
            if battles:
                matches.setdefault(battles[-1], {}).setdefault(
                    mode, "OWPerf_After_" + label
                )
    return next((pair for pair in matches.values() if len(pair) == 2), {})


def before(run, launch):
    a = run.args
    if a.perf:
        launch.measure = True
        if launch.name.startswith("perf-load-"):
            pair = matching_saves(run, launch.config)
            if pair:
                launch.args.append(
                    "-owperfsave=" + pair["off" if "-off-" in launch.name else "on"]
                )
    if launch.name in SHOTS and (a.preview or a.shots):
        folder = (a.preview or a.shots).resolve() / launch.config
        require("=" not in str(folder), "The game can't use '=' in the screenshot path")
        folder.mkdir(parents=True, exist_ok=True)
        launch.args.append(f"-owtestshots={folder}")
        if a.mouse:
            launch.args.append("-owpreviewmouse=" + a.mouse)
        if a.grouped:
            launch.args.append("-owpreviewgrouped")


def after(run, launch):
    if launch.name == "main":
        coverage = run.savedata / "owtest-coverage.tsv"
        result = run.results / f"{launch.config}-coverage.tsv"
        result.unlink(missing_ok=True)
        if coverage.is_file():
            coverage.replace(result)
            print(f"Coverage report: {result}", flush=True)
    if launch.name in SHOTS and (run.args.preview or run.args.shots):
        folder = (run.args.preview or run.args.shots).resolve() / launch.config
        print(f"Screenshot folder: {folder}", flush=True)
        for path in sorted(folder.glob("*.png")):
            print(f"Screenshot: {path}", flush=True)


def errors(launch, text, records):
    """Leave Combat Extended's own errors out of the count, in the one scenario that makes it log them."""
    if launch.name != "language" or "ceteam.combatextended" not in {
        mod.lower() for mod in launch.mods
    }:
        return None
    others = [
        lines
        for start, lines in records[records.early :]
        if not (
            VERSE_ERROR.match(text, start)
            and COMBAT_EXTENDED.fullmatch(lines[0])
            and any(
                "at Verse.ShortHashGiver.GiveShortHash(" in line for line in lines[1:]
            )
        )
    ]
    return [f"{len(others)} error record(s) in the log"] if others else []


def finish(run):
    if run.args.perf:
        status = subprocess.call(
            ["bash", run.inputs / "report.sh", run.results, run.selected[0], *run.names]
        )
        require(not status, "Benchmark reporting failed")


def validate(run):
    """Every SKIP a release can produce needs a rule. Headless-only checks never skip in a release."""
    logged = set()
    for path in run.assets.rglob("*.cs"):
        if {"bin", "obj"}.intersection(path.relative_to(run.assets).parts):
            continue
        code = path.read_text(encoding="utf-8")
        logged.update(re.findall(r'"SKIP ([^:"]+):', code))
        logged.update(re.findall(r'\btestChecks\.Skip\(\s*"([^"]+)"', code))
    listed = set(run.proj.tests.expansion_skips) | set(run.proj.tests.mod_skips)
    different = (logged - {"the settings page"}) ^ listed
    require(
        not different,
        f"Mismatch between harness skips and tests.skips: {sorted(different)}",
    )
