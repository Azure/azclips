/**
 * `ps.derive`'s pure function: annotating `TransformedIR` commands with `dialect.ps`.
 *
 * Built on top of `createCommandStep`, matching how the stages actually run --
 * `ps.derive` never sees a plain `IR`, only the `TransformedIR` `create-command`
 * produces.
 */

import { describe, expect, it } from "vitest";
import { readFileSync } from "node:fs";
import { dirname, join } from "node:path";
import { fileURLToPath } from "node:url";
import { IR_SCHEMA_VERSION, parseIR, parseTransformedIR, type IR, type IRId, type IROperation, type IRParameter, type TransformedIR } from "@azure-client-engine/ir";
import { createCommandStep, psDeriveStep, validatePsDialect, type TransformContext } from "../../src/index.js";
import { deriveDialect } from "../../src/ps/derive.js";

const MODULE = "M";
const SERVER = { module: MODULE, namespace: ["N"], name: "server" };
const API_VERSION = { value: "2026-01-01", location: "query" as const, parameterName: "api-version" };

const id = (name: string, iface?: string): IRId => ({
  module: MODULE,
  namespace: ["N"],
  ...(iface !== undefined ? { interface: iface } : {}),
  name,
});

const pathParam = (name: string, over: Partial<IRParameter> = {}): IRParameter => ({
  id: id(`p.${name}`),
  name,
  wireName: name,
  type: { kind: "primitive", name: "string" },
  optional: false,
  nullable: false,
  ...over,
});

const operation = (over: Partial<IROperation> = {}): IROperation => ({
  id: id("get", "Widgets"),
  name: "get",
  source: MODULE,
  method: "GET",
  pathTemplate: "/widgets",
  pathParameters: [],
  queryParameters: [],
  headerParameters: [],
  responses: [{ statusCode: { kind: "exact", code: 200 }, isError: false }],
  apiVersion: API_VERSION,
  server: SERVER,
  ...over,
});

function document(operations: IROperation[]): IR {
  return parseIR({
    schemaVersion: IR_SCHEMA_VERSION,
    sources: [
      {
        id: MODULE,
        entrypoint: "main.tsp",
        apiVersion: API_VERSION,
        server: SERVER,
        rootNamespace: ["Contoso", "Widgets"],
      },
    ],
    servers: [{ id: SERVER, endpoint: { kind: "literal", url: "https://example.com" } }],
    models: [],
    enums: [],
    operations,
    target: { rootNamespace: ["Contoso", "Widgets"], projectName: "Contoso.Widgets" },
  });
}

function transform(operations: IROperation[]): TransformedIR {
  const diagnostics: Parameters<TransformContext["reportDiagnostic"]>[0][] = [];
  const out = createCommandStep.run(document(operations), {
    config: {}, reportDiagnostic: (diagnostic) => diagnostics.push(diagnostic),
  });
  expect(diagnostics).toEqual([]);
  return parseTransformedIR(out);
}

