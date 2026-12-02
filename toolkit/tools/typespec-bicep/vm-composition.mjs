import assert from "node:assert/strict";
import { execFileSync } from "node:child_process";
import { createHash } from "node:crypto";
import { copyFileSync, mkdirSync, mkdtempSync, readFileSync, rmSync, writeFileSync } from "node:fs";
import { tmpdir } from "node:os";
import { dirname, join, relative, resolve } from "node:path";
import { fileURLToPath } from "node:url";
import { buildEmitter, emitCanonical, loadToolchain, requireNoErrors, selectProjectedCreate } from "./project-public-ip.mjs";
import { createNormalizedBodyBindings } from "./create-bindings.mjs";
import { compileBicep, compileParameters, requireCleanCompilation, verifyCompiler } from "./compiler.mjs";
import { upstream } from "./prepare.mjs";

const directory = dirname(fileURLToPath(import.meta.url));
const qualifiedDirectory = join(directory, "test", "fixtures", "vm-composition");
export const baselinePath = resolve(directory, "..", "..", "..", "tests", "Scenario.Tests", "Compute", "Fixtures",
  "VmBicepNormalizedRequests.json");
const sourceCommit = "965a33b4c632fb1aaf5f2ea02e6d603e1c81baa6";
export const selections = {
  vm: { type: "Microsoft.Compute/virtualMachines", apiVersion: "2025-11-01", service: "compute" },
  nic: { type: "Microsoft.Network/networkInterfaces", apiVersion: "2025-05-01", service: "network" },
  vnet: { type: "Microsoft.Network/virtualNetworks", apiVersion: "2025-05-01", service: "network" },
  nsg: { type: "Microsoft.Network/networkSecurityGroups", apiVersion: "2025-05-01", service: "network" },
  publicIp: { type: "Microsoft.Network/publicIPAddresses", apiVersion: "2025-05-01", service: "network" },
};
const sha256 = (value) => createHash("sha256").update(value).digest("hex");
const identifier = (value) => {
  assert.match(value, /^[A-Za-z_][A-Za-z0-9_]*$/, "Invalid Bicep identifier");
  return value;
};
export const resourceId = (metadata, resource) =>
  `/subscriptions/${metadata.subscriptionId}/resourceGroups/${metadata.resourceGroup}/providers/${resource.type}/${resource.name}`;

export function bodyPaths(body) {
  const paths = [];
  for (const [key, value] of Object.entries(body)) {
    if (["id", "name", "type"].includes(key)) {
      assert.equal(value, null, `Caller-supplied root ${key} cannot be replaced by deployment identity`);
    } else if (key === "properties") {
      assert.ok(value && !Array.isArray(value) && typeof value === "object", "Expected resource properties object");
      for (const field of Object.keys(value)) paths.push([key, field]);
    } else paths.push([key]);
  }
  return paths;
}

export function validateGraph(symbols, edges) {
  assert.equal(new Set(symbols).size, symbols.length, "Duplicate resource symbol");
  const active = new Set(), completed = new Set();
  const visit = (symbol) => {
    assert.ok(symbols.includes(symbol), `Dangling resource reference: ${symbol}`);
    assert.ok(!active.has(symbol), `Cyclic resource dependency: ${symbol}`);
    if (completed.has(symbol)) return;
    active.add(symbol);
    for (const edge of edges.filter(({ from }) => from === symbol)) visit(edge.to);
    active.delete(symbol);
    completed.add(symbol);
  };
  for (const { from, to } of edges) {
    assert.ok(symbols.includes(from) && symbols.includes(to), "Dangling resource dependency");
  }
  symbols.forEach(visit);
}

export function literal(value, depth = 0) {
  const indent = "  ".repeat(depth), next = indent + "  ";
  if (typeof value === "string")
    return "'" + value.replaceAll("\\", "\\\\").replaceAll("'", "\\'").replaceAll("\r", "\\r")
      .replaceAll("\n", "\\n").replaceAll("${", "\\${") + "'";
  if (value === null || typeof value === "boolean" || typeof value === "number") return JSON.stringify(value);
  if (Array.isArray(value)) return value.length ? `[\n${value.map((item) => next + literal(item, depth + 1)).join("\n")}\n${indent}]` : "[]";
  assert.equal(typeof value, "object", "Unsupported deployment parameter value");
  return Object.keys(value).length
    ? `{\n${Object.entries(value).map(([key, item]) => `${next}${literal(key)}: ${literal(item, depth + 1)}`).join("\n")}\n${indent}}`
    : "{}";
}

