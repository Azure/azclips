/**
 * `ace` CLI tests.
 *
 * Exercises the `run()` contract at the argv/exit-code boundary: flag parsing for
 * `ace compile`, loading the `aceconfig.yaml` (finding it, checking the CLI's own
 * keys, and flag overrides), and compiles through the real backbone against the
 * committed `packages/ir/examples/pets.tsp`.
 *
 * stdout/stderr are captured (not forwarded) so assertions can inspect the
 * emitted text without polluting the test reporter.
 */

import { copyFileSync, existsSync, mkdirSync, mkdtempSync, readdirSync, readFileSync, rmSync, writeFileSync } from "node:fs";
import { tmpdir } from "node:os";
import { dirname, join, resolve } from "node:path";
import { fileURLToPath } from "node:url";

import { afterAll, beforeAll, describe, expect, it, vi } from "vitest";
import { IR_SCHEMA_VERSION, idEquals, parseIR, parseTransformedIR, type IR } from "@azure-client-engine/ir";

import { run } from "../src/index.js";
import { createFsSink } from "../src/compile-command.js";
import { resolveGeneratorHost } from "../src/generator-host.js";
import { STANDALONE_SPEC_VARIABLE } from "../src/staging.js";
import { createGitHubFixture, gitAvailable, type GitHubFixture } from "./github-fixture.js";

// The csharp generation e2e runs only when the .NET generator host has been
// built (dotnet build packages/generator/host). Otherwise it is skipped, so the
// pure-Node test run stays green without a .NET toolchain.
let generatorHostBuilt = false;
try {
  resolveGeneratorHost();
  generatorHostBuilt = true;
} catch {
  generatorHostBuilt = false;
}

/** Recursively list every file under `root`. */
function walkFiles(root: string): string[] {
  const out: string[] = [];
  for (const entry of readdirSync(root, { withFileTypes: true })) {
    const full = join(root, entry.name);
    if (entry.isDirectory()) out.push(...walkFiles(full));
    else out.push(full);
  }
  return out;
}

const PETS_TSP = resolve(
  dirname(fileURLToPath(import.meta.url)),
  "..",
  "..",
  "ir",
  "examples",
  "pets.tsp",
);

/** Run the CLI with stdout/stderr captured instead of printed. */
async function captureRun(
  argv: string[],
  options: { cwd?: string } = {},
): Promise<{ code: number; out: string; err: string }> {
  const out: string[] = [];
  const err: string[] = [];
  const push = (bucket: string[]) =>
    ((chunk: string | Uint8Array): boolean => {
      bucket.push(typeof chunk === "string" ? chunk : Buffer.from(chunk).toString("utf8"));
      return true;
    }) as typeof process.stdout.write;
  const outSpy = vi.spyOn(process.stdout, "write").mockImplementation(push(out));
  const errSpy = vi.spyOn(process.stderr, "write").mockImplementation(push(err));
  try {
    const code = await run(argv, options);
    return { code, out: out.join(""), err: err.join("") };
  } finally {
    outSpy.mockRestore();
    errSpy.mockRestore();
  }
}

/** A YAML string for a path, quoted so a Windows path's backslashes and colon survive. */
const yamlPath = (path: string): string => JSON.stringify(path);

/** Write an aceconfig file from its lines, and return its path. */
function writeConfig(path: string, lines: string[]): string {
  mkdirSync(dirname(path), { recursive: true });
  writeFileSync(path, lines.join("\n") + "\n", "utf8");
  return path;
}

/** The lines that keep a run to emit and transforms, so it needs no .NET generator host. */
const NO_GENERATOR = ["stages:", "  csharp:", "    disabled: true"];

let dir: string;
let standaloneBefore: string | undefined;

beforeAll(() => {
  // The fixtures live outside any specs repo, so their runs copy them as they are.
  standaloneBefore = process.env[STANDALONE_SPEC_VARIABLE];
  process.env[STANDALONE_SPEC_VARIABLE] = "1";
  dir = mkdtempSync(join(tmpdir(), "ace-cli-"));
  writeConfig(join(dir, "good.yaml"), ["schema-version: 1"]);
  writeConfig(join(dir, "list.yaml"), ["- 1", "- 2"]);
  writeConfig(join(dir, "bad.yaml"), ["schema-version: 1", "stages: [csharp"]);
  // A UTF-8 BOM, as Windows editors often write.
  writeFileSync(join(dir, "bom.yaml"), "\uFEFFschema-version: 1\n", "utf8");
});

afterAll(() => {
  if (standaloneBefore === undefined) delete process.env[STANDALONE_SPEC_VARIABLE];
  else process.env[STANDALONE_SPEC_VARIABLE] = standaloneBefore;
  rmSync(dir, { recursive: true, force: true });
});

/**
 * Parse a captured snapshot, whichever phase it belongs to.
 *
 * The document changes shape partway through the sequence: snapshots up to
 * `create-command` are `IR`, and from it onward `TransformedIR`. Both roots are
 * strict, so the wrong parser rejects — which is the point, and why this picks by
 * content rather than assuming a position.
 */
function parseSnapshot(file: string): IR {
  const raw: unknown = JSON.parse(readFileSync(file, "utf8"));
  return typeof raw === "object" && raw !== null && "commands" in raw
    ? parseTransformedIR(raw)
    : parseIR(raw);
}