describe("deriveDialect", () => {
  it("resolves verb and noun for a single-command family, stating no default parameter set", () => {
    const ir = transform([operation()]);

    const out = deriveDialect(ir, { subjectPrefix: "Az" });
    const command = out.commands[0]!;

    expect(command.dialect?.ps?.verb).toBe("Get");
    expect(command.dialect?.ps?.subject).toBe("AzWidget");
    // One implicit set -- naming it would be noise nothing declares.
    expect(command.dialect?.ps?.defaultParameterSet).toBeUndefined();
  });

  it("merges sibling commands sharing subject+action into one family with a shared verb/noun", () => {
    const list = operation({ id: id("list", "Widgets"), name: "list" });
    const listByResourceGroup = operation({
      id: id("listByResourceGroup", "Widgets"),
      name: "listByResourceGroup",
      pathParameters: [pathParam("resourceGroupName")],
    });

    const out = deriveDialect(transform([list, listByResourceGroup]));

    expect(out.commands).toHaveLength(2);
    const ps = out.commands.map((c) => c.dialect?.ps);
    expect(ps.every((p) => p?.verb === "Get")).toBe(true);
    expect(new Set(ps.map((p) => p?.subject)).size).toBe(1);
  });

  it("names one family default on every sibling", () => {
    const top: IRParameter = { id: id("list.top"), name: "top", wireName: "top", type: { kind: "primitive", name: "int32" }, optional: true, nullable: false };
    const list = operation({ id: id("list", "Widgets"), name: "list", queryParameters: [top] });
    const listByResourceGroup = operation({
      id: id("listByResourceGroup", "Widgets"),
      name: "listByResourceGroup",
      pathParameters: [pathParam("resourceGroupName")],
      queryParameters: [top],
    });

    const out = deriveDialect(transform([list, listByResourceGroup]));

    const byVariant = new Map(out.commands.map((c) => [c.id.variant, c]));
    expect(byVariant.get("List")!.dialect?.ps?.defaultParameterSet).toBe("List");
    expect(byVariant.get("ByResourceGroup")!.dialect?.ps?.defaultParameterSet).toBe("List");
    expect(() => parseTransformedIR(out)).not.toThrow();
  });

  it("leaves the default parameter set unstated when the fewest-required sibling has no parameters to declare it on", () => {
    const list = operation({ id: id("list", "Widgets"), name: "list" });
    const listByResourceGroup = operation({
      id: id("listByResourceGroup", "Widgets"),
      name: "listByResourceGroup",
      pathParameters: [pathParam("resourceGroupName")],
    });

    const out = deriveDialect(transform([list, listByResourceGroup]));

    // A bare `List` has nothing to put set membership on, so it can never validly
    // name itself the default -- left unstated rather than invented.
    expect(out.commands.every((c) => c.dialect?.ps?.defaultParameterSet === undefined)).toBe(true);
    expect(() => parseTransformedIR(out)).not.toThrow();
  });

  it("states parameter-set membership only when a family has more than one sibling", () => {
    const list = operation({ id: id("list", "Widgets"), name: "list" });
    const listByResourceGroup = operation({
      id: id("listByResourceGroup", "Widgets"),
      name: "listByResourceGroup",
      pathParameters: [pathParam("resourceGroupName")],
    });

    const out = deriveDialect(transform([list, listByResourceGroup]));

    const byResourceGroup = out.commands.find((c) => c.id.variant === "ByResourceGroup")!;
    const parameter = byResourceGroup.parameters.find((p) => p.name === "ResourceGroupName")!;
    expect(parameter.dialect?.ps?.parameterSets).toEqual([{ set: "ByResourceGroup", mandatory: true }]);
  });

  it("leaves parameter-set membership implicit for a single-command family", () => {
    const out = deriveDialect(
      transform([operation({ pathParameters: [pathParam("id")] })]),
    );

    expect(out.commands[0]!.parameters[0]!.dialect?.ps?.parameterSets).toBeUndefined();
  });

  it("shortens a path parameter that restates the subject, keeping the full name as an alias", () => {
    const out = deriveDialect(
      transform([operation({ pathParameters: [pathParam("widgetsName")] })]),
    );

    const parameter = out.commands[0]!.parameters[0]!;
    expect(parameter.dialect?.ps?.name).toBe("Name");
    expect(parameter.dialect?.ps?.aliases).toEqual(["WidgetsName"]);
  });

  it("derives and validates complete public cmdlet families on real ElasticSan commands", async () => {
    const path = join(
      dirname(fileURLToPath(import.meta.url)), "..", "..", "..", "generator", "test",
      "Ace.Generator.Tests", "TestData", "elasticsan.ir.json",
    );
    const input = parseTransformedIR(JSON.parse(readFileSync(path, "utf8")));
    const identities = input.commands.map((command) => structuredClone(command.id));

    const diagnostics: Parameters<TransformContext["reportDiagnostic"]>[0][] = [];
    const out = parseTransformedIR(await psDeriveStep.run(input, {
      config: { enabled: true, modulePrefix: "Az" },
      reportDiagnostic: (diagnostic) => diagnostics.push(diagnostic),
    }));
    const names = new Map(out.commands.map((command) => [
      `${command.id.subject}.${command.id.action}`,
      `${command.dialect?.ps?.verb}-${command.dialect?.ps?.subject}`,
    ]));

    expect(names.get("ElasticSans.Get")).toBe("Get-AzElasticSan");
    expect(names.get("ElasticSan.RestoreVolume")).toBe("Restore-AzElasticSanVolume");
    expect(names.get("Volumes.PreBackup")).toBe("Backup-AzVolumePre");
    expect(names.get("Volumes.PreRestore")).toBe("Restore-AzVolumePre");
    expect(out.commands.map((command) => command.id)).toEqual(identities);
    expect(diagnostics).toEqual([]);

    const family = out.commands.filter((command) =>
      command.dialect?.ps?.verb === "Get" && command.dialect.ps.subject === "AzElasticSan");
    expect(family.map((command) => command.id.action).sort()).toEqual(["Get", "List", "List"]);
    expect(family.every((command) => command.dialect?.ps?.defaultParameterSet === "BySubscription")).toBe(true);
    for (const command of family) {
      for (const parameter of command.parameters) {
        expect(parameter.dialect?.ps?.parameterSets).toEqual([
          { set: command.id.variant, mandatory: parameter.required },
        ]);
      }
    }
    const get = family.find((command) => command.id.action === "Get")!;
    expect(get.parameters.find((parameter) => parameter.dialect?.ps?.name === "Name")?.dialect?.ps?.parameterSets)
      .toEqual([{ set: "Get", mandatory: true }]);

    const reversed = structuredClone(input);
    reversed.commands.reverse();
    deriveDialect(reversed, { modulePrefix: "Az" });
    expect(reversed.commands.map((command) => command.dialect?.ps?.defaultParameterSet).reverse())
      .toEqual(out.commands.map((command) => command.dialect?.ps?.defaultParameterSet));
  });

  it("keeps a compound create action as one canonical command", () => {
    const input = transform([operation({ id: id("createOrUpdate", "Widgets"), name: "createOrUpdate", method: "PUT" })]);
    const identity = structuredClone(input.commands[0]!.id);

    const out = deriveDialect(input, { modulePrefix: "Az" });

    expect(out.commands).toHaveLength(1);
    expect(out.commands[0]!.id).toEqual(identity);
    expect(out.commands[0]!.dialect?.ps).toMatchObject({ verb: "New", subject: "AzWidget" });
  });

  it("selects the same default when equally required siblings are reordered", () => {
    const input = transform([
      operation({
        id: id("listBySubscription", "Widgets"), name: "listBySubscription",
        pathParameters: [pathParam("subscriptionId")],
      }),
      operation({
        id: id("listByResourceGroup", "Widgets"), name: "listByResourceGroup",
        pathParameters: [pathParam("resourceGroupName")],
      }),
    ]);
    const reversed = structuredClone(input);
    reversed.commands.reverse();

    for (const ir of [input, reversed]) {
      deriveDialect(ir);
      expect(ir.commands.every((command) => command.dialect?.ps?.defaultParameterSet === "ByResourceGroup")).toBe(true);
    }
  });

  it("does not count transport-owned required headers when selecting a default", () => {
    const input = transform([
      operation({
        id: id("listBySubscription", "Widgets"), name: "listBySubscription",
        pathParameters: [pathParam("subscriptionId")],
      }),
      operation({
        id: id("listByResourceGroup", "Widgets"), name: "listByResourceGroup",
        pathParameters: [pathParam("resourceGroupName")],
        headerParameters: [pathParam("accept", { wireName: "Accept" })],
      }),
    ]);

    deriveDialect(input);

    expect(input.commands.every((command) => command.dialect?.ps?.defaultParameterSet === "ByResourceGroup")).toBe(true);
  });

  it("avoids case-insensitive collisions with another parameter's name or alias", () => {
    for (const alias of [false, true]) {
      const input = transform([operation({
        pathParameters: [pathParam("widgetsNAME")],
        queryParameters: [pathParam(alias ? "other" : "name", { optional: true })],
      })]);
      if (alias) input.commands[0]!.parameters[1]!.dialect = { ps: { aliases: ["name"] } };

      deriveDialect(input);

      expect(input.commands[0]!.parameters[0]!.dialect?.ps?.name).toBeUndefined();
    }
  });

  it("checks shortening against names and aliases across Get and List siblings", () => {
    for (const alias of [false, true]) {
      const input = transform([
        operation({ pathParameters: [pathParam("widgetsName")] }),
        operation({
          id: id("list", "Widgets"), name: "list",
          queryParameters: [pathParam(alias ? "filter" : "name", { optional: true })],
        }),
      ]);
      if (alias) input.commands[1]!.parameters[0]!.dialect = { ps: { aliases: ["NAME"] } };

      const diagnostics: unknown[] = [];
      deriveDialect(input);
      validatePsDialect(input, (diagnostic) => diagnostics.push(diagnostic));

      expect(input.commands[0]!.parameters[0]!.dialect?.ps?.name).toBeUndefined();
      expect(diagnostics).toEqual([]);
      parseTransformedIR(input);
    }
  });

  it("shortens repeated public parameters consistently and rejects competing shortening proposals independent of order", () => {
    for (const competing of [false, true]) {
      const input = transform([
        operation({ pathParameters: [pathParam("widgetsName")] }),
        operation({
          id: id("list", "Widgets"), name: "list",
          pathParameters: [pathParam(competing ? "widgetName" : "widgetsName")],
        }),
      ]);
      const reversed = structuredClone(input);
      reversed.commands.reverse();

      for (const ir of [input, reversed]) {
        deriveDialect(ir);
        const diagnostics: unknown[] = [];
        validatePsDialect(ir, (diagnostic) => diagnostics.push(diagnostic));
        expect(ir.commands.every((command) =>
          command.parameters[0]!.dialect?.ps?.name === (competing ? undefined : "Name"))).toBe(true);
        expect(diagnostics).toEqual([]);
        parseTransformedIR(ir);
      }
    }
  });

  it("normalizes atomic PUT updates without renaming PATCH siblings", () => {
    const input = transform([
      operation({ id: id("updateByName", "Widgets"), name: "updateByName", method: "PUT" }),
      operation({ id: id("updateById", "Widgets"), name: "updateById", method: "PATCH" }),
    ]);

    deriveDialect(input);

    expect(input.commands.map((command) => command.dialect?.ps?.verb)).toEqual(["Set", "Update"]);
    expect(input.commands.every((command) => command.dialect?.ps?.defaultParameterSet === undefined)).toBe(true);
    parseTransformedIR(input);
  });

  it("derives module metadata without adding models or parameters", () => {
    const get = operation({
      pathParameters: [pathParam("resourceGroupName"), pathParam("widgetsName")],
    });
    const remove = operation({
      id: id("delete", "Widgets"),
      name: "delete",
      method: "DELETE",
      pathParameters: [
        pathParam("resourceGroupName", { id: id("delete.resourceGroupName") }),
        pathParam("widgetsName", { id: id("delete.widgetsName") }),
      ],
    });

    const out = deriveDialect(transform([get, remove]), {
      modulePrefix: "Az",
      subjectPrefix: "Contoso",
    });

    expect(out.target.dialect?.ps).toEqual({
      name: "Contoso.Widgets",
      prefix: "Az",
      subjectPrefix: "Contoso",
    });
    expect(out.models).toEqual([]);
    expect(out.commands.every((command) => command.parameters.length === 2)).toBe(true);
    expect(() => parseTransformedIR(out)).not.toThrow();
  });

  it("derives dialect metadata idempotently", () => {
    const out = deriveDialect(
      transform([operation({ pathParameters: [pathParam("widgetsName")] })]),
    );

    const once = structuredClone(out);
    deriveDialect(out);

    expect(out).toEqual(once);
    expect(() => parseTransformedIR(out)).not.toThrow();
  });

  it("marks a mutating command with SupportsShouldProcess and Medium confirm impact", () => {
    const out = deriveDialect(transform([operation({ id: id("create", "Widgets"), name: "create", method: "PUT" })]));

    expect(out.commands[0]!.dialect?.ps?.supportsShouldProcess).toBe(true);
    expect(out.commands[0]!.dialect?.ps?.confirmImpact).toBe("Medium");
  });

  it("marks a read-before-write update with SupportsShouldProcess", () => {
    const input = transform([
      operation(),
      operation({ id: id("update", "Widgets"), name: "update", method: "PUT" }),
    ]);
    const [read, write] = input.commands;
    write!.template = "getPut";
    write!.steps.unshift(read!.steps[0]!);
    input.commands = [write!];
    parseTransformedIR(input);

    deriveDialect(input);

    expect(write!.dialect?.ps).toMatchObject({ verb: "Update", supportsShouldProcess: true, confirmImpact: "Medium" });
  });

  it("leaves a non-mutating command without SupportsShouldProcess", () => {
    const out = deriveDialect(transform([operation()]));

    expect(out.commands[0]!.dialect?.ps?.supportsShouldProcess).toBeUndefined();
    expect(out.commands[0]!.dialect?.ps?.confirmImpact).toBeUndefined();
  });

  it("hides a command projected from an internal operation", () => {
    const out = deriveDialect(transform([operation({ access: "internal" })]));

    expect(out.commands[0]!.dialect?.ps?.hidden).toBe(true);
  });

  it("mutates commands in place rather than returning a copy", () => {
    const ir = transform([operation()]);
    const out = deriveDialect(ir);

    expect(out).toBe(ir);
  });
});