const links = {
  vm: [["properties", "networkProfile", "networkInterfaces", "*", "id"]],
  nic: [
    ["properties", "networkSecurityGroup", "id"],
    ["properties", "ipConfigurations", "*", "properties", "subnet", "id"],
    ["properties", "ipConfigurations", "*", "properties", "publicIPAddress", "id"],
  ],
};
const isLink = (symbol, path) => (links[symbol] ?? []).some((pattern) =>
  pattern.length === path.length && pattern.every((part, index) => part === "*" || part === path[index]));
const read = (object, path) => path.reduce((value, part) => value[part], object);
const parameterName = (symbol, path) => identifier([symbol, ...path].join("_"));

export function compose(metadata, resources, bridges, existingResources = [], connect = true) {
  const symbols = resources.map(({ symbol }) => identifier(symbol));
  assert.equal(new Set(resources.map((resource) => resourceId(metadata, resource).toLowerCase())).size,
    resources.length, "Duplicate deployment resource identity");
  const owned = new Map(resources.map((resource) => [resourceId(metadata, resource).toLowerCase(),
    { symbol: resource.symbol, expression: `${resource.symbol}.id` }]));
  for (const resource of resources.filter(({ symbol }) => symbol === "vnet")) {
    for (const [index, subnet] of resource.body.properties.subnets.entries())
      owned.set(`${resourceId(metadata, resource)}/subnets/${subnet.name}`.toLowerCase(), {
        symbol: resource.symbol,
        expression: "'${" + resource.symbol + ".id}/subnets/${" +
          parameterName(resource.symbol, ["properties", "subnets"]) + `[${index}].name}'`,
      });
  }
  const existing = new Set(existingResources.map((id) => id.toLowerCase()));
  const edges = [], parameters = {}, associations = {}, declarations = [], resourceSources = [];
  for (const resource of resources) {
    const selection = selections[resource.symbol];
    assert.ok(selection, `Unselected resource: ${resource.symbol}`);
    assert.equal(resource.type, selection.type);
    assert.equal(resource.apiVersion, selection.apiVersion);
    const bridge = bridges[resource.symbol];
    assert.equal(bridge.resourceType, `${resource.type}@${resource.apiVersion}`);
    const paths = bodyPaths(resource.body);
    const parameter = (path, value, binding) => {
      const name = parameterName(resource.symbol, path);
      assert.ok(!Object.hasOwn(parameters, name), `Duplicate parameter: ${name}`);
      parameters[name] = { value };
      associations[name] = `${bridge.resourceType}#${(binding?.bicepPath ?? path).map((field) => `properties/${field}`).join("/")}`;
      if (binding?.sensitive) declarations.push("@secure()");
      if (binding?.type.kind === "primitive" && binding.type.name === "int32")
        declarations.push("@minValue(-2147483648)", "@maxValue(2147483647)");
      declarations.push(`param ${name} resourceInput<'${bridge.resourceType}'>.${(binding?.bicepPath ?? path).join(".")}${value === null ? "?" : ""}`, "");
      return name;
    };
    const routed = (value, expression, path) => {
      if (!connect || !(links[resource.symbol] ?? []).some((pattern) => pattern.length >= path.length &&
          path.every((part, index) => pattern[index] === "*" || pattern[index] === part))) return expression;
      if (connect && isLink(resource.symbol, path)) {
        assert.equal(typeof value, "string", `A resource reference must be an ID: ${path.join(".")}`);
        const target = owned.get(value.toLowerCase());
        if (target) {
          edges.push({ from: resource.symbol, to: target.symbol, path });
          return target.expression;
        }
        assert.ok(existing.has(value.toLowerCase()), `Unresolved existing reference: ${value}`);
      }
      if (!value || typeof value !== "object") return expression;
      const children = Object.entries(value).map(([key, item]) => ({
        key, original: Array.isArray(value) ? `${expression}[${key}]` : `${expression}.${identifier(key)}`,
        value: item,
      })).map((child) => ({ ...child, result: routed(child.value, child.original, [...path, child.key]) }));
      if (children.every(({ original, result }) => original === result)) return expression;
      if (Array.isArray(value)) return `[\n${children.map(({ result }) => result).join("\n")}\n]`;
      return `{\n...${expression}\n${children.filter(({ original, result }) => original !== result)
        .map(({ key, result }) => `${identifier(key)}: ${result}`).join("\n")}\n}`;
    };
    const fields = new Map();
    for (const path of paths) {
      const binding = bridge.bindings.find(({ wirePath }) => JSON.stringify(wirePath) === JSON.stringify(path));
      assert.ok(binding, `Unmapped normalized input: ${resource.symbol}.${path.join(".")}`);
      assert.deepEqual(binding.bicepPath, path, "The current normalized-body adapter requires identical verified wire/Bicep paths");
      const expression = routed(read(resource.body, path), parameter(path, read(resource.body, path), binding), path);
      if (path.length === 1) fields.set(path[0], expression);
      else {
        if (!fields.has(path[0])) fields.set(path[0], new Map());
        fields.get(path[0]).set(path[1], expression);
      }
    }
    const name = parameter(["name"], resource.name);
    const body = [...fields].map(([key, value]) => typeof value === "string" ? `${key}: ${value}` :
      `${key}: {\n${[...value].map(([field, expression]) => `${field}: ${expression}`).join("\n")}\n}`);
    resourceSources.push(`resource ${resource.symbol} '${bridge.resourceType}' = {\nname: ${name}\n${body.join("\n")}\n}`);
  }
  validateGraph(symbols, edges);
  return { source: ["// Generated from verified source-aware normalized-body bindings.", "targetScope = 'resourceGroup'", "",
    ...declarations, ...resourceSources, ""].join("\n"), parameters, associations, edges };
}

