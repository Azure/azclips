#!/usr/bin/env python3
"""Render the pull request comment for a run's BuildSize_Results.

Reads <results>/reports/<product>/<rid>/<variant>.json. With --baseline, a directory of the
same layout, the totals table also shows the change from the baseline.
"""

from __future__ import annotations

import argparse
import json
import sys
from pathlib import Path

from measure_build_size import mib, render_summary, signed_mib

MARKER = "<!-- build-size-results -->"


def load_reports(root: Path) -> list[dict]:
    reports = []
    for path in sorted(root.glob("*/*/*.json")) if root.is_dir() else []:
        try:
            report = json.loads(path.read_text(encoding="utf-8"))
        except (OSError, ValueError):
            continue
        if isinstance(report, dict) and {"rid", "variant", "package_size", "disk_size"} <= report.keys():
            reports.append(report)
    return reports


def percent(change: int, base: int) -> str:
    return f"{change / base * 100:+.2f}%" if base else "n/a"


def render_comparison(reports: list[dict], baseline: list[dict]) -> str:
    base = {(item["rid"], item["variant"]): item for item in baseline}
    lines = ["| RID | Install | Download | Δ | On disk | Δ |", "| --- | --- | ---: | ---: | ---: | ---: |"]
    for report in sorted(reports, key=lambda item: (item["rid"], item["variant"] != "lean")):
        old = base.get((report["rid"], report["variant"]))
        deltas = ["-", "-"]
        if old:
            deltas = [f"{signed_mib(report[key] - old[key])} ({percent(report[key] - old[key], old[key])})"
                      for key in ("package_size", "disk_size")]
        label = "Core" if report["variant"] == "lean" else "Full"
        lines.append(f"| {report['rid']} | {label} | {mib(report['package_size'])} | {deltas[0]} | "
                     f"{mib(report['disk_size'])} | {deltas[1]} |")
    return "\n".join(lines)


def render_comment(reports: list[dict], baseline: list[dict], build: dict) -> str:
    lines = [MARKER, "## Build size", ""]
    if not reports:
        lines.append("No distribution archives were measured.")
    else:
        if baseline:
            lines.append("Change is against the latest `main` build.")
        else:
            lines.append("No baseline from `main` is available yet, so no change is shown.")
        lines += ["", render_comparison(reports, baseline), ""]
        # Reuse the per-component tables from the build summary.
        details = render_summary(reports).split("\n", 2)[-1]
        lines.append(details[details.find("<details>"):] if "<details>" in details else "")
    commit, url = build.get("commit") or "", build.get("buildUrl") or ""
    if commit and url:
        lines.append(f"_Commit `{commit[:7]}` · [Azure DevOps run]({url})_")
    return "\n".join(lines).rstrip() + "\n"


def main(argv=None) -> int:
    parser = argparse.ArgumentParser(description="Render the build size pull request comment.")
    parser.add_argument("--results", required=True, type=Path, help="extracted BuildSize_Results/reports directory")
    parser.add_argument("--baseline", type=Path, help="reports directory of the baseline build")
    parser.add_argument("--build-info", type=Path, help="build.json written by the fetch script")
    parser.add_argument("--output", required=True, type=Path)
    args = parser.parse_args(argv)

    build = {}
    if args.build_info and args.build_info.is_file():
        build = json.loads(args.build_info.read_text(encoding="utf-8"))
    baseline = load_reports(args.baseline) if args.baseline else []
    args.output.write_text(render_comment(load_reports(args.results), baseline, build), encoding="utf-8")
    return 0


if __name__ == "__main__":
    sys.exit(main())
