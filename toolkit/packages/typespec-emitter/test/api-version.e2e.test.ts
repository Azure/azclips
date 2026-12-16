import { dirname, resolve } from "node:path";
import { fileURLToPath } from "node:url";

import { beforeAll, describe, expect, it } from "vitest";
import {
  NodeHost,
  compile,
  normalizePath,
  type CompilerHost,
  type Diagnostic,
} from "@typespec/compiler";
import { idEquals, parseIR, parseTransformedIR, type IR } from "@azure-client-engine/ir";
import { createCommandStep } from "@azure-client-engine/transformers";

const emitter = "@azure-client-engine/typespec-emitter";
const here = dirname(fileURLToPath(import.meta.url));

async function emitFixture(name: string, version?: string): Promise<{
  ir: IR;
  diagnostics: readonly Diagnostic[];
}> {
  const written = new Map<string, string>();
  const host: CompilerHost = {
    ...NodeHost,
    writeFile: async (path, content) => { written.set(normalizePath(path), content); },
    mkdirp: async (path) => path,
  };
  const program = await compile(host, normalizePath(resolve(here, "fixtures", name)), {
    emit: [emitter],
    options: {
      [emitter]: {
        format: "json",
        outputFile: "ir.json",
        ...(version !== undefined ? { "api-version": version } : {}),
      },
    },
  });
  const output = [...written.entries()].find(([path]) => path.endsWith("ir.json"));
  if (!output) throw new Error(`No IR for ${name}: ${program.diagnostics.map((d) => d.message).join("\n")}`);
  return { ir: parseIR(JSON.parse(output[1])), diagnostics: program.diagnostics };
}

function commands(ir: IR) {
  const diagnostics: unknown[] = [];
  const transformed = parseTransformedIR(createCommandStep.run({
    ...ir,
    target: { rootNamespace: ["Example"], projectName: "Example" },
  }, {
    config: {},
    reportDiagnostic: (diagnostic) => diagnostics.push(diagnostic),
  }));
  expect(diagnostics).toEqual([]);
  return transformed.commands;
}