describe("ace: dispatch", () => {
  it("prints usage and exits 0 with no args", async () => {
    const { code, out } = await captureRun([]);
    expect(code).toBe(0);
    expect(out).toContain("ace compile [<config>]");
  });

  it("prints usage for `help`", async () => {
    const { code, out } = await captureRun(["help"]);
    expect(code).toBe(0);
    expect(out).toContain("Usage:");
  });

  it("rejects an unknown command with exit 2", async () => {
    const { code, err } = await captureRun(["frobnicate"]);
    expect(code).toBe(2);
    expect(err).toContain("Unknown command: frobnicate");
  });
});

describe("ace compile: PowerShell derivation", () => {
  it("enables ps.derive through YAML stage config and captures validated metadata", async () => {
    const outDir = join(dir, "ps-derive");
    const config = writeConfig(join(dir, "ps-derive.yaml"), [
      "schema-version: 1",
      `tsp-location: ${yamlPath(PETS_TSP)}`,
      `output-dir: ${yamlPath(outDir)}`,
      ...NO_GENERATOR,
      "  ps.derive:",
      "    options:",
      "      enabled: true",
      "      modulePrefix: Az",
    ]);

    const { code, err } = await captureRun(["compile", config, "--capture-ir"]);
    expect(code, err).toBe(0);
    const capture = walkFiles(join(outDir, "ir")).find((file) => file.endsWith("-ps.derive.json"));
    expect(capture).toBeDefined();
    const ir = parseTransformedIR(JSON.parse(readFileSync(capture!, "utf8")));
    expect(ir.schemaVersion).toBe(IR_SCHEMA_VERSION);
    expect(ir.target.dialect?.ps).toMatchObject({ name: "PetStore", prefix: "Az" });
    expect(ir.commands.length).toBeGreaterThan(0);
    expect(ir.commands.every((command) => command.dialect?.ps?.subject.startsWith("Az"))).toBe(true);
  });
});

describe("ace compile: argument parsing", () => {
  it("fails when no config is named and the current directory has none, flags or not", async () => {
    // `dir` holds no aceconfig.yaml.
    for (const args of [[], ["--tsp-location", PETS_TSP, "--out-dir", join(dir, "flags-only")]]) {
      const { code, err } = await captureRun(["compile", ...args], { cwd: dir });
      expect(code, args.join(" ")).toBe(2);
      expect(err).toContain(`no aceconfig.yaml in the current directory '${dir}'`);
    }
    expect(existsSync(join(dir, "flags-only"))).toBe(false);
  });

  it("fails when neither the config nor a flag sets tsp-location", async () => {
    const { code, err } = await captureRun(["compile", join(dir, "good.yaml")]);
    expect(code).toBe(2);
    expect(err).toContain("missing 'tsp-location'");
  });

  it("rejects an unknown flag", async () => {
    const { code, err } = await captureRun(["compile", "--nope"]);
    expect(code).toBe(2);
    expect(err).toContain("Unknown option '--nope'");
  });

  it("has no --root-namespace: document facts come only from the config", async () => {
    const { code, err } = await captureRun(["compile", "--root-namespace", "Contoso.Pets"]);
    expect(code).toBe(2);
    expect(err).toContain("Unknown option '--root-namespace'");
  });

  it("has no --generator: every stage runs unless the config disables it", async () => {
    const { code, err } = await captureRun(["compile", "--generator", "csharp"]);
    expect(code).toBe(2);
    expect(err).toContain("Unknown option '--generator'");
  });

  it("has no --config: the config file is the positional argument", async () => {
    const { code, err } = await captureRun(["compile", "--config", join(dir, "good.yaml")]);
    expect(code).toBe(2);
    expect(err).toContain("Unknown option '--config'");
  });

  it("rejects a second positional argument", async () => {
    const { code, err } = await captureRun(["compile", "a.yaml", "b.yaml"]);
    expect(code).toBe(2);
    expect(err).toContain("expected one config file, got 2: a.yaml, b.yaml");
  });
});

