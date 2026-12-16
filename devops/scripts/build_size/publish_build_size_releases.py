#!/usr/bin/env python3
"""Write the releases the size dashboard marks on its charts.

Reads one JSON object per line (tag, commit, committed_at, published_at, url) and writes
dev/bench/size/releases.js. Each release is linked to the commit it was cut from, so the
dashboard can show which build a release's sizes belong to. Output is deterministic so an
unchanged release list produces no gh-pages commit.
"""

from __future__ import annotations

import argparse
import json
import re
import sys
from pathlib import Path

RELEASES_PATH = Path("dev") / "bench" / "size" / "releases.js"
PREFIX = "window.BUILD_SIZE_RELEASES = "
COMMIT = re.compile(r"^[0-9a-f]{40}\Z")
TAG = re.compile(r"^[A-Za-z0-9._-]+\Z")
FIELDS = ("tag", "commit", "committed_at", "published_at", "url")


def parse_releases(text: str) -> list[dict]:
    releases = {}
    for number, line in enumerate(text.splitlines(), 1):
        if not line.strip():
            continue
        try:
            item = json.loads(line)
        except ValueError:
            raise ValueError(f"line {number} is not JSON") from None
        if not isinstance(item, dict) or not all(isinstance(item.get(key), str) for key in FIELDS):
            raise ValueError(f"line {number} needs string fields {', '.join(FIELDS)}")
        if not TAG.match(item["tag"]) or not COMMIT.match(item["commit"]):
            raise ValueError(f"line {number} has an invalid tag or commit")
        releases[item["tag"]] = {key: item[key] for key in FIELDS}
    return sorted(releases.values(), key=lambda item: (item["committed_at"], item["tag"]))


def render(releases: list[dict]) -> str:
    return PREFIX + json.dumps(releases, indent=2, ensure_ascii=False) + ";\n"


def write(releases: list[dict], gh_pages: Path) -> bool:
    """Returns whether the file changed."""
    path = gh_pages / RELEASES_PATH
    content = render(releases)
    if path.is_file() and path.read_text(encoding="utf-8") == content:
        return False
    path.parent.mkdir(parents=True, exist_ok=True)
    with path.open("w", encoding="utf-8", newline="") as handle:
        handle.write(content)
    return True


def main(argv=None) -> int:
    parser = argparse.ArgumentParser(description="Write the size dashboard's release list.")
    parser.add_argument("--releases", required=True, type=Path, help="one JSON release per line")
    parser.add_argument("--gh-pages", required=True, type=Path, help="gh-pages checkout to update")
    args = parser.parse_args(argv)

    releases = parse_releases(args.releases.read_text(encoding="utf-8"))
    changed = write(releases, args.gh_pages)
    print(f"{'Updated' if changed else 'Nothing to change in'} {RELEASES_PATH.as_posix()} ({len(releases)} release(s)).")
    return 0


if __name__ == "__main__":
    sys.exit(main())
