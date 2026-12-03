#!/usr/bin/env python3
"""Package-size CI orchestration; archives are measured by tools/PackageSize."""

import argparse
import json
import os
from pathlib import Path
import re
import shutil
import subprocess
import urllib.error
import urllib.parse
import urllib.request
import zipfile
from io import BytesIO


REPO = Path(__file__).resolve().parents[3]
DEFINITION = "archive-v1:regular-file-lengths;links-excluded;single-layer-expansion"


def run(command, cwd=REPO, env=None, capture=False):
    child_env = dict(os.environ if env is None else env)
    for key in list(child_env):
        if key in ("SYSTEM_ACCESSTOKEN", "GH_TOKEN", "GITHUB_TOKEN") or key.startswith("ENDPOINT_AUTH"):
            del child_env[key]
    return subprocess.run(
        [str(arg) for arg in command], cwd=cwd, env=child_env, check=True,
        text=True, stdout=subprocess.PIPE if capture else None,
    ).stdout


def sdk_version(source):
    return json.loads((Path(source) / "global.json").read_text(encoding="utf-8-sig"))["sdk"]["version"]


def measure(root, output, state="unsigned", commit=None, unsigned_report=None, sdk=None, build=None):
    command = [
        "dotnet", "run", "--project", REPO / "tools/PackageSize/Azclips.PackageSize.csproj",
        "--configuration", "Release", "--",
        "collect", "--root", root, "--output", output, "--state", state,
        "--sdk-version", sdk if sdk is not None else sdk_version(REPO),
    ]
    if commit:
        command.extend(["--source-commit", commit])
    if unsigned_report and Path(unsigned_report).is_file():
        command.extend(["--unsigned-report", unsigned_report])
    elif state == "signed":
        command.extend(["--provenance", Path(root) / "signing-provenance.json"])
    env = dict(os.environ)
    if commit:
        env["BUILD_SOURCEVERSION"] = commit
    if build:
        env.update({
            "SYSTEM_TEAMPROJECT": build["project"], "BUILD_DEFINITIONNAME": build["pipeline"],
            "BUILD_BUILDID": str(build["id"]), "BUILD_SOURCEBRANCH": build["branch"],
            "BUILD_REPOSITORY_URI": build["repository"],
        })
    run(command, env=env)


class SafeRedirect(urllib.request.HTTPRedirectHandler):
    def redirect_request(self, req, fp, code, msg, headers, newurl):
        if urllib.parse.urlsplit(newurl).scheme != "https":
            raise ValueError("Artifact redirects must retain HTTPS.")
        redirected = super().redirect_request(req, fp, code, msg, headers, newurl)
        if redirected and urllib.parse.urlsplit(req.full_url).netloc != urllib.parse.urlsplit(newurl).netloc:
            redirected.remove_header("Authorization")
        return redirected


class BuildApi:
    def __init__(self):
        collection = os.environ["SYSTEM_COLLECTIONURI"].rstrip("/") + "/"
        project = urllib.parse.quote(os.environ["SYSTEM_TEAMPROJECT"], safe="")
        self.base = f"{collection}{project}/_apis/build/"
        self.host = urllib.parse.urlsplit(collection).netloc
        self.token = os.environ.get("SYSTEM_ACCESSTOKEN", "")
        self.opener = urllib.request.build_opener(SafeRedirect())

    def read(self, url, binary=False):
        if not url.startswith("https://"):
            raise ValueError("Build artifact URLs must use HTTPS.")
        headers = {}
        if urllib.parse.urlsplit(url).netloc == self.host:
            headers["Authorization"] = f"Bearer {self.token}"
        with self.opener.open(urllib.request.Request(url, headers=headers), timeout=60) as response:
            data = response.read(64 * 1024 * 1024 + 1)
        if len(data) > 64 * 1024 * 1024:
            raise ValueError("Package-size evidence exceeded the download limit.")
        return data if binary else json.loads(data)

    def builds(self, branch):
        query = urllib.parse.urlencode({
            "branchName": branch, "statusFilter": "completed", "resultFilter": "succeeded",
            "queryOrder": "finishTimeDescending", "$top": "100", "api-version": "7.1",
        })
        return self.read(self.base + "builds?" + query)["value"]

    def artifact(self, build_id, name):
        query = urllib.parse.urlencode({"artifactName": name, "api-version": "7.1"})
        return self.read(self.base + f"builds/{int(build_id)}/artifacts?" + query)

    def report(self, build_id):
        artifact = self.artifact(build_id, "PackageSizesUnsigned")
        download = artifact["resource"]["downloadUrl"]
        with zipfile.ZipFile(BytesIO(self.read(download, binary=True))) as archive:
            matches = [entry for entry in archive.infolist() if entry.filename.split("/")[-1] == "sizes.json"]
            if len(matches) != 1 or matches[0].file_size > 128 * 1024 * 1024:
                raise ValueError("Expected one bounded package-size inventory.")
            return json.loads(archive.read(matches[0]))


