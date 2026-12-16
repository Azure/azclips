import { describe, expect, it } from "vitest";
import { emptyIR, parseTransformedIR, type TransformedIR } from "@azure-client-engine/ir";
import { createCommandStep, psDeriveStep, type TransformContext } from "../../src/index.js";

const server = { module: "Microsoft.Test", namespace: [], name: "server" };
const apiVersion = { value: "2025-04-01", location: "query" as const, parameterName: "api-version" };

function transformed(): TransformedIR {
  const context: TransformContext = { config: {}, reportDiagnostic: () => {} };
  return createCommandStep.run({
    ...emptyIR(),
    target: { rootNamespace: ["Microsoft", "Test"], projectName: "Microsoft.Test" },
    sources: [{
      id: "Microsoft.Test", entrypoint: "main.tsp", apiVersion, server,
      rootNamespace: ["Microsoft", "Test"],
    }],
    servers: [{ id: server, endpoint: { kind: "literal", url: "https://example.com" } }],
    operations: [{
      id: { module: "Microsoft.Test", namespace: ["Things"], name: "get" },
      name: "get", method: "GET", source: "Microsoft.Test", server, apiVersion,
      pathTemplate: "/things", pathParameters: [], queryParameters: [], headerParameters: [],
      responses: [{ statusCode: { kind: "exact", code: 200 }, isError: false }],
    }],
  }, context) as TransformedIR;
}

function run(config: Record<string, unknown>, input = transformed()) {
  const diagnostics: Parameters<TransformContext["reportDiagnostic"]>[0][] = [];
  const out = psDeriveStep.run(input, { config: { enabled: true, ...config }, reportDiagnostic: (d) => diagnostics.push(d) }) as TransformedIR;
  return { out, diagnostics };
}

describe("ps.derive step", () => {
  it("leaves unconfigured and disabled runs unchanged, including emit-only IR", () => {
    for (const config of [{}, { enabled: false }, { enabled: null }]) {
      const input = emptyIR();
      const diagnostics: unknown[] = [];
      expect(psDeriveStep.run(input, { config, reportDiagnostic: (d) => diagnostics.push(d) })).toBe(input);
      expect(input).toEqual(emptyIR());
      expect(diagnostics).toEqual([]);
    }
  });

  it("treats null prefixes as absent options", () => {
    const { out, diagnostics } = run({ modulePrefix: null, subjectPrefix: null });
    expect(diagnostics).toEqual([]);
    expect(out.commands[0]!.dialect?.ps?.subject).toBe("Thing");
    expect(out.target.dialect?.ps).toEqual({ name: "Microsoft.Test" });
    expect(parseTransformedIR(out)).toEqual(out);
  });

  it("reports missing command projection only when derivation is enabled", () => {
    const diagnostics: { code: string }[] = [];
    psDeriveStep.run(emptyIR(), { config: { enabled: true }, reportDiagnostic: (d) => diagnostics.push(d) });
    expect(diagnostics).toMatchObject([{ code: expect.stringContaining("/missing-commands") }]);
  });

  it("reads each run's options from its context and leaves no state between runs", () => {
    const input = transformed();
    const { out, diagnostics } = run({ modulePrefix: "Az", subjectPrefix: "Test" }, input);

    expect(out).toBe(input);
    expect(out).not.toHaveProperty("ps");
    expect(out.commands[0]!.dialect?.ps?.subject).toBe("AzTestThing");
    expect(parseTransformedIR(out)).toEqual(out);
    expect(diagnostics).toEqual([]);
    expect(run({}).out.commands[0]!.dialect?.ps?.subject).toBe("Thing");
  });

  it("warns about unknown options without failing derivation", () => {
    const { out, diagnostics } = run({ modulPrefix: "Az" });

    expect(diagnostics).toMatchObject([{ severity: "warning", code: expect.stringContaining("/unknown-option") }]);
    expect(out.commands[0]!.dialect?.ps?.subject).toBe("Thing");
  });

  it("reports all invalid options before writing any metadata", () => {
    const { out, diagnostics } = run({ enabled: "yes", modulePrefix: 42, subjectPrefix: "" });

    expect(diagnostics).toHaveLength(3);
    expect(diagnostics.every((d) => d.severity === "error" && d.code.endsWith("/invalid-option"))).toBe(true);
    expect(out.target.dialect).toBeUndefined();
    expect(out.commands[0]!.dialect).toBeUndefined();
  });

  it("reports PowerShell semantic errors through the stage context", () => {
    const input = transformed();
    input.commands[0]!.parameters = [{
      name: "Location", source: { kind: "query", parameter: { module: "Microsoft.Test", namespace: [], name: "location" } },
      type: { kind: "primitive", name: "string" }, required: false, nullable: false,
      dialect: { ps: { validateSet: ["eastus", "eastus"] } },
    }];

    const { diagnostics } = run({}, input);

    expect(diagnostics).toMatchObject([{ severity: "error", code: expect.stringContaining("/duplicate-validate-set-value") }]);
  });
});
