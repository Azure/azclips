#!/usr/bin/env python3
"""Add one main commit's build sizes to the gh-pages size dashboard data.

Appends an entry to dev/bench/size/data.js in the format the benchmark dashboards use
(see devops/scripts/benchmark/publish_benchmark_dashboard.py). Sizes are in bytes. There
are three series: the download size and the size on disk of each install, and the size on
disk of each component. Publishing a commit again changes nothing, and a commit older than
what is already published is not inserted, so charts stay in order.
"""

from __future__ import annotations

import argparse
import json
import sys
import time
from datetime import datetime, timezone
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent.parent / "benchmark"))

from benchmark_results import format_data_js, parse_data_js, warn  # noqa: E402
from publish_benchmark_dashboard import commit_entry  # noqa: E402
from render_build_size_comment import load_reports  # noqa: E402

DATA_PATH = Path("dev") / "bench" / "size" / "data.js"
TOOL = "customSmallerIsBetter"
UNIT = "bytes"
DOWNLOAD, DISK, COMPONENT = "Download size", "Size on disk", "Component size on disk"
LABELS = {"lean": "Core", "full": "Full"}


def label(report: dict) -> str:
    return f"{LABELS.get(report['variant'], report['variant'])} {report['rid']}"


def series_benches(reports: list[dict]) -> dict[str, list[dict]]:
    ordered = sorted(reports, key=lambda item: (item["rid"], item["variant"] != "lean"))
    series = {DOWNLOAD: [], DISK: [], COMPONENT: []}
    for report in ordered:
        series[DOWNLOAD].append({"name": label(report), "value": report["package_size"], "unit": UNIT})
        series[DISK].append({"name": label(report), "value": report["disk_size"], "unit": UNIT})
        for item in report.get("components") or []:
            series[COMPONENT].append(
                {"name": f"{label(report)} / {item['name']}", "value": item["disk_size"], "unit": UNIT})
    return series


def _time(value) -> datetime | None:
    if not isinstance(value, str):
        return None
    try:
        parsed = datetime.fromisoformat(value.replace("Z", "+00:00"))
    except ValueError:
        return None
    return parsed if parsed.tzinfo else parsed.replace(tzinfo=timezone.utc)


def add_entries(data: dict, reports: list[dict], commit: dict, date_ms: int) -> bool:
    """Append this commit to each series. Returns whether anything changed."""
    changed = False
    commit_time = _time(commit.get("timestamp"))
    for name, benches in series_benches(reports).items():
        if not benches:
            continue
        entries = data["entries"].setdefault(name, [])
        existing = next((entry for entry in entries if isinstance(entry, dict)
                         and (entry.get("commit") or {}).get("id") == commit["id"]), None)
        if existing is not None:
            # A rerun can recover distributions a partial build missed; published values stay as they were.
            present = {bench.get("name") for bench in existing.get("benches") or []}
            missing = [bench for bench in benches if bench["name"] not in present]
            if missing:
                existing["benches"] = (existing.get("benches") or []) + missing
                changed = True
            else:
                print(f"{name}: {commit['id'][:7]} is already published.")
            continue
        published = [entry.get("commit") or {} for entry in entries if isinstance(entry, dict)]
        later = [time for time in (_time(item.get("timestamp")) for item in published) if time]
        if commit_time and any(time > commit_time for time in later):
            warn(f"{name} already shows a later commit, so {commit['id'][:7]} is not inserted.")
            continue
        entries.append({"commit": commit, "date": date_ms, "tool": TOOL, "benches": benches})
        changed = True
    if changed:
        data["lastUpdate"] = date_ms
    return changed


def publish(reports: list[dict], gh_pages: Path, commit: dict, date_ms: int, repo_url: str) -> bool:
    path = gh_pages / DATA_PATH
    if path.is_file():
        data = parse_data_js(path.read_text(encoding="utf-8"))
    else:
        data = {"lastUpdate": date_ms, "repoUrl": repo_url, "entries": {}}
    if not add_entries(data, reports, commit, date_ms):
        return False
    path.parent.mkdir(parents=True, exist_ok=True)
    with path.open("w", encoding="utf-8", newline="") as handle:
        handle.write(format_data_js(data))
    return True


def load_baseline(data_js: Path) -> list[dict]:
    """Reports (rid, variant, package_size, disk_size) from the latest published entry."""
    if not data_js.is_file():
        return []
    try:
        data = parse_data_js(data_js.read_text(encoding="utf-8"))
    except ValueError as exc:
        warn(f"Ignoring the size baseline: {exc}")
        return []
    latest = {}
    for series, key in ((DOWNLOAD, "package_size"), (DISK, "disk_size")):
        entries = [item for item in data["entries"].get(series, []) if isinstance(item, dict)
                   and isinstance(item.get("date"), (int, float))]
        if not entries:
            continue
        for bench in max(entries, key=lambda item: item["date"]).get("benches") or []:
            name, value = bench.get("name"), bench.get("value")
            parts = name.split(" ", 1) if isinstance(name, str) else []
            if len(parts) == 2 and parts[0] in LABELS.values() and isinstance(value, (int, float)):
                variant = "lean" if parts[0] == "Core" else "full"
                latest.setdefault((parts[1], variant), {"rid": parts[1], "variant": variant})[key] = int(value)
    return [item for item in latest.values() if {"package_size", "disk_size"} <= item.keys()]


def install_dashboard(gh_pages: Path) -> bool:
    """Copy the dashboard page next to data.js. Returns whether it changed."""
    source = Path(__file__).resolve().parent / "dashboard" / "index.html"
    target = gh_pages / DATA_PATH.parent / "index.html"
    content = source.read_bytes()
    if target.is_file() and target.read_bytes() == content:
        return False
    target.parent.mkdir(parents=True, exist_ok=True)
    target.write_bytes(content)
    return True


def main(argv=None) -> int:
    parser = argparse.ArgumentParser(description="Publish one commit's build sizes to gh-pages.")
    parser.add_argument("--results", required=True, type=Path, help="extracted BuildSize_Results/reports directory")
    parser.add_argument("--gh-pages", required=True, type=Path, help="gh-pages checkout to update")
    parser.add_argument("--commit-json", required=True, type=Path, help="GitHub commits API response")
    parser.add_argument("--repo-url", required=True, help="repository URL recorded in a new data.js")
    args = parser.parse_args(argv)

    commit = commit_entry(json.loads(args.commit_json.read_text(encoding="utf-8")))
    reports = load_reports(args.results)
    if not reports:
        print("No size reports to publish.")
        return 0
    changed = publish(reports, args.gh_pages, commit, int(time.time() * 1000), args.repo_url)
    if install_dashboard(args.gh_pages):
        print(f"Updated {(DATA_PATH.parent / 'index.html').as_posix()}.")
    print(f"{'Updated' if changed else 'Nothing to change in'} {DATA_PATH.as_posix()} for {commit['id'][:7]}.")
    return 0


if __name__ == "__main__":
    sys.exit(main())
