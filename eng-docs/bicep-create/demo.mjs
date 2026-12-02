import assert from "node:assert/strict";
import { execFileSync } from "node:child_process";
import { copyFileSync, mkdirSync, readFileSync, writeFileSync } from "node:fs";
import { dirname, join, resolve } from "node:path";
import { fileURLToPath } from "node:url";
import { compileBicep, requireCleanCompilation } from "../../toolkit/tools/typespec-bicep/compiler.mjs";
import { generateTemplates } from "../../toolkit/tools/typespec-bicep/generate-template.mjs";
import { generate } from "../../toolkit/tools/typespec-bicep/vm-composition.mjs";

const directory = dirname(fileURLToPath(import.meta.url));
const tools = resolve(directory, "..", "..", "toolkit", "tools", "typespec-bicep");
const [step, root, source, output, ...rest] = process.argv.slice(2);
assert.ok(["Schema", "Mapping", "Compose"].includes(step) && root && source && output && !rest.length,
  "Use demo.mjs <Schema|Mapping|Compose> <isolated-toolchain> <pinned-source> <output>");
const destination = resolve(output);
const publicIp = join(destination, "public-ip");
const read = (path) => JSON.parse(readFileSync(path, "utf8"));
const save = (path, value) => writeFileSync(path, JSON.stringify(value, null, 2) + "\n");
mkdirSync(publicIp, { recursive: true });

if (step === "Schema") {
  const command = [join(tools, "project-public-ip.mjs"), resolve(root), resolve(source),
    join(publicIp, "bindings.json")];
  console.log("Run:", process.execPath, ...command);
  execFileSync(process.execPath, command, { stdio: "inherit", timeout: 600_000 });
  for (const name of ["types.json", "report.json"])
    copyFileSync(join(resolve(root), "public-ip-create", name), join(publicIp, name));
  const types = read(join(publicIp, "types.json"));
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
  save(join(publicIp, "schema-summary.json"), result);
  console.log("RESULT: TypeSpec produced the following resource schema:\n", JSON.stringify(result, null, 2));
} else if (step === "Mapping") {
  const bridge = read(join(publicIp, "bindings.json"));
  const mappings = bridge.bindings.filter((binding) => binding.role === "field" && binding.eligibility === "eligible")
    .map((binding) => ({
      input: binding.parameter, resourceField: binding.bicepPath.join("."),
      templateParameter: binding.deploymentParameter,
    }));
  assert.ok(mappings.length, "No generated eligible input mappings");
  const templates = [];
  for (const [name, text] of Object.entries(generateTemplates(bridge))) {
    const path = join(publicIp, name);
    writeFileSync(path, text);
    const template = requireCleanCompilation(await compileBicep(path));
    save(path.replace(/\.bicep$/, ".json"), template);
    templates.push({ file: name, parameters: Object.keys(template.parameters), diagnostics: 0 });
  }
  const result = { mappings, templates };
  save(join(publicIp, "mapping-summary.json"), result);
  console.log("RESULT: Source-derived input mappings and compiled parameterized templates:\n",
    JSON.stringify(result, null, 2));
} else {
  const vm = join(destination, "vm");
  const report = await generate(root, source, vm);
  console.log("RESULT: Five standalone building blocks combined into a VM deployment:\n",
    JSON.stringify({
      standalone: Object.keys(report.resources).map((symbol) => `Resource-${symbol}.bicep`),
      cases: Object.fromEntries(Object.entries(report.cases).filter(([name]) => !name.startsWith("Resource-"))
        .map(([name, value]) => [name, value.resourceCount])),
      dependencies: report.cases.NewWindows.edges,
      bicep: join(vm, "NewWindows.bicep"), arm: join(vm, "NewWindows.json"),
      credentials: "Offline generated parameter files contain synthetic test data only; never use them for a live deployment.",
    }, null, 2));
}
