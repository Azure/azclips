import assert from "node:assert/strict";
import { createHash } from "node:crypto";
import { copyFileSync, mkdtempSync, readFileSync, readdirSync, rmSync, writeFileSync } from "node:fs";
import { tmpdir } from "node:os";
import { dirname, join } from "node:path";
import { test } from "node:test";
import { fileURLToPath } from "node:url";
import { baselinePath, bodyPaths, compose, generate, readResourceBlock, readResourceSchema, resourceId, selections, validateGraph, writeTemplate } from "../vm-composition.mjs";
import { compileBicep, compileParameters, requireCleanCompilation } from "../compiler.mjs";
import { compileCapturedPlan } from "../vm-live-compose.mjs";

const fixtures = join(dirname(fileURLToPath(import.meta.url)), "fixtures");
const assets = join(fixtures, "vm-composition");
const read = (path) => JSON.parse(readFileSync(path, "utf8"));
const baseline = read(baselinePath);
const report = read(join(assets, "report.json"));
const snapshots = read(join(fixtures, "vm-composition-snapshots.json"));
const bridges = Object.fromEntries(Object.keys(selections).map((symbol) =>
  [symbol, read(join(assets, `${symbol}.bindings.json`))]));
const hash = (value) => createHash("sha256").update(value).digest("hex");

for (const [name, scenario] of Object.entries(baseline.scenarios)) {
  test(`${name}: generated composition preserves customization bodies and existing-resource ownership`, async () => {
    assert.equal(hash(readFileSync(baselinePath)), report.baselineSha256);
    const result = compose(baseline, scenario.resources, bridges, scenario.existingResources);
    assert.equal(result.source, readFileSync(join(assets, `${name}.bicep`), "utf8"));
    const bytes = readFileSync(join(assets, `${name}.json`));
    assert.equal(hash(bytes), snapshots.templateSha256[name], "Snapshot must evaluate this exact compiled asset");
    assert.equal(hash(readFileSync(join(assets, `${name}.parameters.json`))), snapshots.parametersSha256[name],
      "Snapshot must evaluate these exact parameter values");
    const template = requireCleanCompilation(await compileBicep(join(assets, `${name}.bicep`)));
    assert.deepEqual(template, JSON.parse(bytes.toString("utf8")));
    const parameters = await compileParameters(join(assets, `${name}.bicepparam`));
    assert.deepEqual(requireCleanCompilation(parameters), template, "Snapshot input must use ARM JSON, not recompile Bicep");
    assert.deepEqual(parameters.parameters.parameters, result.parameters);
    assert.deepEqual(result.parameters, read(join(assets, `${name}.parameters.json`)));
    assert.deepEqual(template.outputs ?? {}, {});
    assert.equal(template.parameters.vm_properties_osProfile.type, "secureObject");
    assert.deepEqual(result.parameters.vm_properties_osProfile.value,
      scenario.resources.find(({ symbol }) => symbol === "vm").body.properties.osProfile);

    const snapshot = snapshots.cases[name];
    assert.deepEqual(snapshot.diagnostics, []);
    assert.deepEqual(snapshot.outputs, {});
    assert.equal(snapshot.predictedResources.length, scenario.resources.length);
    for (const resource of scenario.resources) {
      const evaluated = snapshot.predictedResources.filter(({ id }) => id === resourceId(baseline, resource));
      assert.equal(evaluated.length, 1, "Each intended resource must appear exactly once");
      const { id, type, name: actualName, apiVersion, ...body } = structuredClone(evaluated[0]);
      assert.equal(type, resource.type);
      assert.equal(actualName, resource.name);
      assert.equal(apiVersion, resource.apiVersion);
      const expected = structuredClone(resource.body);
      for (const identity of ["id", "name", "type"])
        if (expected[identity] === null) delete expected[identity];
      if (resource.symbol === "vm") {
        assert.equal(body.properties.osProfile, "[parameters('vm_properties_osProfile')]",
          "Secure evaluation is intentionally unresolved, not claimed as expanded");
        delete body.properties.osProfile;
        delete expected.properties.osProfile;
      }
      assert.deepEqual(body, expected, `Independent expanded resource differs: ${resource.symbol}`);
      const compiledResource = Object.values(template.resources).find((candidate) => candidate.type === resource.type);
      const dependencies = [...new Set(result.edges.filter(({ from }) => from === resource.symbol).map(({ to }) => {
        const target = scenario.resources.find(({ symbol }) => symbol === to);
        return `[resourceId('${target.type}', parameters('${to}_name'))]`;
      }))];
      assert.deepEqual([...(compiledResource.dependsOn ?? [])].sort(), dependencies.sort());
    }
    for (const id of scenario.existingResources)
      assert.ok(!snapshot.predictedResources.some((resource) => resource.id === id), "Existing references must not be writable");
  });
}

