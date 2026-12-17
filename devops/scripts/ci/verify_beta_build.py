#!/usr/bin/env python3
"""Verify the selected public build before release-project beta signing."""

from http.client import HTTPSConnection
import json
import os
import re
from urllib.parse import urlencode


def read_json(host, path):
    # Metadata is public. Do not pass release credentials or follow redirects.
    connection = HTTPSConnection(host, timeout=30)
    try:
        connection.request("GET", path, headers={"User-Agent": "azclips-beta-sign"})
        response = connection.getresponse()
        if response.status != 200:
            raise ValueError(f"Beta build verification failed at {host}: HTTP {response.status}.")
        return json.load(response)
    finally:
        connection.close()


def read_build(build_id, suffix=""):
    return read_json("dev.azure.com", f"/azclitools/public/_apis/build/builds/{build_id}{suffix}?api-version=7.1")


def verify_pr_head(branch, commit):
    name = branch.removeprefix("refs/heads/")
    if not name or name == branch:
        raise ValueError("Select the PR source branch, not a tag or synthetic merge ref.")
    query = urlencode({"state": "open", "base": "main", "head": f"Azure:{name}"})
    pulls = read_json("api.github.com", f"/repos/Azure/azclips/pulls?{query}")
    for pull in pulls:
        head = pull["head"]
        if (pull["state"] == "open" and pull["base"]["ref"] == "main"
                and head["repo"] and head["repo"]["full_name"].casefold() == "azure/azclips"
                and head["ref"] == name and head["sha"] == commit):
            print(f"Verified manual beta build for Azure/azclips PR #{int(pull['number'])} at {commit}.")
            return
    raise ValueError("Select a build of the current head of an open Azure/azclips PR targeting main.")


def verify(build_id, commit, reason, branch):
    if not re.fullmatch(r"[1-9][0-9]*", build_id) or not re.fullmatch(r"[0-9a-f]{40}", commit):
        raise ValueError("Invalid beta build ID or commit.")
    if reason not in ("Manual", "Schedule", "ResourceTrigger"):
        raise ValueError("Unsupported beta signing trigger.")

    build = read_build(build_id)
    repository = build["repository"]
    if not (
        build["id"] == int(build_id)
        and build["definition"]["id"] == 1312
        and build["definition"]["name"] == "azclips-beta-build"
        and repository["type"] == "GitHub"
        and re.fullmatch(r"https://github\.com(:443)?/azure/azclips(\.git)?/?", repository["url"].lower())
        and build["sourceBranch"] == branch
        and build["sourceVersion"] == commit
        and build["status"] == "completed"
        and build["result"] == "succeeded"
    ):
        raise ValueError("Selected run is not a successful public azclips-beta-build for the selected branch and commit.")

    if branch != "refs/heads/main":
        if reason != "Manual" or build["reason"] != "manual":
            raise ValueError("PR testing requires a manually queued build and a manual signing request.")
        verify_pr_head(branch, commit)

    # Daily and manually selected builds need not have requested on-demand signing.
    if reason == "ResourceTrigger":
        if build["reason"] != "manual" or "sign-beta" not in build["tags"]:
            raise ValueError("Expected a manually requested sign-beta build.")
        timeline = read_build(build_id, "/timeline")
        if not any(
            record["type"] == "Stage" and record.get("identifier") == "MarkBetaForSigning"
            and record["state"] == "completed" and record.get("result") == "succeeded"
            for record in timeline["records"]
        ):
            raise ValueError("Beta signing request stage did not succeed.")

    artifacts = read_build(build_id, "/artifacts")
    if not any(
        artifact["name"] == "Final_Build_Distribution" and artifact["resource"]["type"] == "PipelineArtifact"
        for artifact in artifacts["value"]
    ):
        raise ValueError("Expected beta distribution artifact not found on the verified run.")


if __name__ == "__main__":
    verify(os.environ["SOURCE_BUILD_ID"], os.environ["SOURCE_COMMIT"],
           os.environ["SIGNING_REASON"], os.environ["SOURCE_BRANCH"])