export async function generateBindings(root, source, output, symbols = Object.keys(selections)) {
  assert.ok(symbols.length > 0 && new Set(symbols).size === symbols.length &&
    symbols.every((symbol) => Object.hasOwn(selections, symbol)), "Select distinct qualified resource symbols");
  root = resolve(root); source = resolve(source); output = resolve(output);
  assert.equal(execFileSync("git", ["-C", source, "rev-parse", "HEAD"], { encoding: "utf8" }).trim(),
    sourceCommit, "Unexpected VM POC source revision");
  assert.equal(execFileSync("git", ["-C", source, "status", "--porcelain", "--untracked-files=no"],
    { encoding: "utf8" }).trim(), "", "VM POC source has tracked modifications");
  const tools = await loadToolchain(root);
  const emitter = await buildEmitter(root);
  const baselineBytes = readFileSync(baselinePath);
  const baseline = JSON.parse(baselineBytes);
  const bridges = {}, report = { schemaVersion: "1.0.0", sourceCommit, upstreamRevision: upstream.revision,
    baselineSha256: sha256(baselineBytes), toolchainLockSha256: sha256(readFileSync(join(root, "package-lock.json"))),
    toolchain: tools.versions, upstreamPeerRangeQualified: false,
    compiler: await verifyCompiler(), resources: {}, cases: {} };
  mkdirSync(output, { recursive: true });
  for (const service of ["compute", "network"]) {
    const entries = Object.entries(selections).filter(([symbol, selection]) =>
      symbols.includes(symbol) && selection.service === service);
    if (!entries.length) continue;
    const entrypoint = service === "compute"
      ? ["compute", "resource-manager", "Microsoft.Compute", "Compute", "Compute", "main.tsp"]
      : ["network", "resource-manager", "Microsoft.Network", "Network", "main.tsp"];
    const program = await tools.compiler.compile(tools.compiler.NodeHost, join(source, "specification", ...entrypoint),
      { noEmit: true });
    requireNoErrors(program);
    const definitions = emitter.getProviderDefinitions({ program, options: {}, emitterOutputDir: "" });
    const canonical = await emitCanonical(program, root, entries[0][1].apiVersion,
      { outputFile: `vm-composition-${service}-canonical.json` });
    for (const [symbol, selection] of entries) {
      const selected = selectProjectedCreate(program, definitions,
        { resourceType: selection.type, apiVersion: selection.apiVersion }, tools);
      const correspondence = [];
      const types = emitter.generateTypes(program, selected.provider, (record) => correspondence.push(record));
      requireNoErrors(program);
      const paths = new Map();
      for (const scenario of Object.values(baseline.scenarios))
        for (const resource of scenario.resources.filter((resource) => resource.symbol === symbol))
          for (const path of bodyPaths(resource.body)) paths.set(JSON.stringify(path), path);
      const bridge = createNormalizedBodyBindings({ ...canonical, selected, types, correspondence,
        program, bicep: tools.bicep }, [...paths.values()]);
      bridges[symbol] = bridge;
      report.resources[symbol] = { ...selection, typeCount: types.length, correspondenceCount: correspondence.length,
        bindingCount: bridge.bindings.length,
        schemaSha256: sha256(tools.bicep.writeTypesJson(types)), bindingSha256: sha256(JSON.stringify(bridge)) };
      writeFileSync(join(output, `${symbol}.bindings.json`), JSON.stringify(bridge, null, 2) + "\n");
      writeFileSync(join(output, `${symbol}.types.json`), tools.bicep.writeTypesJson(types));
    }
  }
  return { bridges, report };
}