test("all five resource types have independently parameterized, strictly compilable templates", async () => {
  for (const resource of baseline.scenarios.NewWindows.resources) {
    const name = `Resource-${resource.symbol}`;
    const result = compose(baseline, [resource], bridges, [], false);
    assert.equal(result.source, readFileSync(join(assets, `${name}.bicep`), "utf8"));
    const template = requireCleanCompilation(await compileBicep(join(assets, `${name}.bicep`)));
    assert.deepEqual(template, read(join(assets, `${name}.json`)));
    assert.equal(Object.values(template.resources).length, 1);
    for (const [parameter, definition] of Object.entries(template.parameters)) {
      const path = parameter === `${resource.symbol}_name` ? ["name"] :
        bridges[resource.symbol].bindings.find(({ wirePath }) =>
          [resource.symbol, ...wirePath].join("_") === parameter).bicepPath;
      assert.equal(definition.metadata["__bicep_resource_derived_type!"].source,
        `${resource.type}@${resource.apiVersion}#${path.map((field) => `properties/${field}`).join("/")}`);
    }
  }
});

test("live capture compilation reuses verified composition without embedding parameter values", async () => {
  const captured = await compileCapturedPlan({ ...baseline, resources: baseline.scenarios.NewWindows.resources });
  assert.deepEqual(captured.template, read(join(assets, "NewWindows.json")));
  assert.deepEqual(captured.parameters, read(join(assets, "NewWindows.parameters.json")));
  assert.equal(captured.source, readFileSync(join(assets, "NewWindows.bicep"), "utf8"));
  assert.ok(!captured.source.includes(captured.parameters.vm_properties_osProfile.value.adminPassword));
});

test("live composition rejects altered bindings supplied by a demo output directory", async () => {
  const directory = mkdtempSync(join(tmpdir(), "azclips-demo-binding-"));
  try {
    const changed = structuredClone(bridges.vm);
    changed.bindings[0].bicepPath = ["unqualified"];
    writeFileSync(join(directory, "vm.bindings.json"), JSON.stringify(changed));
    await assert.rejects(compileCapturedPlan({ ...baseline, resources: baseline.scenarios.NewWindows.resources }, directory),
      /Source-qualified binding changed/);
  } finally {
    rmSync(directory, { recursive: true, force: true });
  }
});

test("staged composition accepts the qualified Public IP block and rejects altered prerequisites", (t) => {
  const directory = mkdtempSync(join(tmpdir(), "azclips-resource-block-"));
  t.after(() => rmSync(directory, { recursive: true, force: true }));
  const files = ["publicIp.bindings.json", "Resource-publicIp.bicep", "Resource-publicIp.json", "Resource-publicIp.parameters.json"];
  for (const file of files) copyFileSync(join(assets, file), join(directory, file));
  const block = readResourceBlock(directory, "publicIp");
  assert.deepEqual(block.bridge, bridges.publicIp);
  assert.deepEqual(block.template, report.cases["Resource-publicIp"]);
  const composition = compose(baseline, baseline.scenarios.NewWindows.resources, { ...bridges, publicIp: block.bridge });
  assert.equal(composition.source, readFileSync(join(assets, "NewWindows.bicep"), "utf8"));
  const standalone = readFileSync(join(directory, "Resource-publicIp.bicep"), "utf8");
  assert.ok(composition.source.includes(standalone.slice(standalone.indexOf("resource publicIp "))),
    "The composed Public IP declaration must retain the standalone building block");
  for (const file of files) {
    const original = readFileSync(join(directory, file));
    const modified = file === "publicIp.bindings.json" ? JSON.stringify({ ...bridges.publicIp, resourceType: "unqualified" })
      : file.endsWith(".parameters.json") ? JSON.stringify({}) : original.toString("utf8") + "\n";
    writeFileSync(join(directory, file), modified);
    assert.throws(() => readResourceBlock(directory, "publicIp"), /Source-qualified/);
    writeFileSync(join(directory, file), original);
  }
});

