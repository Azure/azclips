import { assert, describe, expect, it } from "vitest";
import {
  PSDeprecatedSchema,
  PSPreviewSchema,
  PsCommandDialectSchema,
  PsTargetDialectSchema,
  PsParameterDialectSchema,
  IRCommandSchema,
  IRTargetSchema,
} from "../src/index.js";

const target = {
  rootNamespace: ["Microsoft", "Azure", "Widgets"],
  projectName: "Widgets",
};

describe("PsTargetDialect", () => {
  it("carries module naming metadata without client-surface declarations", () => {
    const result = PsTargetDialectSchema.safeParse({
      name: "ElasticSan",
      description: "Manages Elastic SAN resources.",
      prefix: "Az",
      subjectPrefix: "ElasticSan",
    });

    expect(result.success).toBe(true);
  });

  it("round-trips PowerShell metadata on the generation target", () => {
    const input = {
      ...target,
      dialect: {
        ps: { name: "Az.Widgets", prefix: "Az", subjectPrefix: "Widget" },
      },
    };

    expect(IRTargetSchema.parse(input)).toEqual(input);
  });

  it("keeps target dialects scoped to PowerShell", () => {
    const result = IRTargetSchema.safeParse({
      ...target,
      dialect: { cli: { name: "widgets" } },
    });

    expect(result.success).toBe(false);
  });
});

describe("PsCommandDialect", () => {
  it("accepts PowerShell processor metadata on a canonical command dialect", () => {
    const result = PsCommandDialectSchema.safeParse({
      verb: "Remove",
      subject: "AzWidget",
      aliases: ["Remove-AzLegacyWidget"],
      defaultParameterSet: "ByName",
      supportsShouldProcess: true,
      confirmImpact: "High",
      examples: ["Remove-AzWidget -Name example"],
      deprecated: { message: "Use Remove-AzWidgetV2 instead." },
      preview: {
        message: "This command is in preview.",
        estimatedGaDate: "2027-01-01",
      },
      helpUri: "https://learn.microsoft.com/powershell/module/az.widgets/remove-azwidget",
      outputTypes: [
        { kind: "model", id: { module: "Widgets", namespace: [], name: "Widget" } },
      ],
      httpPath: { path: "/widgets/{name}", apiVersion: "2025-01-01" },
    });

    expect(result.success).toBe(true);
  });

  it("requires a message for preview metadata", () => {
    const result = PSPreviewSchema.safeParse({ estimatedGaDate: "2027-01-01" });

    expect(result.success).toBe(false);
  });

  it("requires a message for deprecation metadata", () => {
    expect(PSDeprecatedSchema.safeParse({}).success).toBe(false);
  });

  it("rejects an unknown ConfirmImpact value", () => {
    const result = PsCommandDialectSchema.safeParse({
      verb: "Remove",
      subject: "AzWidget",
      confirmImpact: "Critical",
    });

    expect(result.success).toBe(false);
  });

  it("rejects a malformed help URI", () => {
    const result = PsCommandDialectSchema.safeParse({
      verb: "Get",
      subject: "AzWidget",
      helpUri: "docs",
    });

    expect(result.success).toBe(false);
  });

  it("defers family default validation when parsing a standalone command", () => {
    const operation = { module: "Widgets", namespace: [], name: "getByName" };
    const result = IRCommandSchema.safeParse({
      id: { module: "Widgets", subject: "Widget", action: "Get", variant: "ByName" },
      name: "GetWidgetByName",
      template: "atomic",
      server: { module: "Widgets", namespace: [], name: "server" },
      steps: [
        {
          operation,
          request: { method: "GET", path: [], query: [], headers: [] },
          responses: [
            { statusCodes: [{ kind: "exact", code: 200 }], isError: false },
          ],
        },
      ],
      parameters: [],
      surface: { paginated: false },
      dialect: {
        ps: {
          verb: "Get",
          subject: "AzWidget",
          defaultParameterSet: "ByName",
        },
      },
    });

    expect(result.success).toBe(true);
  });
});

describe("PsParameterDialect", () => {
  it("accepts per-set bindings, values, validation, and lifecycle metadata", () => {
    const result = PsParameterDialectSchema.safeParse({
      name: "ResourceGroupName",
      aliases: ["ResourceGroup"],
      parameterSets: [
        { set: "ByName", mandatory: true, position: 0, valueFromPipeline: true },
        { set: "ById", mandatory: false, valueFromPipelineByPropertyName: true },
      ],
      completer: [
        { kind: "string", value: "eastus" },
        { kind: "string", value: "westus" },
      ],
      defaultValue: { kind: "string", value: "eastus" },
      validateSet: ["eastus", "westus"],
      deprecated: { message: "Use Location instead." },
      preview: { message: "This parameter is in preview." },
    });

    expect(result.success).toBe(true);
    assert(result.success);
    expect(result.data.parameterSets?.[0]?.valueFromPipeline).toBe(true);
    expect(result.data.parameterSets?.[1]?.valueFromPipelineByPropertyName).toBe(true);
    expect(result.data.completer).toHaveLength(2);
    expect(result.data.defaultValue).toEqual({ kind: "string", value: "eastus" });
  });

  it("rejects empty completion and validation sets", () => {
    expect(PsParameterDialectSchema.safeParse({ completer: [] }).success).toBe(false);
    expect(PsParameterDialectSchema.safeParse({ validateSet: [] }).success).toBe(false);
  });

  it.each([
    {
      name: "completion values",
      dialect: {
        completer: [
          { kind: "string", value: "eastus" },
          { kind: "string", value: "eastus" },
        ],
      },
    },
    {
      name: "ValidateSet values",
      dialect: { validateSet: ["eastus", "eastus"] },
    },
    {
      name: "named memberships",
      dialect: {
        parameterSets: [
          { set: "ByName", mandatory: true },
          { set: "ByName", mandatory: false },
        ],
      },
    },
    {
      name: "all-set fallbacks",
      dialect: { parameterSets: [{ mandatory: false }, { mandatory: true }] },
    },
  ])("defers duplicate $name checks to PowerShell transformers", ({ dialect }) => {
    expect(PsParameterDialectSchema.safeParse(dialect).success).toBe(true);
  });

  it("accepts one all-set fallback alongside named overrides", () => {
    const result = PsParameterDialectSchema.safeParse({
      parameterSets: [
        { mandatory: false },
        { set: "ByIdentity", mandatory: true, valueFromPipeline: true },
      ],
    });

    expect(result.success).toBe(true);
  });

  it("rejects removed parameter metadata", () => {
    expect(PsParameterDialectSchema.safeParse({ removed: true }).success).toBe(false);
  });

});