describe("ace compile: loading the config file", () => {
  it("fails when the config file does not exist", async () => {
    const { code, err } = await captureRun([
      "compile",
      join(dir, "missing.yaml"),
      "--tsp-location",
      PETS_TSP,
    ]);
    expect(code).toBe(2);
    expect(err).toContain("@azure-client-engine/cli/unreadable-config");
  });

  it("fails when the config is not a map", async () => {
    const { code, err } = await captureRun([
      "compile",
      join(dir, "list.yaml"),
      "--tsp-location",
      PETS_TSP,
    ]);
    expect(code).toBe(2);
    expect(err).toContain("@azure-client-engine/cli/invalid-setting");
    expect(err).toContain("must be a map of settings, not a list");
  });

  it("reports a YAML syntax error at its location", async () => {
    const { code, err } = await captureRun([
      "compile",
      join(dir, "bad.yaml"),
      "--tsp-location",
      PETS_TSP,
    ]);
    expect(code).toBe(2);
    expect(err).toMatch(/bad\.yaml:\d+:\d+ @azure-client-engine\/cli\/invalid-yaml:/);
  });

  it("requires schema-version, which an old JSON config lacks", async () => {
    const configPath = join(dir, "old.json");
    writeFileSync(configPath, JSON.stringify({ pipeline: { csharp: false } }), "utf8");

    const { code, err } = await captureRun([
      "compile",
      configPath,
      "--tsp-location",
      PETS_TSP,
    ]);
    expect(code).toBe(2);
    expect(err).toContain("@azure-client-engine/cli/missing-setting");
    expect(err).toContain("'schema-version' is required");
  });

  it("checks its run inputs, reporting every problem before anything is staged", async () => {
    const configPath = writeConfig(join(dir, "bad-inputs", "aceconfig.yaml"), [
      "schema-version: 2",
      "output-dir: 7",
      "additional-directories:",
      "  - ../shared",
      "  - 3",
      '  - ""',
      "entrypoints:",
      "  - path: a.tsp",
      "  - path: b.tsp",
    ]);

    const { code, err } = await captureRun([
      "compile",
      configPath,
      "--tsp-location",
      PETS_TSP,
    ]);
    expect(code).toBe(2);
    expect(err).toContain("'schema-version' must be 1, not the number 2.");
    expect(err).toContain("'output-dir' must be a path, not the number 7.");
    expect(err).toContain("'additional-directories[1]' must be a path, not the number 3.");
    expect(err).toContain("'additional-directories[2]' must be a path, not an empty string.");
    expect(err).toContain("'entrypoints' lists 2 entrypoints; only one is supported");
    expect(existsSync(join(dir, "bad-inputs", "source"))).toBe(false);
  });

  it("requires 'additional-directories' to be a list", async () => {
    const configPath = writeConfig(join(dir, "single-directory", "aceconfig.yaml"), [
      "schema-version: 1",
      "additional-directories: ../shared",
    ]);

    const { code, err } = await captureRun(["compile", configPath, "--tsp-location", PETS_TSP]);
    expect(code).toBe(2);
    expect(err).toContain("'additional-directories' must be a list of folders, not '../shared'.");
  });

  it("checks a GitHub URL in its run inputs, and in --tsp-location", async () => {
    const configPath = writeConfig(join(dir, "bad-urls", "aceconfig.yaml"), [
      "schema-version: 1",
      "tsp-location: https://gitlab.com/contoso/specs/tree/main/spec",
      "additional-directories:",
      "  - ../shared",
      "  - https://github.com/contoso/specs",
    ]);

    const { code, err } = await captureRun(["compile", configPath]);
    expect(code).toBe(2);
    expect(err).toContain(
      "'tsp-location' must be a path or a GitHub URL (https://github.com/<owner>/<repo>/tree/<ref>/<path>): " +
        "'https://gitlab.com/contoso/specs/tree/main/spec' is not on https://github.com/",
    );
    expect(err).toContain("'additional-directories[1]' must be a path or a GitHub URL");
    expect(err).toContain("'https://github.com/contoso/specs' names no ref");
    expect(existsSync(join(dir, "bad-urls", "source"))).toBe(false);

    const flag = await captureRun([
      "compile",
      join(dir, "good.yaml"),
      "--tsp-location",
      "https://github.com/contoso/specs/pull/1",
    ]);
    expect(flag.code).toBe(2);
    expect(flag.err).toContain("compile: --tsp-location 'https://github.com/contoso/specs/pull/1' has '/pull/'");
  });

  it.runIf(generatorHostBuilt)("tolerates a leading UTF-8 BOM in the config file", async () => {
    const { code } = await captureRun([
      "compile",
      join(dir, "bom.yaml"),
      "--tsp-location",
      PETS_TSP,
      "--out-dir",
      join(dir, "bom-out"),
    ]);
    expect(code).toBe(0);
  });
});

