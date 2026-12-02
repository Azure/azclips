import assert from "node:assert/strict";
import { createHash } from "node:crypto";
import { mkdtempSync, readFileSync, rmSync, writeFileSync } from "node:fs";
import { tmpdir } from "node:os";
import { dirname, join, resolve } from "node:path";
import { fileURLToPath } from "node:url";
import { compileBicep, requireCleanCompilation } from "./compiler.mjs";
import { compose, selections } from "./vm-composition.mjs";

const directory = dirname(fileURLToPath(import.meta.url));
const assets = join(directory, "test", "fixtures", "vm-composition");
const read = (name) => JSON.parse(readFileSync(join(assets, name), "utf8"));
const sha256 = (value) => createHash("sha256").update(value).digest("hex");

export async function compileCapturedPlan(capture, bindingsDirectory = assets) {
  assert.deepEqual(capture.resources.map(({ symbol }) => symbol).sort(), Object.keys(selections).sort(),
    "The live qualification accepts exactly the five all-new VM resources");
  const report = read("report.json");
  const bridges = Object.fromEntries(Object.keys(selections).map((symbol) => {
    const bridge = JSON.parse(readFileSync(join(bindingsDirectory, `${symbol}.bindings.json`), "utf8"));
    assert.equal(sha256(JSON.stringify(bridge)), report.resources[symbol].bindingSha256,
      `Source-qualified binding changed: ${symbol}`);
    return [symbol, bridge];
  }));
  const result = compose(capture, capture.resources, bridges);
  const scratch = mkdtempSync(join(tmpdir(), "azclips-vm-live-"));
  try {
    const path = join(scratch, "captured.bicep");
    // Values, including the secure profile, travel only through stdin/stdout, never files.
    writeFileSync(path, result.source);
    const template = requireCleanCompilation(await compileBicep(path));
    assert.equal(Object.values(template.resources).length, 5);
    assert.deepEqual(template.outputs ?? {}, {});
    assert.equal(template.parameters.vm_properties_osProfile.type, "secureObject");
    assert.deepEqual(Object.keys(template.parameters).sort(), Object.keys(result.parameters).sort());
    for (const [name, definition] of Object.entries(template.parameters))
      assert.equal(definition.metadata?.["__bicep_resource_derived_type!"]?.source, result.associations[name],
        `Incorrect compiler association: ${name}`);
    return { template, parameters: result.parameters, edges: result.edges,
      templateSha256: sha256(JSON.stringify(template)), source: result.source };
  } finally {
    rmSync(scratch, { recursive: true, force: true });
  }
}

if (process.argv[1] && resolve(process.argv[1]) === fileURLToPath(import.meta.url)) {
  assert.ok(process.argv.length <= 3, "Use vm-live-compose.mjs [qualified-bindings-directory]");
  const capture = JSON.parse(readFileSync(0, "utf8"));
  process.stdout.write(JSON.stringify(await compileCapturedPlan(capture, process.argv[2])));
}
