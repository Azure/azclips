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


def measure(root, output, state="unsigned", source=REPO, commit=None, unsigned_report=None):
    command = [
        "dotnet", "run", "--project", REPO / "tools/PackageSize/Azclips.PackageSize.csproj",
        "--configuration", "Release", "--",
        "collect", "--root", root, "--output", output, "--state", state,
        "--sdk-version", sdk_version(source),
    ]
    if commit:
        command.extend(["--source-commit", commit])
    if unsigned_report and Path(unsigned_report).is_file():
        command.extend(["--unsigned-report", unsigned_report])
    elif state == "signed":
        command.extend(["--provenance", Path(root) / "signing-provenance.json"])
    env = dict(os.environ)
    if commit:
        env["BUILD_SOURCEBRANCH"] = os.environ.get("SYSTEM_PULLREQUEST_TARGETBRANCH", "")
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

    def report(self, build_id):
        url = self.base + f"builds/{int(build_id)}/artifacts?artifactName=PackageSizesUnsigned&api-version=7.1"
        artifact = self.read(url)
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
    for build in api.builds(branch):
        if build.get("sourceVersion") != commit:
            continue
        try:
            report = api.report(build["id"])
            if compatible(report, commit, sdk):
                return report
        except (OSError, ValueError, KeyError, TypeError, zipfile.BadZipFile):
            continue
    return None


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
    report = None
    try:
        report = find_baseline(BuildApi(), branch, commit, pin)
    except (OSError, ValueError, KeyError):
        print("Existing baseline evidence unavailable; building the exact target revision.")
    output.mkdir(parents=True, exist_ok=True)
    (output / "context.json").write_text(json.dumps({"commit": commit, "branch": branch, "sdkVersion": pin}), encoding="utf-8")
    if report:
        cached = output / "cached"
        cached.mkdir()
        (cached / "sizes.json").write_text(json.dumps(report), encoding="utf-8")
    variable("TargetCommit", commit)
    variable("BaselineReady", str(report is not None).lower())


def prepare(source, commit):
    if not re.fullmatch(r"[a-fA-F0-9]{40}", commit):
        raise ValueError("Expected a complete target commit SHA.")
    if source.exists():
        raise ValueError("Baseline worktree must be a new directory.")
    registered = run(["git", "worktree", "list", "--porcelain"], capture=True)
    if any(line.startswith("worktree ") and Path(line[9:]).resolve() == source.resolve()
           for line in registered.splitlines()):
        # A previous agent may have cleaned the directory without unregistering it.
        run(["git", "worktree", "remove", source])
    run(["git", "worktree", "add", "--detach", source, commit])
    source.with_name(f".{source.name}.package-size-owner").write_text(str(REPO.resolve()), encoding="utf-8")


def cleanup(source):
    if not source.exists():
        return
    marker = source.with_name(f".{source.name}.package-size-owner")
    if not marker.is_file() or marker.read_text(encoding="utf-8") != str(REPO.resolve()):
        raise ValueError("Refusing to remove a worktree not owned by package-size reporting.")
    run(["git", "worktree", "remove", "--force", source])
    marker.unlink()


def build_common(source, output, commit):
    env = dict(os.environ, OUT_ROOT=str(output / "common"))
    scripts = source / "devops/scripts/packaging"
    run(["bash", scripts / "common/build_common.sh"], cwd=source, env=env)
    run(["pwsh", "-NoProfile", "-File", source / "build/build.ps1", "-Configuration", "Release", "-GenerateHelpArtifacts"], cwd=source)
    for package in (output / "common/extensions-pack").glob("*.nupkg"):
        shutil.copy2(package, source / "artifacts/Release" / package.name)
    run([
        "pwsh", "-NoProfile", "-File", scripts / "powershell/package_az_modules.ps1",
        "-ArtifactsRoot", source / "artifacts/Release", "-SourcePsRoot", source / "src/PS",
        "-OutputRoot", output / "ps", "-SkipInstallValidation",
    ], cwd=source)
    packages = output / "packages"
    for directory, origin in (
        ("CLIextensions", output / "common/extensions-pack"),
        ("PSModules", output / "ps/local-repo"),
    ):
        destination = packages / directory
        destination.mkdir(parents=True)
        discovered = sorted(origin.glob("*.nupkg"))
        if not discovered:
            raise ValueError(f"No baseline packages were produced in {origin}.")
        for package in discovered:
            shutil.copy2(package, destination / package.name)
    run([
        "bash", scripts / "common/create_component_archives.sh",
        "--cli-extensions-root", packages / "CLIextensions", "--ps-modules-root", packages / "PSModules",
        "--output-root", packages / "archives", "--artifact-version", os.environ["PACKAGE_SIZE_ARTIFACT_VERSION"],
    ], cwd=source)
    measure(packages, output / "common/package-size-report", source=source, commit=commit)