describe("ace compile: aceconfig.yaml", () => {
  it("resolves its paths against its own folder, and writes output there by default", async () => {
    const root = join(dir, "file-paths");
    mkdirSync(join(root, "spec"), { recursive: true });
    copyFileSync(PETS_TSP, join(root, "spec", "pets.tsp"));
    const configPath = writeConfig(join(root, "ext", "aceconfig.yaml"), [
      "schema-version: 1",
      "tsp-location: ../spec",
      "entrypoints:",
      "  - path: pets.tsp",
      "    api-version: 2025-01-01",
      "root-namespace: Contoso.Pets",
      ...NO_GENERATOR,
    ]);

    const { code, err } = await captureRun(["compile", configPath, "--capture-ir"]);
    expect(code, err).toBe(0);

    // The output lands next to the file, whatever the current directory is, and the
    // keys the CLI does not take reach the compiler: here a fact, and `stages`.
    const captures = walkFiles(join(root, "ext", "ir")).filter((f) => f.endsWith(".json")).sort();
    const last = parseSnapshot(captures.at(-1)!);
    expect(last.target?.rootNamespace).toEqual(["Contoso", "Pets"]);
    expect(walkFiles(join(root, "ext")).some((f) => f.endsWith(".cs"))).toBe(false);
  });

  it("is found in the current directory when no config is named", async () => {
    const cwd = join(dir, "found-in-cwd");
    writeConfig(join(cwd, "aceconfig.yaml"), [
      "schema-version: 1",
      `tsp-location: ${yamlPath(PETS_TSP)}`,
      ...NO_GENERATOR,
    ]);

    const { code, err } = await captureRun(["compile", "--capture-ir"], { cwd });
    expect(code, err).toBe(0);
    expect(walkFiles(join(cwd, "ir")).length).toBeGreaterThan(0);
  });

  it("is found in a folder named as the config, relative to the current directory", async () => {
    const root = join(dir, "named-folder");
    writeConfig(join(root, "ext", "aceconfig.yaml"), [
      "schema-version: 1",
      `tsp-location: ${yamlPath(PETS_TSP)}`,
      ...NO_GENERATOR,
    ]);

    const { code, err } = await captureRun(["compile", "ext", "--capture-ir"], { cwd: root });
    expect(code, err).toBe(0);
    expect(walkFiles(join(root, "ext", "ir")).length).toBeGreaterThan(0);
  });

  it("compiles tsp-location itself when its one entrypoint has no path", async () => {
    const root = join(dir, "pathless");
    const configPath = writeConfig(join(root, "aceconfig.yaml"), [
      "schema-version: 1",
      `tsp-location: ${yamlPath(PETS_TSP)}`,
      "entrypoints:",
      "  - api-version: 1999-01-01",
      ...NO_GENERATOR,
    ]);

    const { code, out, err } = await captureRun(["compile", configPath, "--capture-ir"]);
    expect(code, err).toBe(0);
    expect(walkFiles(join(root, "ir")).length).toBeGreaterThan(0);
    // The entry's API version still reaches TCGC, which warns: pets.tsp declares no such version.
    expect(out).toContain("api-version-undefined");
  });

  it("leaves a folder without main.tsp to the emitter, which reports it", async () => {
    const root = join(dir, "pathless-client-only");
    mkdirSync(join(root, "spec"), { recursive: true });
    copyFileSync(PETS_TSP, join(root, "spec", "client.tsp"));
    const configPath = writeConfig(join(root, "aceconfig.yaml"), [
      "schema-version: 1",
      "tsp-location: ./spec",
      "entrypoints:",
      "  - api-version: 2025-01-01",
      ...NO_GENERATOR,
    ]);

    const { code, err } = await captureRun(["compile", configPath]);
    expect(code).toBe(1);
    expect(err).toContain("@azure-client-engine/typespec-emitter/invalid-tsp-source");
    expect(err).toContain("is a folder without a main file TypeSpec can load");
  });

  it("lets flags override its run inputs", async () => {
    const root = join(dir, "flag-override");
    const configPath = writeConfig(join(root, "aceconfig.yaml"), [
      "schema-version: 1",
      "tsp-location: ./no-such-spec",
      "output-dir: ./file-out",
      ...NO_GENERATOR,
    ]);
    const outDir = join(root, "flag-out");

    const { code, err } = await captureRun([
      "compile",
      configPath,
      "--tsp-location",
      PETS_TSP,
      "--out-dir",
      outDir,
      "--capture-ir",
    ]);
    expect(code, err).toBe(0);
    expect(existsSync(join(outDir, "ir"))).toBe(true);
    expect(existsSync(join(root, "file-out"))).toBe(false);
  });

  it("warns about a key it does not know inside an entrypoint", async () => {
    const root = join(dir, "entrypoint-typo");
    const configPath = writeConfig(join(root, "aceconfig.yaml"), [
      "schema-version: 1",
      `tsp-location: ${yamlPath(PETS_TSP)}`,
      "entrypoints:",
      "  - path: pets.tsp",
      "    apiVersion: 2025-01-01",
      ...NO_GENERATOR,
    ]);

    const { code, out, err } = await captureRun(["compile", configPath]);
    expect(code, err).toBe(0);
    expect(out).toContain("@azure-client-engine/cli/unknown-setting");
    expect(out).toContain("'entrypoints[0].apiVersion' is not a known setting and is ignored.");
  });
});

describe.runIf(generatorHostBuilt)("ace compile: happy path", () => {
  it("compiles pets.tsp and exits 0", async () => {
    const { code, err } = await captureRun([
      "compile",
      join(dir, "good.yaml"),
      "--tsp-location",
      PETS_TSP,
      "--out-dir",
      join(dir, "hp-plain"),
    ]);
    expect(err).not.toMatch(/^error:/m);
    expect(code).toBe(0);
  });

  it("compiles pets.tsp with a valid config file and exits 0", async () => {
    const { code } = await captureRun([
      "compile",
      join(dir, "good.yaml"),
      "--tsp-location",
      PETS_TSP,
      "--out-dir",
      join(dir, "hp-config"),
    ]);
    expect(code).toBe(0);
  });

  it("compiles pets.tsp with --api-version and exits 0", async () => {
    const { code, err } = await captureRun([
      "compile",
      join(dir, "good.yaml"),
      "--tsp-location",
      PETS_TSP,
      "--api-version",
      "2025-01-01",
      "--out-dir",
      join(dir, "hp-apiver"),
    ]);
    expect(err).not.toMatch(/^error:/m);
    expect(code).toBe(0);
  });
});

describe.runIf(generatorHostBuilt)("ace compile: --out-dir", () => {
  it("removes the staged source and generates with the default (csharp) back end", async () => {
    const outDir = join(dir, "gen-default");
    const { code, err } = await captureRun([
      "compile",
      join(dir, "good.yaml"),
      "--tsp-location",
      PETS_TSP,
      "--out-dir",
      outDir,
    ]);
    expect(err).not.toMatch(/^error:/m);
    expect(code).toBe(0);
    // The transient staged copy is deleted by default...
    expect(existsSync(join(outDir, "source"))).toBe(false);
    // ...and with no --generator the compiler defaults to csharp, so C# output
    // (including a project file) lands in <out-dir> — generation is the product.
    const files = walkFiles(outDir);
    expect(files.some((f) => f.endsWith(".csproj"))).toBe(true);
  });

  it("keeps <out-dir>/source with --capture-source", async () => {
    const outDir = join(dir, "keep-source");
    const { code } = await captureRun([
      "compile",
      join(dir, "good.yaml"),
      "--tsp-location",
      PETS_TSP,
      "--out-dir",
      outDir,
      "--capture-source",
    ]);
    expect(code).toBe(0);
    expect(existsSync(join(outDir, "source", "pets.tsp"))).toBe(true);
  });
});

