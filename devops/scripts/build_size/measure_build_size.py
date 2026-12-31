#!/usr/bin/env python3
"""Measure the size of the CLI distribution archives of one Azure Pipelines run.

--archives holds the downloaded distribution artifacts (any depth). Every azcli[-lean]
archive found there (.tar.gz or .zip) is measured and written to
<out>/reports/<product>/<rid>/<variant>.json, together with <out>/metadata.json and a
Markdown summary.

Two sizes are recorded, in bytes:
  package_size  the size of the archive file, which is what users download.
  disk_size     the apparent size of the installed content: the sum of the byte lengths
                of the regular files in the archive. It is read from the archive
                metadata without extracting, and it excludes filesystem block overhead,
                so it is the same on every agent.

Links are never followed. A symlink counts as 0 bytes, and a tar hardlink is counted
once because only its first member holds the data. Content under Extensions/<name>/ is
attributed to that extension and everything else to the core runtime.

"""

from __future__ import annotations

import argparse
import json
import os
import posixpath
import re
import stat
import sys
import tarfile
import urllib.parse
import zipfile
from pathlib import Path

SCHEMA = 1
PRODUCT = "CLI"
EXTENSION_PREFIX = "Microsoft.Azure.Azclips.Extensions."
CORE_NAME = "(core runtime)"
RIDS = ("linux-musl-arm64", "linux-musl-x64", "linux-arm64", "linux-x64",
        "win-arm64", "win-x64", "macos-arm64", "macos-x86_64")
ARCHIVE = re.compile(
    r"^azcli(?P<lean>-lean)?-.+?-(?P<rid>" + "|".join(RIDS) + r")\.(?:tar\.gz|zip)\Z")
EXTENSION_PATH = re.compile(r"^Extensions/([^/]+)/")


def warn(message: object) -> None:
    """Report a non-fatal problem in the log format of the CI system running the script."""
    text = " ".join(str(message).split()).replace("##vso[", "##vso_[")
    if os.environ.get("TF_BUILD"):
        print(f"##vso[task.logissue type=warning]{text}", flush=True)
    else:
        print(f"warning: {text}", file=sys.stderr, flush=True)


def safe_path(name: str) -> str | None:
    """The member's path relative to the archive root, or None when it escapes the root."""
    path = posixpath.normpath(name.replace("\\", "/"))
    if path in (".", "") or path.startswith("/") or path == ".." or path.startswith("../"):
        return None
    return path


def tar_files(path: Path):
    """Yield (path, size) for each regular file; links and directories are skipped."""
    with tarfile.open(path, "r:*") as archive:
        for member in archive:
            if member.isreg():
                yield member.name, member.size


def zip_files(path: Path):
    """Yield (path, size) for each regular file; symlinks (stored as files) count as 0 bytes."""
    with zipfile.ZipFile(path) as archive:
        for info in archive.infolist():
            if info.is_dir():
                continue
            mode = info.external_attr >> 16
            yield info.filename, 0 if stat.S_ISLNK(mode) else info.file_size


def measure_archive(path: Path) -> dict:
    """Measure one archive. Returns the report written to reports/."""
    match = ARCHIVE.match(path.name)
    if not match:
        raise ValueError(f"{path.name} is not a recognised CLI archive name")
    files = zip_files(path) if path.name.endswith(".zip") else tar_files(path)

    components: dict[str, dict] = {}
    total_bytes = total_files = 0
    for name, size in files:
        relative = safe_path(name)
        if relative is None:
            warn(f"Skipping an unsafe path in {path.name}: {name!r}")
            continue
        extension = EXTENSION_PATH.match(relative)
        if extension:
            key = extension.group(1).removeprefix(EXTENSION_PREFIX)
            kind = "extension"
        else:
            key, kind = CORE_NAME, "core"
        component = components.setdefault(key, {"name": key, "kind": kind, "disk_size": 0, "file_count": 0})
        component["disk_size"] += size
        component["file_count"] += 1
        total_bytes += size
        total_files += 1

    ordered = sorted(components.values(), key=lambda item: (item["kind"] != "core", -item["disk_size"], item["name"]))
    return {
        "schema": SCHEMA,
        "product": PRODUCT,
        "rid": match.group("rid"),
        "variant": "lean" if match.group("lean") else "full",
        "archive": path.name,
        "package_size": path.stat().st_size,
        "disk_size": total_bytes,
        "file_count": total_files,
        "components": ordered,
    }


def find_archives(root: Path) -> list[Path]:
    return sorted(path for path in root.rglob("*") if path.is_file() and ARCHIVE.match(path.name))


def report_path(out: Path, report: dict) -> Path:
    return out / "reports" / report["product"] / report["rid"] / f"{report['variant']}.json"