export function readResourceBindings(output, symbol) {
  assert.ok(Object.hasOwn(selections, symbol), `Unselected resource: ${symbol}`);
  const qualified = JSON.parse(readFileSync(join(qualifiedDirectory, "report.json"), "utf8"));
  const bridge = JSON.parse(readFileSync(join(output, `${symbol}.bindings.json`), "utf8"));
  assert.equal(sha256(JSON.stringify(bridge)), qualified.resources[symbol].bindingSha256,
    `Source-qualified binding changed: ${symbol}`);
  return bridge;
}

export function readResourceSchema(output, symbol) {
  assert.ok(Object.hasOwn(selections, symbol), `Unselected resource: ${symbol}`);
  const qualified = JSON.parse(readFileSync(join(qualifiedDirectory, "report.json"), "utf8"));
  const bytes = readFileSync(join(output, `${symbol}.types.json`));
  assert.equal(sha256(bytes), qualified.resources[symbol].schemaSha256, `Source-qualified schema changed: ${symbol}`);
  return JSON.parse(bytes.toString("utf8"));
}

export function readResourceBlock(output, symbol, { validationArtifacts = true } = {}) {
  const bridge = readResourceBindings(output, symbol);
  const qualified = JSON.parse(readFileSync(join(qualifiedDirectory, "report.json"), "utf8"));
  const baseline = JSON.parse(readFileSync(baselinePath, "utf8"));
  const resource = baseline.scenarios.NewWindows.resources.find((resource) => resource.symbol === symbol);
  const expected = compose(baseline, [resource], { [symbol]: bridge }, [], false);
  const name = `Resource-${symbol}`;
  assert.equal(readFileSync(join(output, `${name}.bicep`), "utf8"), expected.source,
    `Source-qualified template changed: ${symbol}`);
  assert.equal(sha256(readFileSync(join(output, `${name}.json`))), qualified.cases[name].templateSha256,
    `Source-qualified compiled template changed: ${symbol}`);
  assert.deepEqual(expected.parameters, JSON.parse(readFileSync(join(qualifiedDirectory, `${name}.parameters.json`), "utf8")),
    `Source-qualified normalized inputs changed: ${symbol}`);
  if (validationArtifacts)
    assert.deepEqual(JSON.parse(readFileSync(join(output, `${name}.parameters.json`), "utf8")), expected.parameters,
      `Source-qualified template inputs changed: ${symbol}`);
  return { bridge, resource: qualified.resources[symbol], template: qualified.cases[name] };
}

