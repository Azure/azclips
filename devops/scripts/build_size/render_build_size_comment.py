#!/usr/bin/env python3
"""Render the pull request comment for a run's BuildSize_Results.

Reads <results>/reports/<product>/<rid>/<variant>.json. With --baseline, main's published
dev/bench/size/data.js, the totals tables also show the change from the latest main build.
"""

from __future__ import annotations

import argparse
import json
import re
import sys
from pathlib import Path

from measure_build_size import CORE_NAME, RIDS, mib, render_summary, signed_mib, warn

MARKER = "<!-- build-size-results -->"


COMPONENT_NAME = re.compile(r"[A-Za-z0-9][A-Za-z0-9._-]{0,99}")


def _size(value) -> bool:
    return isinstance(value, int) and not isinstance(value, bool) and value >= 0


def sanitize_report(report) -> dict | None:
    """Keep only values this tool can have produced, since a fork's build writes the reports.

    The comment is posted by the bot, so free text from a report must not reach it. Returns
    None for a report that is not usable, and drops components with unrecognised names.
    """
    if not isinstance(report, dict):
        return None
    rid, variant = report.get("rid"), report.get("variant")
    if rid not in RIDS or variant not in ("lean", "full"):
        return None
    if not all(_size(report.get(key)) for key in ("package_size", "disk_size", "file_count")):
        return None
    items = report.get("components", [])
    if not isinstance(items, list):
        warn(f"Ignoring {rid} {variant} report: components must be a list.")
        return None
    components = []
    for item in items:
        name = item.get("name") if isinstance(item, dict) else None
        if isinstance(name, str) and (name == CORE_NAME or COMPONENT_NAME.fullmatch(name)) and _size(item.get("disk_size")) \
                and item.get("kind") in ("core", "extension") and _size(item.get("file_count")):
            components.append({key: item[key] for key in ("name", "kind", "disk_size", "file_count")})
        else:
            warn(f"Ignoring a component with an unrecognised name or size in {rid} {variant}.")
    return {"rid": rid, "variant": variant, "package_size": report["package_size"],
            "disk_size": report["disk_size"], "file_count": report["file_count"], "components": components}


def load_reports(root: Path) -> list[dict]:
    reports = []
    for path in sorted(root.glob("*/*/*.json")) if root.is_dir() else []:
        try:
            report = sanitize_report(json.loads(path.read_text(encoding="utf-8")))
        except (OSError, ValueError):
            continue
        if report:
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
