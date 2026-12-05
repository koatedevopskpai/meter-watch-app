"""Print the evidence summary from an Investigator report.

Use this instead of copying counts by hand into the evidence file.
"""

from __future__ import annotations

import json
import sys
from pathlib import Path


def main(path: Path) -> int:
    report = json.loads(path.read_text(encoding="utf-8"))
    results = report.get("results", [])

    should_pass = [result for result in results if not result.get("expectedFailure", False)]
    controls = [result for result in results if result.get("expectedFailure", False)]
    passed = sum(1 for result in should_pass if result.get("passed"))
    controls_passed = sum(1 for result in controls if result.get("passed"))
    checked = sum(result.get("numbersChecked", 0) for result in should_pass)
    grounded = sum(result.get("numbersGrounded", 0) for result in should_pass)

    print(f"Should pass: {passed}/{len(should_pass)}")
    print(
        f"Controls: {controls_passed} passed, "
        f"{len(controls) - controls_passed} reproduced the failure"
    )
    print(f"Grounded numbers: {grounded}/{checked}")
    print(f"Total cost: ${report.get('totalCostUsd', 0.0):.6f}")
    return 0


if __name__ == "__main__":
    if len(sys.argv) != 2:
        print("usage: report_summary.py <report.json>", file=sys.stderr)
        raise SystemExit(2)
    raise SystemExit(main(Path(sys.argv[1])))