describe("createFsSink", () => {
  it("writes generated files and creates nested parent directories", async () => {
    const outDir = join(dir, "sink");
    const sink = createFsSink(outDir);
    await sink({ kind: "generated-file", path: "models/Pet.cs", contents: "// pet" });
    await sink({ kind: "generated-file", path: "Client.cs", contents: "// client" });
    expect(readFileSync(join(outDir, "models", "Pet.cs"), "utf8")).toBe("// pet");
    expect(readFileSync(join(outDir, "Client.cs"), "utf8")).toBe("// client");
  });

  it("removes a generator-owned scope, refusing to escape the output dir", async () => {
    const outDir = join(dir, "sink-remove");
    const sink = createFsSink(outDir);
    await sink({ kind: "generated-file", path: "Models/Stale.cs", contents: "// stale" });
    await sink({ kind: "generated-file", path: "Keep.cs", contents: "// keep" });
    expect(existsSync(join(outDir, "Models", "Stale.cs"))).toBe(true);

    // Wiping the Models scope removes it but leaves siblings alone.
    await sink({ kind: "remove", path: "Models" });
    expect(existsSync(join(outDir, "Models"))).toBe(false);
    expect(existsSync(join(outDir, "Keep.cs"))).toBe(true);

    // A scope at/outside the output root is refused (out-dir untouched). Suppress
    // the expected warnings so they don't pollute the reporter.
    const errSpy = vi.spyOn(process.stderr, "write").mockImplementation(() => true);
    try {
      await sink({ kind: "remove", path: ".." });
      await sink({ kind: "remove", path: "" });
    } finally {
      errSpy.mockRestore();
    }
    expect(existsSync(outDir)).toBe(true);
    expect(existsSync(join(outDir, "Keep.cs"))).toBe(true);
  });
});

describe.runIf(generatorHostBuilt)("ace compile: --capture-ir", () => {
  it("preserves multipart definitions through the real compiler and C# host", async () => {
    const outDir = join(dir, "multipart-capture");
    const { code, err } = await captureRun([
      "compile",
      join(dir, "good.yaml"),
      "--tsp-location",
      resolve(dirname(fileURLToPath(import.meta.url)), "..", "..", "typespec-emitter", "test", "fixtures", "multipart-service.tsp"),
      "--out-dir",
      outDir,
      "--capture-ir",
    ]);
    expect(code, err).toBe(0);
    const captures = walkFiles(join(outDir, "ir")).filter((file) => file.endsWith(".json"));
    expect(captures.length).toBeGreaterThan(0);
    for (const file of captures) {
      const ir = parseSnapshot(file);
      expect(ir.schemaVersion).toBe(IR_SCHEMA_VERSION);
      const upload = ir.operations.find((operation) => operation.name === "upload");
      const document = upload?.requestBody?.multipart?.parts.find((part) => part.name === "documents");
      expect(document).toMatchObject({
        multi: true, optional: true, filename: { name: "Filename" },
        body: { kind: "file", isText: false, contents: { type: { kind: "primitive", name: "bytes" } } },
      });
      const tuple = ir.operations.find((operation) => operation.name === "tuple");
      expect(tuple?.requestBody).not.toHaveProperty("type");
      expect(tuple?.requestBody?.multipart?.parts.map((part) => part.name)).toEqual([undefined, undefined, "text"]);
      const response = ir.operations.find((operation) => operation.name === "download")?.responses[0];
      expect(response?.multipart).toEqual(upload?.requestBody?.multipart);
      expect(response?.headers?.map((header) => header.wireName)).toEqual(["x-response-token"]);
    }
  });

  it("writes each pipeline IR to <out-dir>/ir when set", async () => {
    const outDir = join(dir, "capture");
    const { code } = await captureRun([
      "compile",
      join(dir, "good.yaml"),
      "--tsp-location",
      PETS_TSP,
      "--out-dir",
      outDir,
      "--capture-ir",
    ]);
    expect(code).toBe(0);

    // Scan the ir/ folder for snapshot json (the <index>-<step> filename is an
    // incidental decision — don't hardcode it).
    const irFiles = walkFiles(join(outDir, "ir")).filter((f) => f.endsWith(".json"));
    expect(irFiles.length).toBeGreaterThan(0);
    for (const file of irFiles) {
      const ir = parseSnapshot(file);
      expect(ir.schemaVersion).toBe(IR_SCHEMA_VERSION);
      expect(ir.models.some((m) => m.name === "Pet")).toBe(true);
      expect(ir.operations.some((o) => o.name === "list")).toBe(true);
      expect(ir.servers).toHaveLength(1);
      const server = ir.servers[0]!;
      expect(idEquals(ir.sources[0]!.server, server.id)).toBe(true);
      for (const operation of ir.operations) {
        expect(operation.id.namespace).toEqual(["PetStore"]);
        expect(operation.id.interface).toBe("Pets");
        expect(idEquals(operation.server, server.id)).toBe(true);
      }
    }
  });

  it("passes the config's document facts to seed-ir, which writes them to the target", async () => {
    const outDir = join(dir, "capture-facts");
    const configPath = writeConfig(join(dir, "facts.yaml"), [
      "schema-version: 1",
      "root-namespace: Contoso.Pets",
      "description: Pets for AzClips",
    ]);

    const { code, out, err } = await captureRun([
      "compile",
      configPath,
      "--tsp-location",
      PETS_TSP,
      "--out-dir",
      outDir,
      "--capture-ir",
    ]);
    expect(code, err).toBe(0);
    // Nothing else the CLI passes on reaches seed-ir as an unknown fact (a warning, so stdout).
    expect(out + err).not.toMatch(/unknown-fact/);

    const captures = walkFiles(join(outDir, "ir")).filter((f) => f.endsWith(".json")).sort();
    const target = parseSnapshot(captures.at(-1)!).target;
    expect(target?.rootNamespace).toEqual(["Contoso", "Pets"]);
    expect(target?.projectName).toBe("Contoso.Pets");
    expect(target?.description).toBe("Pets for AzClips");
  });

  it("does not create the ir/ directory when --capture-ir is absent", async () => {
    const outDir = join(dir, "no-capture");
    const { code } = await captureRun([
      "compile",
      join(dir, "good.yaml"),
      "--tsp-location",
      PETS_TSP,
      "--out-dir",
      outDir,
    ]);
    expect(code).toBe(0);
    expect(existsSync(join(outDir, "ir"))).toBe(false);
  });

  it("removes a stale ir/ directory when --capture-ir is absent", async () => {
    const outDir = join(dir, "stale-ir");
    // First run WITH --capture-ir writes <out-dir>/ir.
    await captureRun([
      "compile",
      join(dir, "good.yaml"),
      "--tsp-location",
      PETS_TSP,
      "--out-dir",
      outDir,
      "--capture-ir",
    ]);
    expect(walkFiles(join(outDir, "ir")).some((f) => f.endsWith(".json"))).toBe(true);

    // A second run to the SAME out-dir WITHOUT --capture-ir clears the stale ir/.
    const { code } = await captureRun([
      "compile",
      join(dir, "good.yaml"),
      "--tsp-location",
      PETS_TSP,
      "--out-dir",
      outDir,
    ]);
    expect(code).toBe(0);
    expect(existsSync(join(outDir, "ir"))).toBe(false);
  });
});