def compatible(report, commit, sdk):
    if not isinstance(report, dict) or not isinstance(report.get("source"), dict):
        return False
    packages = report.get("packages", [])
    if not isinstance(packages, list) or not all(isinstance(p, dict) and isinstance(p.get("identity"), str) for p in packages):
        return False
    valid = (
        report.get("schemaVersion") == 1
        and report.get("measurementDefinition") == DEFINITION
        and report.get("signingState") == "unsigned"
        and report.get("source", {}).get("commit") == commit
        and report.get("sdkVersion") == sdk
        and bool(packages)
        and len({p["identity"] for p in packages}) == len(packages)
    )
    if not valid:
        return False
    return all(
        isinstance(p.get("downloadBytes"), int) and p["downloadBytes"] >= 0
        and isinstance(p.get("expandedBytes"), int) and p["expandedBytes"] >= 0
        and isinstance(p.get("files"), list)
        and all(isinstance(f, dict) and isinstance(f.get("bytes"), int) and f["bytes"] >= 0 for f in p["files"])
        and sum(f["bytes"] for f in p["files"]) == p["expandedBytes"]
        for p in packages
    )


def find_baseline(api, branch, commit, sdk):
    packages = None
    for build in api.builds(branch):
        if build.get("sourceVersion") != commit:
            continue
        try:
            report = api.report(build["id"])
            if compatible(report, commit, sdk):
                return {"report": report}
        except (OSError, ValueError, KeyError, TypeError, zipfile.BadZipFile):
            pass
        if packages is None:
            try:
                api.artifact(build["id"], "Final_Build_Distribution")
                packages = {"build": {
                    "id": build["id"], "pipelineId": build["definition"]["id"],
                    "pipeline": build["definition"]["name"], "project": build["project"]["name"],
                    "repository": build["repository"]["url"], "branch": branch,
                }}
            except (OSError, ValueError, KeyError, TypeError):
                pass
    return packages


def variable(name, value):
    value = str(value).replace("%", "%AZP25").replace("\r", "%0D").replace("\n", "%0A").replace("]", "%5D")
    print(f"##vso[task.setvariable variable={name};isOutput=true]{value}")


