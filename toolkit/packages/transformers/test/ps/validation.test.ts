import { describe, expect, it } from "vitest";
import { IRCommandSchema, type IRCommand, type PsParameterDialect } from "@azure-client-engine/ir";
import { validatePsDialect } from "../../src/index.js";

function command(variant = "ByName"): IRCommand {
  return IRCommandSchema.parse({
    id: { module: "Widgets", subject: "Widget", action: "Get", variant },
    name: `GetWidget${variant}`, template: "atomic",
    server: { module: "Widgets", namespace: [], name: "server" },
    steps: [{
      operation: { module: "Widgets", namespace: [], name: "get" },
      request: { method: "GET", path: [], query: [], headers: [] },
      responses: [{ statusCodes: [{ kind: "exact", code: 200 }], isError: false }],
    }],
    parameters: [{
      name: "Name", source: { kind: "path", parameter: { module: "Widgets", namespace: [], name: "name" } },
      type: { kind: "primitive", name: "string" }, required: true, nullable: false,
      dialect: { ps: { parameterSets: [{ set: variant, mandatory: true }] } },
    }],
    surface: { paginated: false },
    dialect: { ps: { verb: "Get", subject: "AzWidget", defaultParameterSet: "ByName" } },
  });
}

function codes(commands: IRCommand[]): string[] {
  const result: string[] = [];
  validatePsDialect({ commands }, (d) => result.push(d.code.split("/").pop()!));
  return result;
}

describe("PowerShell semantic validation", () => {
  it.each<{ label: string; dialect: PsParameterDialect; code: string }>([
    {
      label: "completion values",
      dialect: { completer: [{ kind: "string", value: "eastus" }, { kind: "string", value: "eastus" }] },
      code: "duplicate-completer-value",
    },
    {
      label: "ValidateSet values", dialect: { validateSet: ["eastus", "eastus"] },
      code: "duplicate-validate-set-value",
    },
    {
      label: "named memberships",
      dialect: { parameterSets: [{ set: "ByName", mandatory: true }, { set: "byname", mandatory: false }] },
      code: "duplicate-parameter-set",
    },
    {
      label: "all-set fallbacks",
      dialect: { parameterSets: [{ mandatory: true }, { mandatory: false }] },
      code: "duplicate-parameter-set-fallback",
    },
  ])("rejects duplicate $label outside generic IR parsing", ({ dialect, code }) => {
    const input = command();
    input.parameters[0]!.dialect = { ps: dialect };

    expect(() => IRCommandSchema.parse(input)).not.toThrow();
    expect(codes([input])).toEqual([code]);
  });

  it("distinguishes typed completion literals and permits a fallback with a named override", () => {
    const input = command();
    input.parameters[0]!.dialect = {
      ps: {
        completer: [{ kind: "string", value: "1" }, { kind: "number", value: 1 }],
        parameterSets: [{ mandatory: false }, { set: "ByName", mandatory: true }],
      },
    };

    expect(codes([input])).toEqual([]);
  });

  it("resolves family coverage across siblings and requires consistent defaults", () => {
    const byName = command();
    const byId = command("ById");
    expect(codes([byId, byName])).toEqual([]);

    byId.dialect!.ps!.defaultParameterSet = "ById";
    expect(codes([byName, byId])).toEqual(["inconsistent-default-parameter-set"]);

    delete byId.dialect!.ps!.defaultParameterSet;
    expect(codes([byName, byId])).toEqual(["inconsistent-default-parameter-set"]);
  });

  it("does not let internal or hidden parameters cover a default set", () => {
    for (const internal of [false, true]) {
      const input = command();
      if (internal) input.parameters[0]!.access = "internal";
      else input.parameters[0]!.dialect!.ps!.hidden = true;

      expect(codes([input])).toEqual(["uncovered-default-parameter-set"]);
    }
  });

  it("accepts visible implicit and all-set memberships but not an unrelated named set", () => {
    const input = command();
    input.parameters[0]!.dialect = { ps: {} };
    expect(codes([input])).toEqual([]);

    input.parameters[0]!.dialect!.ps!.parameterSets = [{ mandatory: false }];
    expect(codes([input])).toEqual([]);

    input.parameters[0]!.dialect!.ps!.parameterSets = [{ set: "Other", mandatory: false }];
    expect(codes([input])).toEqual(["uncovered-default-parameter-set"]);
  });

  it("checks effective names and aliases case-insensitively", () => {
    const input = command();
    input.parameters.push({
      ...structuredClone(input.parameters[0]!),
      name: "Other",
      dialect: { ps: { aliases: ["NAME"] } },
    });

    expect(codes([input])).toEqual(["duplicate-parameter-name"]);
  });

  it("groups defaults by resolved cmdlet identity rather than canonical action", () => {
    const get = command();
    const list = command("ById");
    list.id.action = "List";
    list.dialect!.ps!.verb = "get";
    list.dialect!.ps!.subject = "azwidget";
    list.dialect!.ps!.defaultParameterSet = "ById";

    expect(codes([get, list])).toEqual(["inconsistent-default-parameter-set"]);

    list.id.action = get.id.action;
    list.dialect!.ps!.subject = "AzOtherWidget";
    expect(codes([get, list])).toEqual([]);
  });

  it("allows repeated public parameters but rejects family-wide name and alias collisions", () => {
    const get = command();
    const list = command("ById");
    list.id.action = "List";
    get.parameters[0]!.dialect!.ps!.aliases = ["WidgetName"];
    list.parameters[0]!.name = "OtherCanonicalName";
    list.parameters[0]!.dialect!.ps!.name = "name";
    list.parameters[0]!.dialect!.ps!.aliases = ["widgetname"];
    expect(codes([get, list])).toEqual([]);

    list.parameters[0]!.dialect!.ps!.name = "Filter";
    expect(codes([get, list])).toEqual(["duplicate-parameter-name"]);

    list.parameters[0]!.dialect!.ps!.aliases = ["NAME"];
    expect(codes([get, list])).toEqual(["duplicate-parameter-name"]);

    list.parameters[0]!.dialect!.ps!.hidden = true;
    expect(codes([get, list])).toEqual([]);
  });
});
