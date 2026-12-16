import { describe, expect, it } from "vitest";
import {
  CliCommandDialectSchema,
  CliParameterDialectSchema,
  IRCommandDialectSchema,
  IRCommandParameterDialectSchema,
  cliMandatory,
  cliSpellings,
  type CliCommandDialect,
  type CliParameterDialect,
} from "../src/index.js";

function issues(result: { success: boolean; error?: { issues: { message: string }[] } }): string {
  return result.success ? "" : result.error!.issues.map((issue) => issue.message).join("\n");
}

describe("CLI command dialect", () => {
  it.each<[string, CliCommandDialect]>([
    ["a name", { name: "storage account list" }],
    [
      "every field",
      {
        name: "storage account show",
        aliases: ["storage account get-properties"],
        hidden: false,
        description: "Show the properties of a storage account.",
        defaultParameterSet: "GetProperties",
        examples: [{ title: "List account names", command: "az storage account list --query \"[].name\" -o tsv | sort" }],
        preview: { message: "This command is in preview.", estimatedGaDate: "2027-03-31" },
        deprecated: { replacement: "storage account show", removalDate: "2027-06-30", removalVersion: "1.0.0" },
        api: [{ method: "GET", path: "/subscriptions/{subscriptionId}/providers/Microsoft.Storage/storageAccounts", apiVersion: "2026-04-01" }],
      },
    ],
    ["a preview with no message", { name: "storage account private-link-resource list", preview: {} }],
  ])("accepts %s", (_label, dialect) => {
    expect(issues(CliCommandDialectSchema.safeParse(dialect))).toBe("");
  });

  it.each<[string, unknown, string]>([
    ["no name", {}, "Required"],
    ["an uppercase name", { name: "Storage account list" }, "lowercase kebab-case tokens"],
    ["a double space", { name: "storage  account list" }, "lowercase kebab-case tokens"],
    ["a malformed alias", { name: "storage account show", aliases: ["Storage Show"] }, "lowercase kebab-case tokens"],
    ["a pipe in an example title", { name: "storage account list", examples: [{ title: "a | b", command: "az storage account list" }] }, "cannot contain `|`"],
    ["an empty examples list", { name: "storage account list", examples: [] }, ""],
    ["a malformed GA date", { name: "storage account list", preview: { estimatedGaDate: "next year" } }, "Invalid date"],
    ["an unknown HTTP method", { name: "storage account list", api: [{ method: "FETCH", path: "/x", apiVersion: "1" }] }, ""],
    ["a PowerShell-only field", { name: "storage account list", verb: "Get" }, "Unrecognized key"],
  ])("rejects %s", (_label, dialect, message) => {
    const result = CliCommandDialectSchema.safeParse(dialect);
    expect(result.success).toBe(false);
    expect(issues(result)).toContain(message);
  });
});

describe("CLI parameter dialect", () => {
  it.each<[string, CliParameterDialect]>([
    ["a long option with a short alias", { name: "resource-group", aliases: ["g", "resource-group-name"] }],
    ["a hidden parameter with no name", { hidden: true }],
    ["set membership", { name: "resource-group", parameterSets: [{ set: "ByResourceGroup", mandatory: true }] }],
    ["a help group", { name: "identity-type", group: "Identity" }],
    ["a closed value set", { name: "access-tier", validateSet: ["Hot", "Cool"] }],
    ["a closed value set with an empty-string member", { name: "kind", validateSet: ["", "kitten"] }],
    ["open-enum suggestions", { name: "sku", completer: [{ kind: "string", value: "Standard_LRS" }] }],
    ["lifecycle", { name: "routing-choice", preview: {}, deprecated: { removalDate: "2027-06-30" } }],
    ["a deprecated alias", { name: "enable-hierarchical-namespace", aliases: ["hns"], deprecatedAliases: [{ name: "hierarchical-namespace", hidden: true }] }],
  ])("accepts %s", (_label, dialect) => {
    expect(issues(CliParameterDialectSchema.safeParse(dialect))).toBe("");
  });

  it.each<[string, unknown, string]>([
    ["a dashed name", { name: "--resource-group" }, "bare lowercase kebab-case"],
    ["an uppercase name", { name: "ResourceGroup" }, "bare lowercase kebab-case"],
    ["a one-character name", { name: "g" }, "at least two characters"],
    ["a dashed short alias", { name: "name", aliases: ["-n"] }, "alias is bare"],
    ["a malformed deprecated alias", { name: "target", deprecatedAliases: [{ name: "--target-id" }] }, "alias is bare"],
    ["two memberships", { name: "size", parameterSets: [{ set: "A", mandatory: true }, { set: "B", mandatory: false }] }, "at most 1"],
    ["a PowerShell-only membership field", { name: "size", parameterSets: [{ mandatory: true, position: 0 }] }, "Unrecognized key"],
    ["an empty value set", { name: "sku", validateSet: [] }, ""],
    ["a malformed removal date", { name: "size", deprecated: { removalDate: "soon" } }, "Invalid date"],
    ["a replacement on a deprecated alias", { name: "target", deprecatedAliases: [{ name: "target-id", replacement: "x" }] }, "Unrecognized key"],
  ])("rejects %s", (_label, dialect, message) => {
    const result = CliParameterDialectSchema.safeParse(dialect);
    expect(result.success).toBe(false);
    expect(issues(result)).toContain(message);
  });
});

describe("CLI dialects on commands and parameters", () => {
  it("sit beside PowerShell's in the dialect slots", () => {
    expect(issues(IRCommandDialectSchema.safeParse({ cli: { name: "storage account list" } }))).toBe("");
    expect(issues(IRCommandParameterDialectSchema.safeParse({ cli: { name: "resource-group", aliases: ["g"] } }))).toBe("");
  });

  it("lists every spelling, and none when hidden", () => {
    expect(cliSpellings({ name: "enable-hierarchical-namespace", aliases: ["hns"], deprecatedAliases: [{ name: "hierarchical-namespace" }] }))
      .toEqual(["enable-hierarchical-namespace", "hns", "hierarchical-namespace"]);
    expect(cliSpellings({ hidden: true, name: "edge-zone" })).toEqual([]);
  });

  it("takes requiredness from the membership, else from the shared parameter", () => {
    expect(cliMandatory({ name: "location", parameterSets: [{ mandatory: false }] }, true)).toBe(false);
    expect(cliMandatory({ name: "location" }, true)).toBe(true);
  });
});
