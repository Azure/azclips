import assert from "node:assert/strict";
import { spawnSync } from "node:child_process";
import { copyFileSync, existsSync, mkdirSync, mkdtempSync, readFileSync, rmSync, symlinkSync, writeFileSync } from "node:fs";
import { tmpdir } from "node:os";
import { dirname, join } from "node:path";
import { test } from "node:test";
import { fileURLToPath } from "node:url";

const launcher = join(dirname(fileURLToPath(import.meta.url)), "demo.ps1");
const powershell = process.platform === "win32" ? "powershell.exe" : "pwsh";

function fixture(t) {
  const root = mkdtempSync(join(tmpdir(), "azclips-demo-reset space-"));
  t.after(() => rmSync(root, { recursive: true, force: true }));
  const demo = join(root, "eng-docs", "bicep-create");
  const source = join(root, "toolkit", "tools", "typespec-bicep", "dist", "newer-network-probe", "source");
  mkdirSync(demo, { recursive: true });
  mkdirSync(source, { recursive: true });
  copyFileSync(launcher, join(demo, "demo.ps1"));
  writeFileSync(join(demo, "bicep-create-poc.md"), "preserve documentation");
  writeFileSync(join(source, "source.txt"), "preserve pinned source");
  return { root, demo, source, generated: join(demo, "generated") };
}

function run(layout, ...args) {
  const result = spawnSync(powershell,
    ["-NoLogo", "-NoProfile", "-NonInteractive", "-File", join(layout.demo, "demo.ps1"), "-Step", "Reset", ...args],
    { cwd: layout.root, encoding: "utf8", timeout: 30_000 });
  if (result.error) throw result.error;
  return result;
}

test("reset removes nested generated results only and can be repeated", (t) => {
  const layout = fixture(t);
  mkdirSync(join(layout.generated, "vm"), { recursive: true });
  writeFileSync(join(layout.generated, "vm", "NewWindows.json"), "{}");
  writeFileSync(join(layout.generated, "live-report.json"), "{}");
  const first = run(layout);
  assert.equal(first.status, 0, first.stderr);
  assert.match(first.stdout, /local generated outputs removed/);
  assert.ok(!existsSync(layout.generated));
  assert.equal(readFileSync(join(layout.demo, "bicep-create-poc.md"), "utf8"), "preserve documentation");
  assert.equal(readFileSync(join(layout.source, "source.txt"), "utf8"), "preserve pinned source");
  assert.ok(existsSync(join(layout.demo, "demo.ps1")));
  const second = run(layout);
  assert.equal(second.status, 0, second.stderr);
  assert.match(second.stdout, /already reset/);
});

test("reset rejects other output destinations and live mode without deleting outputs", (t) => {
  const layout = fixture(t);
  mkdirSync(layout.generated);
  writeFileSync(join(layout.generated, "result.json"), "{}");
  for (const output of [layout.root, layout.demo, layout.source, join(layout.root, "custom-output")]) {
    const result = run(layout, "-OutputDirectory", output);
    assert.notEqual(result.status, 0);
    assert.match(result.stderr, /custom output paths are not deleted/);
  }
  const result = run(layout, "-Live");
  assert.notEqual(result.status, 0);
  assert.match(result.stderr, /Reset is local-only/);
  assert.ok(existsSync(join(layout.generated, "result.json")));
  assert.ok(existsSync(join(layout.source, "source.txt")));
});

for (const nested of [false, true]) {
  test(`reset rejects a ${nested ? "nested" : "root"} filesystem link and preserves its target`, (t) => {
    const layout = fixture(t);
    if (nested) mkdirSync(layout.generated);
    symlinkSync(layout.source, nested ? join(layout.generated, "outside") : layout.generated, "junction");
    const result = run(layout);
    assert.notEqual(result.status, 0);
    assert.match(result.stderr, /Reset refuses filesystem links/);
    assert.equal(readFileSync(join(layout.source, "source.txt"), "utf8"), "preserve pinned source");
    assert.ok(existsSync(layout.generated));
  });
}
