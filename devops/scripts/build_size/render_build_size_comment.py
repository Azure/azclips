#!/usr/bin/env python3
"""Render the pull request comment for a run's BuildSize_Results.

Reads <results>/reports/<product>/<rid>/<variant>.json. With --baseline, main's published
dev/bench/size/data.js, the totals tables also show the change from the latest main build.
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


def change_cell(report: dict | None, old: dict | None, key: str) -> str:
    """The change from the baseline, or - when either side is missing."""
    if report is None or old is None:
        return "-"
    change = report[key] - old[key]
    return f"{signed_mib(change)} ({percent(change, old[key])})"


def render_comparison(reports: list[dict], baseline: list[dict]) -> str:
    """A table per install (Core, then Full), one row per RID, each size followed by its change."""
    current = {(item["rid"], item["variant"]): item for item in reports}
    base = {(item["rid"], item["variant"]): item for item in baseline}
    sections = []
    for variant, label in (("lean", "Core"), ("full", "Full")):
        rids = sorted({item["rid"] for item in reports if item["variant"] == variant})
        if not rids:
            continue
        lines = [f"### {label}", "", "| RID | Download | Δ | On disk | Δ |", "| --- | ---: | ---: | ---: | ---: |"]
        for rid in rids:
            report, old = current[(rid, variant)], base.get((rid, variant))
            lines.append(f"| {rid} | {mib(report['package_size'])} | {change_cell(report, old, 'package_size')} | "
                         f"{mib(report['disk_size'])} | {change_cell(report, old, 'disk_size')} |")
        sections.append("\n".join(lines))
    return "\n\n".join(sections)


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
    parser.add_argument("--baseline", type=Path, help="gh-pages dev/bench/size/data.js with main's published sizes")
    parser.add_argument("--build-info", type=Path, help="build.json written by the fetch script")
    parser.add_argument("--output", required=True, type=Path)
    args = parser.parse_args(argv)

    build = {}
    if args.build_info and args.build_info.is_file():
        build = json.loads(args.build_info.read_text(encoding="utf-8"))
    baseline = []
    if args.baseline:
        from publish_build_size import load_baseline  # imported here because it imports this module

        baseline = load_baseline(args.baseline)
    args.output.write_text(render_comment(load_reports(args.results), baseline, build), encoding="utf-8")
    return 0


if __name__ == "__main__":
    sys.exit(main())