def build_native(source, output, common, commit, rid):
    scripts = source / "devops/scripts/packaging"
    for profile in ("lean", "full"):
        destination = output / profile
        env = dict(os.environ, OUT_ROOT=str(destination), COMMON_OUT_ROOT=str(common), RID=rid,
                   PACKAGE_PROFILE=profile, ARTIFACT_VERSION=os.environ["PACKAGE_SIZE_ARTIFACT_VERSION"])
        if rid.startswith("win-"):
            command = ["pwsh", "-NoProfile", "-File", scripts / "windows/zip/build_win_zip.ps1",
                       "-OutRoot", destination, "-CommonOutRoot", common, "-Rid", rid]
        else:
            platform = "macos" if rid.startswith("osx-") else "linux"
            command = ["bash", scripts / f"{platform}/tarball/build_{platform}_tarball.sh"]
        run(command, cwd=source, env=env)
    measure(output, output / "report", source=source, commit=commit)


def compare(context, baseline, current, output):
    target = json.loads((context / "context.json").read_text(encoding="utf-8"))["commit"]
    cached = context / "cached/sizes.json"
    project = REPO / "tools/PackageSize/Azclips.PackageSize.csproj"
    tool = ["dotnet", "run", "--project", project, "--configuration", "Release", "--"]
    if cached.exists():
        baseline_report = cached
    else:
        merged = output / "baseline"
        run(tool + ["merge", "--root", baseline, "--output", merged])
        baseline_report = merged / "sizes.json"
    run(tool + [
        "compare", "--baseline", baseline_report, "--current", current,
        "--baseline-commit", target, "--output", output,
    ])
    shutil.copy2(baseline_report, output / "baseline-sizes.json")
    print(f"##vso[task.uploadsummary]{output / 'summary.md'}")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("command", choices=["collect", "resolve", "prepare", "cleanup", "common", "native", "compare"])
    parser.add_argument("--root", type=Path)
    parser.add_argument("--output", type=Path, required=True)
    parser.add_argument("--source", type=Path)
    parser.add_argument("--commit")
    parser.add_argument("--state", choices=["unsigned", "signed"], default="unsigned")
    parser.add_argument("--unsigned-report", type=Path)
    parser.add_argument("--common", type=Path)
    parser.add_argument("--rid")
    parser.add_argument("--context", type=Path)
    parser.add_argument("--current", type=Path)
    args = parser.parse_args()
    for name in ("root", "output", "source", "unsigned_report", "common", "context", "current"):
        value = getattr(args, name)
        if value is not None:
            setattr(args, name, value.resolve())
    if args.command == "resolve":
        resolve(args.output)
    elif args.command == "prepare":
        prepare(args.output, args.commit)
    elif args.command == "cleanup":
        cleanup(args.output)
    elif args.command == "common":
        build_common(args.source, args.output, args.commit)
    elif args.command == "native":
        build_native(args.source, args.output, args.common, args.commit, args.rid)
    elif args.command == "compare":
        compare(args.context, args.root, args.current, args.output)
    else:
        measure(args.root, args.output, args.state, unsigned_report=args.unsigned_report)
        print(f"##vso[task.uploadsummary]{args.output / 'summary.md'}")


if __name__ == "__main__":
    main()
