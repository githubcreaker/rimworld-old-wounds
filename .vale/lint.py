"""Run the mod's shared Vale checks, keeping paths relative to the caller."""

import os
import sys
from pathlib import Path

if __name__ == "__main__":
    launcher = Path(__file__).resolve().parents[1] / "Tests/run.py"
    args = sys.argv[1:]
    flags = [args.pop(0)] if args[:1] == ["--dev"] else []
    os.execv(sys.executable, [sys.executable, "-IB", launcher, *flags, "vale", *args])