test("staged composition requires a completed Public IP template before source generation", async (t) => {
  const directory = mkdtempSync(join(tmpdir(), "azclips-incomplete-block-"));
  t.after(() => rmSync(directory, { recursive: true, force: true }));
  await assert.rejects(generate("unused-toolchain", "unused-source", directory, ["publicIp"]),
    (error) => error.code === "ENOENT" && error.path.endsWith("publicIp.bindings.json"));
  copyFileSync(join(assets, "publicIp.bindings.json"), join(directory, "publicIp.bindings.json"));
  await assert.rejects(generate("unused-toolchain", "unused-source", directory, ["publicIp"]),
    (error) => error.code === "ENOENT" && error.path.endsWith("Resource-publicIp.bicep"));
});

test("demo template generation validates inputs without exporting parameter files and preserves default exports", async (t) => {
  const directory = mkdtempSync(join(tmpdir(), "azclips-lean-template-"));
  t.after(() => rmSync(directory, { recursive: true, force: true }));
  const resource = baseline.scenarios.NewWindows.resources.find(({ symbol }) => symbol === "publicIp");
  const result = compose(baseline, [resource], bridges, [], false);
  const name = "Resource-publicIp";
  const options = { validationArtifacts: false };
  const generated = await writeTemplate(directory, name, result, 1, options);
  assert.deepEqual(generated, report.cases[name]);
  assert.deepEqual(readdirSync(directory).sort(), [`${name}.bicep`, `${name}.json`]);
  copyFileSync(join(assets, "publicIp.bindings.json"), join(directory, "publicIp.bindings.json"));
  assert.deepEqual(readResourceBlock(directory, "publicIp", options).bridge, bridges.publicIp);
  assert.throws(() => readResourceBlock(directory, "publicIp"), (error) => error.code === "ENOENT");
  const invalid = structuredClone(result);
  invalid.parameters.publicIp_location.value = 42;
  await assert.rejects(writeTemplate(directory, name, invalid, 1, options), /diagnostic/i);
  assert.ok(!readdirSync(directory).some((name) => name.endsWith(".bicepparam") || name.endsWith(".parameters.json")));
  await writeTemplate(directory, name, result, 1);
  for (const suffix of [".bicep", ".json", ".parameters.json", ".bicepparam"])
    assert.deepEqual(readFileSync(join(directory, name + suffix)), readFileSync(join(assets, name + suffix)));
});

test("schema validation rejects changes without trusting an exported source report", (t) => {
  const directory = mkdtempSync(join(tmpdir(), "azclips-schema-check-"));
  t.after(() => rmSync(directory, { recursive: true, force: true }));
  writeFileSync(join(directory, "publicIp.types.json"), "[]");
  assert.throws(() => readResourceSchema(directory, "publicIp"), /Source-qualified schema changed/);
});

test("captured null fields remain explicit null values in nullable ARM parameters", async () => {
  const resources = structuredClone(baseline.scenarios.NewWindows.resources);
  resources.find(({ symbol }) => symbol === "nsg").body.tags = null;
  const captured = await compileCapturedPlan({ ...baseline, resources });
  assert.equal(captured.parameters.nsg_tags.value, null);
  assert.equal(captured.template.parameters.nsg_tags.nullable, true);
  assert.equal(Object.values(captured.template.resources).find(({ type }) =>
    type === selections.nsg.type).tags, "[parameters('nsg_tags')]");
});

test("unmapped fields, unresolved references and caller-supplied identity fail explicitly", () => {
  for (const value of ["", " ", "/subscriptions/other", 0])
    assert.throws(() => bodyPaths({ id: value }), /deployment identity/);
  const scenario = structuredClone(baseline.scenarios.NewWindows);
  scenario.resources.find(({ symbol }) => symbol === "vm").body.unmapped = true;
  assert.throws(() => compose(baseline, scenario.resources, bridges), /Unmapped normalized input/);
  assert.throws(() => compose(baseline, baseline.scenarios.ExistingNic.resources, bridges), /Unresolved existing reference/);
});

test("resource graph rejects cycles, dangling references and duplicate symbols", () => {
  assert.throws(() => validateGraph(["a", "b"], [{ from: "a", to: "b" }, { from: "b", to: "a" }]), /Cyclic/);
  assert.throws(() => validateGraph(["a"], [{ from: "a", to: "missing" }]), /Dangling/);
  assert.throws(() => validateGraph(["a", "a"], []), /Duplicate/);
});