describe("ace compile: --entrypoint", () => {
  it("compiles an entrypoint whose imports reach outside its own directory", async () => {
    // The entry imports a sibling directory, which survives staging only because
    // --tsp-location copies their common root.
    const root = join(dir, "ep-tree");
    mkdirSync(join(root, "service"), { recursive: true });
    mkdirSync(join(root, "shared"), { recursive: true });
    copyFileSync(PETS_TSP, join(root, "shared", "pets.tsp"));
    writeFileSync(join(root, "service", "main.tsp"), 'import "../shared/pets.tsp";\n', "utf8");
    // Emit and transforms only, so this runs without the .NET generator host.
    const configPath = writeConfig(join(dir, "no-generator.yaml"), [
      "schema-version: 1",
      ...NO_GENERATOR,
    ]);

    const outDir = join(dir, "ep-out");
    const { code, err } = await captureRun([
      "compile",
      configPath,
      "--tsp-location",
      root,
      "--entrypoint",
      join("service", "main.tsp"),
      "--out-dir",
      outDir,
      "--capture-ir",
    ]);
    expect(code, err).toBe(0);

    const captures = walkFiles(join(outDir, "ir")).filter((f) => f.endsWith(".json"));
    expect(captures.length).toBeGreaterThan(0);
    for (const file of captures) {
      expect(parseSnapshot(file).models.some((m) => m.name === "Pet")).toBe(true);
    }
  });

  it("rejects an --entrypoint outside --tsp-location", async () => {
    const { code, err } = await captureRun([
      "compile",
      join(dir, "good.yaml"),
      "--tsp-location",
      PETS_TSP,
      "--entrypoint",
      join(dir, "good.yaml"),
      "--out-dir",
      join(dir, "ep-outside"),
    ]);
    expect(code).toBe(1);
    expect(err).toContain("@azure-client-engine/cli/invalid-entrypoint");
    expect(err).toContain("is not under the tsp-location folder");
  });
});

