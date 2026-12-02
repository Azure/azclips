import assert from "node:assert/strict";
import { createHash } from "node:crypto";
import { mkdirSync, readFileSync, writeFileSync } from "node:fs";
import { join, resolve } from "node:path";
import { baselinePath, compose, generate, generateBindings, readResourceBindings, writeTemplate } from "../../toolkit/tools/typespec-bicep/vm-composition.mjs";

const [step, root, source, output, ...rest] = process.argv.slice(2);
assert.ok(["Schema", "Mapping", "Compose"].includes(step) && root && source && output && !rest.length,
  "Use demo.mjs <Schema|Mapping|Compose> <isolated-toolchain> <pinned-source> <output>");
const resources = join(resolve(output), "resources");
const read = (path) => JSON.parse(readFileSync(path, "utf8"));
const save = (path, value) => writeFileSync(path, JSON.stringify(value, null, 2) + "\n");
mkdirSync(resources, { recursive: true });

if (step === "Schema") {
  const { report } = await generateBindings(root, source, resources, ["publicIp"]);
  save(join(resources, "publicIp.source-report.json"), report);
  const types = read(join(resources, "publicIp.types.json"));
  const resource = types.find((type) => type.$type === "ResourceType");
  assert.ok(resource, "Generated resource schema is missing");
  const dereference = (reference) => {
    assert.match(reference.$ref, /^#\/\d+$/);
    return types[Number(reference.$ref.slice(2))];
  };
  const body = dereference(resource.body);
  const properties = dereference(body.properties.properties.type);
  const result = {
    resourceType: resource.name,
    generatedTypes: types.length,
    rootFields: Object.keys(body.properties),
    example: {
      field: "properties.idleTimeoutInMinutes",
      definition: properties.properties.idleTimeoutInMinutes,
      type: dereference(properties.properties.idleTimeoutInMinutes.type),
    },
  };
  save(join(resources, "publicIp.schema-summary.json"), result);
  console.log("RESULT: TypeSpec produced the following resource schema:\n", JSON.stringify(result, null, 2));
} else if (step === "Mapping") {
  const bridge = readResourceBindings(resources, "publicIp");
  const report = read(join(resources, "publicIp.source-report.json"));
  assert.equal(createHash("sha256").update(readFileSync(join(resources, "publicIp.types.json"))).digest("hex"),
    report.resources.publicIp.schemaSha256, "The generated Public IP schema changed");
  const baseline = read(baselinePath);
  const resource = baseline.scenarios.NewWindows.resources.find(({ symbol }) => symbol === "publicIp");
  const block = compose(baseline, [resource], { publicIp: bridge }, [], false);
  const templateReport = await writeTemplate(resources, "Resource-publicIp", block, 1);
  const mappings = bridge.bindings.map((binding) => ({
    input: binding.wirePath.join("."), resourceField: binding.bicepPath.join("."),
    templateParameter: ["publicIp", ...binding.wirePath].join("_"),
  }));
  mappings.push({ input: "name", resourceField: "name", templateParameter: "publicIp_name" });
  const result = { resourceType: bridge.resourceType, mappings, template: "Resource-publicIp.bicep",
    parameters: Object.keys(block.parameters), diagnostics: 0, ...templateReport };
  save(join(resources, "publicIp.mapping-summary.json"), result);
  console.log("RESULT: Source-derived input mappings and compiled parameterized templates:\n",
    JSON.stringify(result, null, 2));
} else {
  const report = await generate(root, source, resources, ["publicIp"]);
  console.log("RESULT: Five standalone building blocks combined into a VM deployment:\n",
    JSON.stringify({
      standalone: Object.keys(report.resources).map((symbol) => `Resource-${symbol}.bicep`),
      reusedResources: report.reusedResources,
      cases: Object.fromEntries(Object.entries(report.cases).filter(([name]) => !name.startsWith("Resource-"))
        .map(([name, value]) => [name, value.resourceCount])),
      dependencies: report.cases.NewWindows.edges,
      bicep: join(resources, "NewWindows.bicep"), arm: join(resources, "NewWindows.json"),
      credentials: "Offline generated parameter files contain synthetic test data only; never use them for a live deployment.",
    }, null, 2));
}