def build_metadata(environ) -> dict:
    """Describe this run. The GitHub workflows never trust it."""
    build_id = environ.get("BUILD_BUILDID", "")
    collection = environ.get("SYSTEM_COLLECTIONURI", "").rstrip("/")
    project = environ.get("SYSTEM_TEAMPROJECT", "")
    pull_request = environ.get("SYSTEM_PULLREQUEST_PULLREQUESTNUMBER", "")
    build_url = ""
    if build_id.isdigit() and collection and project:
        build_url = f"{collection}/{urllib.parse.quote(project)}/_build/results?buildId={build_id}"
    return {
        "schema": SCHEMA,
        "buildId": int(build_id) if build_id.isdigit() else None,
        "buildUrl": build_url,
        "reason": environ.get("BUILD_REASON", ""),
        "sourceBranch": environ.get("BUILD_SOURCEBRANCH", ""),
        "commit": environ.get("SYSTEM_PULLREQUEST_SOURCECOMMITID") or environ.get("BUILD_SOURCEVERSION", ""),
        "pullRequest": int(pull_request) if pull_request.isdigit() else None,
    }


def mib(value: int) -> str:
    return f"{value / 1048576:,.2f} MiB"


def signed_mib(value: int) -> str:
    return "0" if value == 0 else f"{value / 1048576:+,.2f} MiB"


def render_summary(reports: list[dict]) -> str:
    """Markdown for the build summary: totals per archive, then Core against Full per RID."""
    lines = ["## Build size", ""]
    if not reports:
        return "\n".join(lines + ["No distribution archives were measured.", ""])
    lines += ["| RID | Install | Download (`package_size`) | On disk (`disk_size`) | Files |",
              "| --- | --- | ---: | ---: | ---: |"]
    for report in sorted(reports, key=lambda item: (item["rid"], item["variant"] != "lean")):
        label = "Core" if report["variant"] == "lean" else "Full"
        lines.append(f"| {report['rid']} | {label} | {mib(report['package_size'])} | "
                     f"{mib(report['disk_size'])} | {report['file_count']:,} |")
    lines.append("")

    by_rid: dict[str, dict[str, dict]] = {}
    for report in reports:
        by_rid.setdefault(report["rid"], {})[report["variant"]] = report
    for rid, variants in sorted(by_rid.items()):
        core, full = variants.get("lean"), variants.get("full")
        lines += [f"<details><summary>{rid}: on-disk size by component</summary>", ""]
        lines += ["| Component | Core | Full | Full − Core |", "| --- | ---: | ---: | ---: |"]
        sizes: dict[str, list[int | None]] = {}
        for index, report in enumerate((core, full)):
            for item in (report or {}).get("components", []):
                sizes.setdefault(item["name"], [None, None])[index] = item["disk_size"]
        for name, (core_size, full_size) in sorted(sizes.items(), key=lambda pair: (pair[0] != CORE_NAME, -max(s or 0 for s in pair[1]), pair[0])):
            delta = signed_mib((full_size or 0) - (core_size or 0)) if core and full else "-"
            lines.append(f"| {name} | {mib(core_size) if core_size is not None else '-'} | "
                         f"{mib(full_size) if full_size is not None else '-'} | {delta} |")
        lines += ["", "</details>", ""]
    return "\n".join(lines)


def main(argv=None) -> int:
    parser = argparse.ArgumentParser(description="Measure CLI distribution archive sizes.")
    parser.add_argument("--archives", required=True, type=Path, help="directory holding the downloaded artifacts")
    parser.add_argument("--out", required=True, type=Path, help="BuildSize_Results directory")
    parser.add_argument("--summary-out", type=Path, help="Markdown summary file (default: <out>/summary.md)")
    args = parser.parse_args(argv)

    archives = find_archives(args.archives) if args.archives.is_dir() else []
    if not archives:
        warn(f"No CLI distribution archives were found under {args.archives}.")
    reports = []
    for archive in archives:
        try:
            report = measure_archive(archive)
        except (EOFError, OSError, ValueError, tarfile.TarError, zipfile.BadZipFile) as error:
            warn(f"Could not measure {archive.name}: {error}")
            continue
        target = report_path(args.out, report)
        target.parent.mkdir(parents=True, exist_ok=True)
        target.write_text(json.dumps(report, indent=2) + "\n", encoding="utf-8")
        reports.append(report)
        print(f"{archive.name}: package {report['package_size']:,} B, disk {report['disk_size']:,} B")

    args.out.mkdir(parents=True, exist_ok=True)
    (args.out / "metadata.json").write_text(json.dumps(build_metadata(os.environ), indent=2) + "\n", encoding="utf-8")
    summary = args.summary_out or args.out / "summary.md"
    summary.parent.mkdir(parents=True, exist_ok=True)
    summary.write_text(render_summary(reports), encoding="utf-8")
    print(f"Measured {len(reports)} archive(s).")
    return 0


if __name__ == "__main__":
    sys.exit(main())