describe("ace compile: specs repo", () => {
  /** A fake specs repo whose service imports a sibling folder, as Contoso.WidgetManager does. */
  function writeSpecsRepo(root: string): string {
    for (const marker of ["specification", ".github", ".azure-pipelines"]) {
      mkdirSync(join(root, marker), { recursive: true });
    }
    const pets = join(root, "specification", "pets");
    mkdirSync(join(pets, "Pets.Shared"), { recursive: true });
    copyFileSync(PETS_TSP, join(pets, "Pets.Shared", "pets.tsp"));
    mkdirSync(join(pets, "Pets.Service"), { recursive: true });
    writeFileSync(join(pets, "Pets.Service", "main.tsp"), 'import "../Pets.Shared/pets.tsp";\n', "utf8");
    return join(pets, "Pets.Service");
  }

  it("refuses a tsp-location outside a specs repo unless ACE_ALLOW_STANDALONE_SPEC=1", async () => {
    const outDir = join(dir, "standalone-refused");
    delete process.env[STANDALONE_SPEC_VARIABLE];
    try {
      const { code, err } = await captureRun(["compile", join(dir, "good.yaml"), "--tsp-location", PETS_TSP, "--out-dir", outDir]);
      expect(code).toBe(1);
      expect(err).toContain("@azure-client-engine/cli/not-in-specs-repo");
      expect(err).toContain("ACE_ALLOW_STANDALONE_SPEC=1");
      expect(existsSync(join(outDir, "source"))).toBe(false);
    } finally {
      process.env[STANDALONE_SPEC_VARIABLE] = "1";
    }
  });

  it("copies the additional directories to their places in the repo, so a sibling import resolves", async () => {
    const service = writeSpecsRepo(join(dir, "specs-repo"));
    const outDir = join(dir, "specs-ext");
    const configPath = writeConfig(join(outDir, "aceconfig.yaml"), [
      "schema-version: 1",
      `tsp-location: ${yamlPath(service)}`,
      "additional-directories:",
      "  - ../Pets.Shared",
      ...NO_GENERATOR,
    ]);

    const { code, out, err } = await captureRun([
      "compile",
      configPath,
      "--capture-ir",
      "--capture-source",
    ]);
    expect(code, err).toBe(0);
    // The CLI takes the key itself: neither the compiler nor seed-ir sees it.
    expect(out + err).not.toMatch(/unknown-(fact|setting|stage)/);

    const staged = join(outDir, "source", "specification", "pets");
    expect(existsSync(join(staged, "Pets.Service", "main.tsp"))).toBe(true);
    expect(existsSync(join(staged, "Pets.Shared", "pets.tsp"))).toBe(true);
    const captures = walkFiles(join(outDir, "ir")).filter((f) => f.endsWith(".json"));
    expect(captures.length).toBeGreaterThan(0);
    for (const file of captures) {
      expect(parseSnapshot(file).models.some((m) => m.name === "Pet")).toBe(true);
    }
  });

  it("reports an additional directory that does not exist, staging nothing", async () => {
    const service = writeSpecsRepo(join(dir, "specs-repo-missing"));
    const outDir = join(dir, "specs-missing-ext");
    const configPath = writeConfig(join(outDir, "aceconfig.yaml"), [
      "schema-version: 1",
      `tsp-location: ${yamlPath(service)}`,
      "additional-directories:",
      "  - ../Pets.Missing",
      ...NO_GENERATOR,
    ]);

    const { code, err } = await captureRun(["compile", configPath]);
    expect(code).toBe(1);
    expect(err).toContain("@azure-client-engine/cli/invalid-additional-directory");
    expect(err).toContain("'../Pets.Missing' does not exist");
    expect(existsSync(join(outDir, "source"))).toBe(false);
  });
});

describe.skipIf(!gitAvailable)("ace compile: GitHub sources", () => {
  const PETS = "specification/pets/Pets";
  let github: GitHubFixture;
  let commit: string;
  const petsUrl = (ref: string): string => `https://github.com/Contoso/pets/tree/${ref}/${PETS}`;

  beforeAll(() => {
    github = createGitHubFixture();
    commit = github.publish("Contoso", "pets", { [`${PETS}/main.tsp`]: readFileSync(PETS_TSP, "utf8") });
  });

  afterAll(() => github.dispose());

  it("compiles a spec fetched from GitHub, printing what it fetched", async () => {
    const outDir = join(dir, "remote-ext");
    const configPath = writeConfig(join(outDir, "aceconfig.yaml"), [
      "schema-version: 1",
      `tsp-location: ${petsUrl(commit)}`,
      ...NO_GENERATOR,
    ]);

    // A fetched repo is its own root: no specs checkout, and no escape hatch, is needed.
    delete process.env[STANDALONE_SPEC_VARIABLE];
    try {
      const { code, out, err } = await captureRun(["compile", configPath, "--capture-ir", "--capture-source"]);
      expect(code, err).toBe(0);
      expect(out).toContain(`Fetched Contoso/pets@${commit}: ${PETS}\n`);
      expect(out + err).not.toContain("unpinned-ref");
    } finally {
      process.env[STANDALONE_SPEC_VARIABLE] = "1";
    }

    expect(existsSync(join(outDir, "source", ...PETS.split("/"), "main.tsp"))).toBe(true);
    const captures = walkFiles(join(outDir, "ir")).filter((f) => f.endsWith(".json"));
    expect(captures.length).toBeGreaterThan(0);
    for (const file of captures) {
      expect(parseSnapshot(file).models.some((m) => m.name === "Pet")).toBe(true);
    }
  });

  it("takes a GitHub URL in --tsp-location, warning when its ref is not a commit", async () => {
    const outDir = join(dir, "remote-flag");
    const configPath = writeConfig(join(outDir, "aceconfig.yaml"), ["schema-version: 1", ...NO_GENERATOR]);

    const { code, out, err } = await captureRun(["compile", configPath, "--tsp-location", petsUrl("main")]);
    expect(code, err).toBe(0);
    expect(out).toContain(`warning: @azure-client-engine/cli/unpinned-ref: '${petsUrl("main")}' names 'main'`);
    expect(out).toContain(`pin it with '${petsUrl(commit)}'`);
    expect(out).toContain(`Fetched Contoso/pets@${commit}: ${PETS}\n`);
    // The staged copy is transient, as for a local spec.
    expect(existsSync(join(outDir, "source"))).toBe(false);
  });

  it("fails with exit code 1 when the fetch fails, quoting git", async () => {
    const outDir = join(dir, "remote-missing-ref");
    const configPath = writeConfig(join(outDir, "aceconfig.yaml"), [
      "schema-version: 1",
      `tsp-location: ${petsUrl("no-such-branch")}`,
      ...NO_GENERATOR,
    ]);

    const { code, out, err } = await captureRun(["compile", configPath]);
    expect(code).toBe(1);
    expect(err).toContain("@azure-client-engine/cli/remote-fetch-failed: Cannot fetch 'no-such-branch' of Contoso/pets");
    expect(err).toContain("couldn't find remote ref no-such-branch");
    expect(out).not.toContain("Fetched");
    expect(existsSync(join(outDir, "source"))).toBe(false);
  });
});