def resolve(output):
    merge = os.environ["BUILD_SOURCEVERSION"]
    if not re.fullmatch(r"[a-fA-F0-9]{40}", merge):
        raise ValueError("Expected a complete PR validation commit SHA.")
    if not re.fullmatch(r"refs/pull/\d+/merge", os.environ.get("BUILD_SOURCEBRANCH", "")):
        raise ValueError("Exact-target comparison requires the PR validation merge ref.")
    parents = run(["git", "show", "-s", "--format=%P", merge], capture=True).strip().split()
    if len(parents) != 2:
        raise ValueError("PR validation commit must have target and source parents.")
    commit = parents[0]
    pin = json.loads(run(["git", "show", f"{commit}:global.json"], capture=True))["sdk"]["version"]
    branch = os.environ["SYSTEM_PULLREQUEST_TARGETBRANCH"]
    if not branch.startswith("refs/heads/"):
        branch = "refs/heads/" + branch
    baseline = None
    try:
        baseline = find_baseline(BuildApi(), branch, commit, pin)
    except (OSError, ValueError, KeyError):
        print("Existing baseline evidence unavailable; packages will not be rebuilt.")
    output.mkdir(parents=True, exist_ok=True)
    context = {"commit": commit, "branch": branch, "sdkVersion": pin}
    report = baseline.get("report") if baseline else None
    build = baseline.get("build") if baseline else None
    context["baselineReady"] = report is not None
    if build:
        context["build"] = build
    (output / "context.json").write_text(json.dumps(context), encoding="utf-8")
    if report:
        cached = output / "cached"
        cached.mkdir(exist_ok=True)
        (cached / "sizes.json").write_text(json.dumps(report), encoding="utf-8")
    variable("TargetCommit", commit)
    variable("BaselinePackagesAvailable", str(build is not None).lower())
    if build:
        variable("BaselineBuildId", build["id"])
        variable("BaselinePipelineId", build["pipelineId"])


def collect_baseline(context, root):
    evidence = json.loads((context / "context.json").read_text(encoding="utf-8"))
    measure(root, context / "cached", commit=evidence["commit"],
            sdk=evidence["sdkVersion"], build=evidence["build"])
    evidence["baselineReady"] = True
    (context / "context.json").write_text(json.dumps(evidence), encoding="utf-8")


def compare(context, current, output):
    evidence = json.loads((context / "context.json").read_text(encoding="utf-8"))
    target = evidence["commit"]
    cached = context / "cached/sizes.json"
    project = REPO / "tools/PackageSize/Azclips.PackageSize.csproj"
    tool = ["dotnet", "run", "--project", project, "--configuration", "Release", "--"]
    if evidence.get("baselineReady", False):
        run(tool + [
            "compare", "--baseline", cached, "--current", current,
            "--baseline-commit", target, "--output", output,
        ])
        shutil.copy2(cached, output / "baseline-sizes.json")
    else:
        output.mkdir(parents=True, exist_ok=True)
        (output / "baseline-sizes.json").unlink(missing_ok=True)
        reason = "No compatible unsigned inventory or retained unsigned distribution is available for the exact target commit."
        (output / "comparison.json").write_text(json.dumps({
            "schemaVersion": 1, "status": "baseline-unavailable", "baselineCommit": target,
            "reason": reason, "current": json.loads(current.read_text(encoding="utf-8")),
        }), encoding="utf-8")
        (output / "summary.md").write_text(
            f"# PR package sizes\n\nBaseline unavailable for `{target}`. {reason}\n\n"
            "Current unsigned sizes are available in PackageSizesUnsigned. "
            "No packages were rebuilt and no deltas were calculated.\n", encoding="utf-8",
        )
    print(f"##vso[task.uploadsummary]{output / 'summary.md'}")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("command", choices=["collect", "resolve", "collect-baseline", "compare"])
    parser.add_argument("--root", type=Path)
    parser.add_argument("--output", type=Path, required=True)
    parser.add_argument("--state", choices=["unsigned", "signed"], default="unsigned")
    parser.add_argument("--unsigned-report", type=Path)
    parser.add_argument("--context", type=Path)
    parser.add_argument("--current", type=Path)
    args = parser.parse_args()
    for name in ("root", "output", "unsigned_report", "context", "current"):
        value = getattr(args, name)
        if value is not None:
            setattr(args, name, value.resolve())
    if args.command == "resolve":
        resolve(args.output)
    elif args.command == "collect-baseline":
        collect_baseline(args.output, args.root)
    elif args.command == "compare":
        compare(args.context, args.current, args.output)
    else:
        measure(args.root, args.output, args.state, unsigned_report=args.unsigned_report)
        print(f"##vso[task.uploadsummary]{args.output / 'summary.md'}")


if __name__ == "__main__":
    main()
