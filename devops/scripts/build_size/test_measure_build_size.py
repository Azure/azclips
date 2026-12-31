import io
import json
import tarfile
import tempfile
import unittest
import zipfile
from pathlib import Path

import measure_build_size as measure

PREFIX = "Microsoft.Azure.Azclips.Extensions."


def add_file(archive: tarfile.TarFile, name: str, size: int) -> None:
    info = tarfile.TarInfo(name)
    info.size = size
    archive.addfile(info, io.BytesIO(b"x" * size))


def make_tarball(path: Path, extension_names=()) -> None:
    with tarfile.open(path, "w:gz") as archive:
        add_file(archive, "./az", 1000)
        add_file(archive, "./lib/runtime.dll", 500)
        directory = tarfile.TarInfo("./Extensions")
        directory.type = tarfile.DIRTYPE
        archive.addfile(directory)
        for name in extension_names:
            add_file(archive, f"./Extensions/{PREFIX}{name}/{name}.dll", 100)
            add_file(archive, f"./Extensions/{PREFIX}{name}/deps/{name}.json", 20)
        link = tarfile.TarInfo("./lib/runtime-link.dll")
        link.type = tarfile.SYMTYPE
        link.linkname = "runtime.dll"
        archive.addfile(link)
        hardlink = tarfile.TarInfo("./lib/runtime-hard.dll")
        hardlink.type = tarfile.LNKTYPE
        hardlink.linkname = "./lib/runtime.dll"
        archive.addfile(hardlink)


class MeasureArchiveTests(unittest.TestCase):
    def setUp(self):
        self.directory = Path(tempfile.mkdtemp())
        self.addCleanup(lambda: __import__("shutil").rmtree(self.directory, ignore_errors=True))

    def test_tarball_sizes_skip_links_and_group_extensions(self):
        path = self.directory / "azcli-0.1.0-beta.1-linux-x64.tar.gz"
        make_tarball(path, ["Compute", "KeyVault"])

        report = measure.measure_archive(path)

        self.assertEqual(report["rid"], "linux-x64")
        self.assertEqual(report["variant"], "full")
        self.assertEqual(report["package_size"], path.stat().st_size)
        self.assertEqual(report["disk_size"], 1500 + 2 * 120)
        self.assertEqual(report["file_count"], 2 + 4)
        sizes = {item["name"]: item["disk_size"] for item in report["components"]}
        self.assertEqual(sizes, {measure.CORE_NAME: 1500, "Compute": 120, "KeyVault": 120})
        self.assertEqual(report["components"][0]["name"], measure.CORE_NAME)

    def test_lean_name_and_musl_rid(self):
        path = self.directory / "azcli-lean-0.1.0-linux-musl-arm64.tar.gz"
        make_tarball(path)

        report = measure.measure_archive(path)

        self.assertEqual((report["variant"], report["rid"]), ("lean", "linux-musl-arm64"))

    def test_zip_counts_symlinks_as_zero(self):
        path = self.directory / "azcli-lean-0.1.0-win-x64.zip"
        with zipfile.ZipFile(path, "w") as archive:
            archive.writestr("az.exe", b"x" * 300)
            archive.writestr(f"Extensions/{PREFIX}Config/Config.dll", b"x" * 50)
            link = zipfile.ZipInfo("lib/link.dll")
            link.external_attr = 0o120777 << 16
            archive.writestr(link, "runtime.dll")

        report = measure.measure_archive(path)

        self.assertEqual(report["disk_size"], 350)
        self.assertEqual({item["name"] for item in report["components"]}, {measure.CORE_NAME, "Config"})

    def test_unsafe_paths_are_skipped(self):
        path = self.directory / "azcli-0.1.0-linux-x64.tar.gz"
        with tarfile.open(path, "w:gz") as archive:
            add_file(archive, "az", 10)
            add_file(archive, "../escape", 99)
            add_file(archive, "/absolute", 99)

        self.assertEqual(measure.measure_archive(path)["disk_size"], 10)

    def test_unrecognised_name_is_rejected(self):
        path = self.directory / "other.tar.gz"
        make_tarball(path)

        with self.assertRaises(ValueError):
            measure.measure_archive(path)


class MainTests(unittest.TestCase):
    def test_truncated_gzip_does_not_prevent_later_measurements(self):
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            broken = root / "azcli-1.0-linux-arm64.tar.gz"
            broken.write_bytes(b"\x1f\x8b")
            make_tarball(root / "azcli-1.0-linux-x64.tar.gz")
            out = root / "out"
            self.assertEqual(measure.main(["--archives", str(root), "--out", str(out)]), 0)
            self.assertIn("| linux-x64 | Full |", (out / "summary.md").read_text(encoding="utf-8"))
            self.assertTrue((out / "metadata.json").is_file())
            self.assertFalse((out / "reports/CLI/linux-arm64/full.json").exists())

    def test_writes_reports_and_summary_for_nested_artifacts(self):
        with tempfile.TemporaryDirectory() as root:
            root = Path(root)
            lean = root / "in" / "Distribution_Linux_Lean" / "Release" / "tarball"
            full = root / "in" / "Distribution_Linux_Full" / "Release" / "tarball"
            lean.mkdir(parents=True)
            full.mkdir(parents=True)
            make_tarball(lean / "azcli-lean-1.0-linux-x64.tar.gz")
            make_tarball(full / "azcli-1.0-linux-x64.tar.gz", ["Compute"])
            (root / "in" / "Distribution_Linux_Lean" / "notes.tar.gz").write_bytes(b"ignored")

            self.assertEqual(measure.main(["--archives", str(root / "in"), "--out", str(root / "out")]), 0)

            lean_report = json.loads((root / "out/reports/CLI/linux-x64/lean.json").read_text())
            full_report = json.loads((root / "out/reports/CLI/linux-x64/full.json").read_text())
            self.assertEqual(full_report["disk_size"] - lean_report["disk_size"], 120)
            summary = (root / "out" / "summary.md").read_text(encoding="utf-8")
            self.assertIn("| linux-x64 | Core |", summary)
            self.assertIn("| linux-x64 | Full |", summary)
            self.assertIn("| Compute | - | 0.00 MiB | +0.00 MiB |", summary)
            self.assertTrue((root / "out" / "metadata.json").is_file())

    def test_missing_archives_warn_and_still_succeed(self):
        with tempfile.TemporaryDirectory() as root:
            code = measure.main(["--archives", str(Path(root) / "none"), "--out", str(Path(root) / "out")])

            self.assertEqual(code, 0)
            self.assertIn("No distribution archives", (Path(root) / "out" / "summary.md").read_text())


if __name__ == "__main__":
    unittest.main()