describe("ace compile: stage toggles", () => {
  /**
   * Orchestration is compiler-owned: the catalog places `flatten-model` between
   * emit and the generator and runs it unless the config disables it.
   */
  it("runs the catalog's default stages, flattening the IR the generator consumes", async () => {
    const outDir = join(dir, "stages-default");
    const { code, err } = await captureRun([
      "compile",
      join(dir, "good.yaml"),
      "--tsp-location",
      PETS_TSP,
      "--out-dir",
      outDir,
      "--capture-ir",
    ]);
    // Regression guard: an unfulfilled stage fails with `unimplemented-stage`,
    // and nothing downstream ever sees flattening.
    expect(err).not.toMatch(/unimplemented-stage/);
    expect(code).toBe(0);

    const captures = walkFiles(join(outDir, "ir")).filter((f) => f.endsWith(".json"));
    expect(captures.length).toBeGreaterThan(1);
    // The last snapshot is the command projection — the document the generator sees.
    const ir = parseSnapshot(captures.sort().at(-1)!);
    const create = ir.operations.find((o) => o.name === "create");
    expect(create?.requestBody?.rendering?.parameters?.length).toBeGreaterThan(0);
  });

  it("skips a stage the config turns off", async () => {
    const outDir = join(dir, "stages-off");
    const configPath = writeConfig(join(dir, "no-flatten.yaml"), [
      "schema-version: 1",
      "stages:",
      "  flatten-model:",
      "    disabled: true",
    ]);

    const { code } = await captureRun([
      "compile",
      configPath,
      "--tsp-location",
      PETS_TSP,
      "--out-dir",
      outDir,
      "--capture-ir",
    ]);
    expect(code).toBe(0);

    // Emit, seed-ir, tweak-ir, and the command projection still snapshot; only
    // flattening is gone.
    const captures = walkFiles(join(outDir, "ir")).filter((f) => f.endsWith(".json")).sort();
    expect(captures).toHaveLength(4);
    for (const capture of captures) {
      const ir = parseSnapshot(capture);
      expect(ir.operations.every((o) => o.requestBody?.rendering?.parameters === undefined)).toBe(
        true,
      );
    }
  });

  it("rejects a config that names a stage the compiler does not declare", async () => {
    const configPath = writeConfig(join(dir, "bogus-stage.yaml"), [
      "schema-version: 1",
      "stages:",
      "  no-such-stage: {}",
    ]);

    const { code, err } = await captureRun([
      "compile",
      configPath,
      "--tsp-location",
      PETS_TSP,
      "--out-dir",
      join(dir, "stages-bogus"),
    ]);
    expect(code).toBe(1);
    expect(err).toMatch(/unknown-stage/);
  });
});

describe("ace compile: csharp generation", () => {
  it.runIf(generatorHostBuilt)(
    "emits flattened body members when the flatten stage runs",
    async () => {
      const outDir = join(dir, "gen-flattened");
      const { code, err } = await captureRun([
        "compile",
        join(dir, "good.yaml"),
        "--tsp-location",
        PETS_TSP,
        "--out-dir",
        outDir,
      ]);
      expect(err).not.toMatch(/^error:/m);
      expect(code).toBe(0);

      // The end-to-end payoff: the stage's projection reaches the emitted C#.
      const processors = walkFiles(outDir)
        .filter((f) => f.endsWith(".cs") && f.includes("Processors"))
        .map((f) => readFileSync(f, "utf8"));
      expect(processors.some((source) => /get => Body\?\./.test(source))).toBe(true);
    },
  );

  it.runIf(generatorHostBuilt)(
    "generates C# files under out-dir, since every stage runs unless disabled",
    async () => {
      const outDir = join(dir, "gen-csharp");
      const { code, err } = await captureRun([
        "compile",
        join(dir, "good.yaml"),
        "--tsp-location",
        PETS_TSP,
        "--out-dir",
        outDir,
      ]);
      expect(err).not.toMatch(/^error:/m);
      expect(code).toBe(0);
      // Scan the output: generation ran end-to-end and produced files, including a
      // C# project. File naming is the generator's concern (pinned in its own
      // tests), so this wiring test asserts no specific names.
      const files = walkFiles(outDir);
      expect(files.length).toBeGreaterThan(0);
      expect(files.some((f) => f.endsWith(".csproj"))).toBe(true);
    },
  );

  it.runIf(generatorHostBuilt)(
    "wipes stale generated files on regeneration (clean codegen)",
    async () => {
      const outDir = join(dir, "regen-clean");
      await captureRun([
        "compile",
        join(dir, "good.yaml"),
        "--tsp-location",
        PETS_TSP,
        "--out-dir",
        outDir,
      ]);

      // Plant a stale file inside a generator-owned scope (Models/).
      const stale = join(outDir, "Models", "GhostModel.cs");
      writeFileSync(stale, "// stale", "utf8");
      expect(existsSync(stale)).toBe(true);

      // Regenerate: the model generator wipes Models/ first, so the ghost is gone
      // while fresh output lands.
      const { code } = await captureRun([
        "compile",
        join(dir, "good.yaml"),
        "--tsp-location",
        PETS_TSP,
        "--out-dir",
        outDir,
      ]);
      expect(code).toBe(0);
      expect(existsSync(stale)).toBe(false);
      expect(walkFiles(outDir).some((f) => f.endsWith(".cs"))).toBe(true);
    },
  );
});
