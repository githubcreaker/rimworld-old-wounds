"""Keep the injury checklist in step with the source and the in-game checks."""

import csv
import re
import unittest
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
HARNESS = ROOT / "Tests/InGame/Harness"
DOC = (ROOT / "INJURY-SOURCES.md").read_text(encoding="utf-8")


def codes(cell):
    return re.findall(r"`([^`]+)`", cell)


def tables():
    """Read rows by their header so moving a section does not change coverage."""
    header = None
    for line in DOC.splitlines():
        if not line.startswith("|"):
            header = None
            continue
        cells = [part.strip() for part in line.strip("|").split("|")]
        if header is None:
            header = cells[0]
        elif not cells[0].startswith("---"):
            yield header, cells


SOURCES = [row for header, row in tables() if header == "Source"]


def members(path, declaration):
    """Read a simple enum or array initializer up to its closing brace."""
    source = path.read_text(encoding="utf-8")
    return source.split(declaration, 1)[1].split("{", 1)[1].split("}", 1)[0]


class InjurySources(unittest.TestCase):
    def test_source_rows_and_checks(self):
        harness = "\n".join(
            p.read_text(encoding="utf-8") for p in HARNESS.rglob("*.cs")
        )
        checks = set(
            re.findall(
                r"\b(?:void|bool|Map|Pawn|Hediff|Explosion|string)\s+(\w+)\s*\(",
                harness,
            )
        )
        self.assertTrue(SOURCES)
        for row in SOURCES:
            with self.subTest(source=row[0]):
                self.assertEqual(len(row), 6)
                self.assertTrue(
                    all(row), "Include expected behavior and limits for other mods"
                )
                self.assertTrue(codes(row[1]), "Name the game or mod entry point")
                if row[5] not in {"Manual", "Probe", "Review"}:
                    names = codes(row[5])
                    self.assertTrue(
                        names, "Name a harness check or give the review status"
                    )
                    self.assertFalse(
                        set(names) - checks, f"Unknown harness check in {row[5]}"
                    )

    def test_evidence_and_contexts(self):
        path = ROOT / "Source/OldWounds/WoundCause.cs"
        expected = set()
        for name in ("Evidence", "WoundContext"):
            body = members(path, "public enum " + name)
            expected.update(re.findall(r"^\s*(\w+)\s*(?=,|=|$)", body, re.MULTILINE))
        self.assertEqual({code for row in SOURCES for code in codes(row[2])}, expected)

    def test_game_patches(self):
        # The game harness independently compares this list with Harmony's patches.
        body = members(HARNESS / "OWTestHarness.cs", "[] Patched =")
        methods = re.findall(r'\(typeof\((\w+)\),\s*"(\w+)"\)', body)
        self.assertGreater(len(methods), 0)
        self.assertEqual(len(methods), body.count("typeof("))
        documented = {code for row in SOURCES for code in codes(row[1])}
        self.assertEqual(
            {f"{owner}.{method}" for owner, method in methods} - documented, set()
        )

    def test_combat_extended_patches(self):
        body = members(
            HARNESS / "CombatExtendedChecks.cs", "[] CombatExtendedPatched ="
        )
        methods = re.findall(r'"(\w+\.\w+)"', body)
        self.assertTrue(methods)
        self.assertEqual(2 * len(methods), body.count('"'))
        documented = {
            code
            for row in SOURCES
            if "Combat Extended" in row[0]
            for code in codes(row[1])
        }
        self.assertEqual(set(methods) - documented, set())

    def test_recorded_conditions(self):
        with (HARNESS / "coverage.tsv").open(encoding="utf-8", newline="") as file:
            rows = csv.reader(file, delimiter="\t")
            expected = [
                (r[0], r[1])
                for r in rows
                if len(r) >= 4 and r[3].startswith("recorded")
            ]
        actual = []
        for header, row in tables():
            if header == "Package":
                package = "ludeon.rimworld" + (
                    "" if row[0] == "Core" else "." + row[0].lower()
                )
                actual.extend((package, name) for name in codes(row[1]))
        self.assertCountEqual(actual, expected)

    def test_fishing_outcomes(self):
        body = members(HARNESS / "SourceChecks.cs", "[] FishAccidents =")
        documented = [
            code
            for header, row in tables()
            if header == "Outcome"
            for code in codes(row[0])
        ]
        self.assertCountEqual(documented, re.findall(r'"(\w+)"', body))