describe("operation-specific API versions through command projection", () => {
  let fixed: Awaited<ReturnType<typeof emitFixture>>;
  let projected: Awaited<ReturnType<typeof emitFixture>>;
  let selected: Awaited<ReturnType<typeof emitFixture>>;

  beforeAll(async () => {
    fixed = await emitFixture("api-version-service.tsp");
    projected = await emitFixture("api-version-projected-service.tsp");
    selected = await emitFixture("api-version-projected-service.tsp", "2024-01-01");
  });

  it("preserves generic-spread literals within one interface and nested client groups", () => {
    expect(fixed.diagnostics.filter((d) => d.severity === "error" || d.code.endsWith("/missing-api-version"))).toEqual([]);
    expect(fixed.ir.sources[0]!.apiVersion.value).toBe("unknown");
    const versions = Object.fromEntries(fixed.ir.operations.map((operation) => [
      operation.pathTemplate + ":" + operation.method,
      operation.apiVersion.value,
    ]));
    expect(versions["/widgets:GET"]).toBe("2020-01-01");
    expect(versions["/widgets:POST"]).toBe("2022-01-01");
    expect(versions["/nested/{id}:GET"]).toBe("2023-01-01");
  });

  it("consumes only the resolved binding, preserving unrelated parameters and body", () => {
    const read = fixed.ir.operations.find((operation) => operation.pathTemplate === "/widgets" && operation.method === "GET")!;
    expect(read.queryParameters.map((parameter) => parameter.wireName)).toEqual(["filter"]);
    expect(read.headerParameters.map((parameter) => parameter.wireName)).toContain("x-trace");
    expect(fixed.ir.operations.find((operation) => operation.method === "POST")!.requestBody).toBeDefined();
    expect(fixed.ir.operations.find((operation) => operation.pathTemplate === "/nested/{id}")!.pathParameters[0]!.wireName).toBe("id");
    for (const command of commands(fixed.ir).filter((command) => command.name !== "HealthWidgets")) {
      expect(command.parameters.some((parameter) => parameter.name === "SelectedVersion")).toBe(false);
      const request = command.steps[0]!.request;
      const bindings = [...request.query, ...request.headers].filter((entry) => entry.wireName === "api-version");
      expect(bindings).toHaveLength(1);
      expect(bindings[0]!.value).toEqual({
        kind: "literal",
        text: fixed.ir.operations.find((operation) => idEquals(operation.id, command.steps[0]!.operation))!.apiVersion.value,
      });
    }
  });

  it("preserves ordinary version projections and header wire names but lets fixed literals win", () => {
    for (const [result, expected] of [[projected, "2025-01-01"], [selected, "2024-01-01"]] as const) {
      expect(result.diagnostics.filter((d) => d.severity === "error" || d.code.endsWith("/missing-api-version"))).toEqual([]);
      expect(result.ir.sources[0]!.apiVersion.value).toBe(expected);
      expect(result.ir.operations.find((operation) => operation.name === "projected")!.apiVersion).toEqual({
        value: expected, location: "query", parameterName: "api-version",
      });
      for (const name of ["compatibleUnion", "compatibleString"]) {
        expect(result.ir.operations.find((operation) => operation.name === name)!.apiVersion).toEqual({
          value: expected, location: "query", parameterName: "api-version",
        });
      }
      expect(result.ir.operations.find((operation) => operation.name === "fixed")!.apiVersion.value).toBe("2021-01-01");
      const header = result.ir.operations.find((operation) => operation.name === "header")!;
      expect(header.apiVersion).toEqual({
        value: expected, location: "header", parameterName: "x-ms-version",
      });
      expect(header.headerParameters.some((parameter) => parameter.wireName === "x-ms-version")).toBe(false);
      const command = commands(result.ir).find((command) => command.name === "HeaderWidgets")!;
      expect(command.steps[0]!.request.headers.filter((entry) => entry.wireName === "x-ms-version"))
        .toEqual([{ wireName: "x-ms-version", value: { kind: "literal", text: expected } }]);
      expect(command.steps[0]!.request.query.some((entry) => entry.wireName === "api-version")).toBe(false);
    }
  });

  it("does not invent a wire version for an unversioned operation or consume a domain version", () => {
    const health = fixed.ir.operations.find((operation) => operation.name === "health")!;
    expect(health.queryParameters.map((parameter) => parameter.wireName)).toEqual(["version"]);
    const command = commands(fixed.ir).find((command) => command.name === "HealthWidgets")!;
    expect(command.steps[0]!.request.query.map((entry) => entry.wireName)).toEqual(["version"]);
  });

  it("does not inherit a service version when the operation declares no version binding", () => {
    for (const result of [projected, selected]) {
      const health = result.ir.operations.find((operation) => operation.name === "health")!;
      expect(health.apiVersion.value).toBe("unknown");
      const command = commands(result.ir).find((command) => idEquals(command.steps[0]!.operation, health.id))!;
      expect(command.steps[0]!.request.query.map((entry) => entry.wireName)).toEqual(["version"]);
      const headers = command.steps[0]!.request.headers.map((entry) => entry.wireName);
      expect(headers).toContain("x-trace");
      expect(headers).not.toContain("api-version");
      expect(headers).not.toContain("x-ms-version");
    }
  });

  it("keeps reinjected fixed-version wire metadata without referencing a consumed parameter", () => {
    const list = fixed.ir.operations.find((operation) => operation.name === "list")!;
    const reinjected = list.semantics!.pageable!.sdk.nextLinkReinjectedParameters;
    expect(reinjected).toHaveLength(2);
    expect(reinjected[0]!.bindings).toEqual([{ location: "query", path: ["api-version"] }]);
    const filter = list.queryParameters.find((parameter) => parameter.wireName === "filter")!;
    expect(reinjected[1]!.bindings).toEqual([{ location: "query", path: ["filter"], parameter: filter.id }]);
    const command = commands(fixed.ir).find((command) => idEquals(command.steps[0]!.operation, list.id))!;
    expect(command.parameters.some((parameter) => parameter.name === "SelectedVersion")).toBe(false);
    expect(command.steps[0]!.request.query.filter((entry) => entry.wireName === "api-version"))
      .toEqual([{ wireName: "api-version", value: { kind: "literal", text: "2020-01-01" } }]);
  });
});

it("reports unresolved or conflicting operation bindings without emitting executable placeholders", async () => {
  const result = await emitFixture("api-version-invalid-service.tsp");
  const diagnostics = result.diagnostics.filter((diagnostic) =>
    diagnostic.severity === "error" && diagnostic.code.startsWith(`${emitter}/`));
  expect(diagnostics).toHaveLength(4);
  for (const operation of ["dynamic", "multiple", "empty", "conflicting"]) {
    expect(diagnostics.some((diagnostic) => diagnostic.message.includes(operation))).toBe(true);
  }
  expect(diagnostics.some((diagnostic) => diagnostic.code.endsWith("/ambiguous-api-version"))).toBe(true);
  expect(result.ir.operations).toEqual([]);
});

it.each([undefined, "2024-01-01"])("rejects a service projection excluded by a recognized binding (%s)", async (version) => {
  const result = await emitFixture("api-version-incompatible-service.tsp", version);
  const errors = result.diagnostics.filter((diagnostic) => diagnostic.severity === "error");
  expect(errors).toHaveLength(1);
  expect(errors[0]!.code).toBe(`${emitter}/incompatible-api-version`);
  expect(errors[0]!.message).toContain("incompatibleUnion");
  expect(errors[0]!.message).toContain(version ?? "2025-01-01");
  expect(result.ir.operations).toEqual([]);
});
