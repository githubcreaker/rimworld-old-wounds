"""Exercise the local benchmark report with small saved measurements."""

import os
import subprocess
import tempfile
import unittest
from pathlib import Path

REPORT = Path(__file__).resolve().parents[1] / "InGame/report.sh"


def report(samples):
    with tempfile.TemporaryDirectory() as tmp:
        root = Path(tmp)
        names = []
        for name, message in samples.items():
            scenario = "perf-" + name
            names.append(scenario)
            if message is None:
                continue
            (root / f"core-{scenario}.log").write_text(
                f"[OWTEST] {message} scenario={scenario}\n", encoding="utf-8"
            )
            (root / f"stdout-core-{scenario}.txt").write_text(
                "  3145728 maximum resident set size\n", encoding="utf-8"
            )
        return subprocess.run(
            ["bash", REPORT, root, "core", *names],
            check=True,
            capture_output=True,
            text=True,
            timeout=15,
            env=dict(os.environ, LC_ALL="C"),
        ).stdout


class BenchmarkReport(unittest.TestCase):
    def test_medians_use_the_same_battle_and_exclude_the_probe(self):
        result = report(
            {
                "on-1": "PERF oldwounds=on battle=A wall_ms=14",
                "off-1": "PERF oldwounds=off battle=B wall_ms=1000",
                "off-2": "PERF oldwounds=off battle=A wall_ms=10",
                "on-2": "PERF oldwounds=on battle=A wall_ms=12",
                "probe": "PERF oldwounds=probe battle=A wall_ms=700",
            }
        )
        self.assertIn("2 runs with Old Wounds and 1 without", result)
        self.assertRegex(result, r"wall_ms\s+13\.0\s+10\.0\s+\+3\.0")
        self.assertRegex(result, r"peak_rss_mb\s+3\.0\s+3\.0")

    def test_reports_ticks_per_second_and_the_slowest_ticks(self):
        result = report(
            {
                "on-1": "PERF oldwounds=on battle=A fighters=303 colonists=103"
                " fought_ticks=4500 ticks=5000 tps=98.5 tick_p50_ms=8.125"
                " tick_max_ms=60.5 slow_ticks=40",
                "off-1": "PERF oldwounds=off battle=A tps=100 tick_p50_ms=8"
                " tick_max_ms=62 slow_ticks=41",
                "probe": "PROBE total ticks_ms=80 own_tick_p50_ms=0.01"
                " own_tick_p99_ms=0.2 own_tick_max_ms=0.9",
            }
        )
        self.assertIn("303 fighters, 5000 ticks", result)
        self.assertIn("103 of the fighters are colonists", result)
        self.assertIn("went on for 4500 ticks", result)
        self.assertRegex(result, r"tps\s+98\.5\s+100\.0\s+-1\.5 \(-1\.5%\)")
        self.assertRegex(result, r"tick_p50_ms\s+8\.1[23]\s+8\.00\s+\+0\.1[23]")
        self.assertRegex(result, r"slow_ticks\s+40\.0\s+41\.0")
        self.assertIn(
            "0.01 ms at the median, 0.2 ms at the 99th percentile and 0.9 ms", result
        )

    def test_no_percentage_of_a_heap_that_shrank(self):
        result = report(
            {
                "on-1": "PERF oldwounds=on battle=A heap_growth_mb=20",
                "off-1": "PERF oldwounds=off battle=A heap_growth_mb=-50",
            }
        )
        self.assertRegex(
            result, r"heap_growth_mb\s+20\.0\s+-50\.0\s+\+70\.0\s+20\.0 to"
        )

    def test_missing_and_different_battles_do_not_create_a_comparison(self):
        result = report(
            {
                "on-1": "PERF oldwounds=on battle=A wall_ms=14",
                "off-1": "PERF oldwounds=off battle=B wall_ms=13",
                "off-2": None,
            }
        )
        self.assertIn("nothing to compare", result)
        self.assertIn("no load results", result)

    def test_load_report_identifies_different_colonies(self):
        result = report(
            {
                "load-on-1": "LOAD oldwounds=on state=A save=first load_ms=130",
                "load-off-1": "LOAD oldwounds=off state=B save=second load_ms=110",
            }
        )
        self.assertIn("first", result)
        self.assertIn("second", result)
        self.assertIn("compare with care", result)
        self.assertRegex(result, r"load_ms\s+130\.00\s+110\.00")