export async function writeTemplate(output, name, result, resourceCount, { validationArtifacts = true } = {}) {
  const path = join(output, `${name}.bicep`);
  writeFileSync(path, result.source);
  const compiled = requireCleanCompilation(await compileBicep(path));
  assert.equal(Object.values(compiled.resources).length, resourceCount);
  assert.equal(Object.keys(compiled.outputs ?? {}).length, 0, "The prototype must not output credentials");
  for (const [parameter, definition] of Object.entries(compiled.parameters)) {
    assert.equal(definition.metadata?.["__bicep_resource_derived_type!"]?.source, result.associations[parameter],
      `Incorrect compiler type association: ${parameter}`);
    if (parameter.endsWith("_properties_osProfile")) assert.equal(definition.type, "secureObject");
  }
  writeFileSync(join(output, `${name}.json`), JSON.stringify(compiled, null, 2) + "\n");
  const parametersDirectory = validationArtifacts ? output : mkdtempSync(join(tmpdir(), "azclips-vm-parameters-"));
  try {
    if (validationArtifacts)
      writeFileSync(join(output, `${name}.parameters.json`), JSON.stringify(result.parameters, null, 2) + "\n");
    else
      copyFileSync(join(output, `${name}.json`), join(parametersDirectory, `${name}.json`));
    const parametersPath = join(parametersDirectory, `${name}.bicepparam`);
    writeFileSync(parametersPath, `using './${name}.json'\n\n` + Object.entries(result.parameters)
      .map(([parameter, { value }]) => `param ${parameter} = ${literal(value)}`).join("\n\n") + "\n");
    const compiledParameters = await compileParameters(parametersPath);
    assert.deepEqual(requireCleanCompilation(compiledParameters), compiled, "Parameter input must use the exact compiled ARM asset");
    assert.deepEqual(compiledParameters.parameters.parameters, result.parameters, "Compiled parameter values changed");
  } finally {
    if (!validationArtifacts) rmSync(parametersDirectory, { recursive: true, force: true });
  }
  return { resourceCount, edges: result.edges,
    sourceSha256: sha256(result.source), templateSha256: sha256(readFileSync(join(output, `${name}.json`))) };
}

export async function generate(root, source, output, reusedSymbols = [], { validationArtifacts = true } = {}) {
  assert.ok(new Set(reusedSymbols).size === reusedSymbols.length &&
    reusedSymbols.every((symbol) => Object.hasOwn(selections, symbol)), "Select distinct qualified reused symbols");
  const remaining = Object.keys(selections).filter((symbol) => !reusedSymbols.includes(symbol));
  assert.ok(remaining.length > 0, "At least one resource must be generated");
  const reused = Object.fromEntries(reusedSymbols.map((symbol) => [symbol,
    readResourceBlock(output, symbol, { validationArtifacts })]));
  const { bridges, report } = await generateBindings(root, source, output, remaining);
  const baseline = JSON.parse(readFileSync(baselinePath, "utf8"));
  for (const [symbol, block] of Object.entries(reused)) {
    bridges[symbol] = block.bridge;
    report.resources[symbol] = block.resource;
  }
  const cases = Object.entries(baseline.scenarios).map(([name, scenario]) =>
    [name, compose(baseline, scenario.resources, bridges, scenario.existingResources)]);
  for (const resource of baseline.scenarios.NewWindows.resources)
    if (!reusedSymbols.includes(resource.symbol))
      cases.push([`Resource-${resource.symbol}`, compose(baseline, [resource], bridges, [], false)]);
  for (const [name, result] of cases) {
    report.cases[name] = await writeTemplate(output, name, result,
      name.startsWith("Resource-") ? 1 : baseline.scenarios[name].resources.length, { validationArtifacts });
  }
  for (const [symbol, block] of Object.entries(reused)) report.cases[`Resource-${symbol}`] = block.template;
  if (reusedSymbols.length) report.reusedResources = reusedSymbols;
  if (validationArtifacts) writeFileSync(join(output, "report.json"), JSON.stringify(report, null, 2) + "\n");
  console.log(JSON.stringify({ output: relative(process.cwd(), output), resources: Object.keys(bridges),
    cases: Object.keys(report.cases) }, null, 2));
  return report;
}

if (process.argv[1] && resolve(process.argv[1]) === fileURLToPath(import.meta.url)) {
  const [root, source, output, ...rest] = process.argv.slice(2);
  assert.ok(root && source && output && rest.length === 0,
    "Use vm-composition.mjs <isolated-toolchain-root> <pinned-source-checkout> <output-directory>");
  await generate(root, source, output);
}
