/**
 * Orchestration tests.
 *
 * Prove that `compile()` walks the compiler-owned stage sequence with the
 * compiler's own stage implementations: the emit stage produces the run's one IR,
 * the transforms hand it along in catalog order, and every stage is resolved by id
 * rather than supplied by the host.
 *
 * The orchestrator is TypeSpec-free, so emit is a stub producer backed by the
 * committed `pets.ir.json` fixture — the real compile+emit path is covered in
 * @azure-client-engine/cli's tests. The `csharp` stage runs out of process, so
 * these runs turn it off; its built-in path is covered in `runtime.test.ts`.
 */

import { readFileSync } from "node:fs";
import { dirname, resolve } from "node:path";
import { fileURLToPath } from "node:url";

import { describe, expect, it } from "vitest";

import {
  CSHARP_STAGE,
  CREATE_COMMAND_STAGE,
  FLATTEN_MODEL_STAGE,
  PS_DERIVE_STAGE,
  SEED_IR_STAGE,
  TWEAK_IR_STAGE,
  TSP_EMIT_STAGE,
  compile,
  type CompileConfig,
  type EmitProducer,
} from "../src/index.js";

import { parseIR, type IR, type TransformedIR } from "@azure-client-engine/ir";

const PETS_IR: IR = parseIR(
  JSON.parse(
    readFileSync(
      resolve(dirname(fileURLToPath(import.meta.url)), "..", "..", "ir", "examples", "pets.ir.json"),
      "utf8",
    ),
  ),
);

// Fresh clone per call so a mutating stage in one test cannot leak into another.
const petsEmit: EmitProducer = {
  name: "stub-pets",
  produce: () => ({ ir: structuredClone(PETS_IR) }),
};

const ENTRYPOINT = "pets.tsp";

const NO_GENERATOR: CompileConfig = { stages: { [CSHARP_STAGE]: { disabled: true } } };

const errorsOf = (result: Awaited<ReturnType<typeof compile>>) =>
  result.diagnostics.filter((d) => d.severity === "error");

describe("orchestration: the emit stage", () => {
  it("fails when the emit stage has no implementation and no runtime", async () => {
    const result = await compile({ entrypoint: ENTRYPOINT });
    expect(result.success).toBe(false);
    expect(result.diagnostics.map((d) => d.code)).toContain(
      "@azure-client-engine/compiler/no-emit-producer",
    );
  });

  it("uses the injected producer and never touches the entrypoint", async () => {
    const result = await compile(
      { entrypoint: "does-not-exist.tsp", config: NO_GENERATOR },
      { emit: petsEmit },
    );
    expect(result.success).toBe(true);
    expect(errorsOf(result)).toEqual([]);
    expect(result.ir?.models.some((m) => m.name === "Pet")).toBe(true);
  });

  it("reports a stage-failed diagnostic when the producer throws", async () => {
    const result = await compile(
      { entrypoint: "x.tsp" },
      { emit: { name: "boom", produce: () => { throw new Error("kaboom"); } } },
    );
    expect(result.success).toBe(false);
    expect(result.diagnostics.map((d) => d.code)).toContain(
      "@azure-client-engine/compiler/emit-stage-failed",
    );
  });
});

describe("orchestration: the stage sequence", () => {
  it("runs the catalog's transforms in order, snapshotting each IR-producing stage", async () => {
    const result = await compile(
      { entrypoint: ENTRYPOINT, config: NO_GENERATOR },
      { emit: petsEmit, captureIR: true },
    );

    expect(result.success).toBe(true);
    expect(result.snapshots?.map((s) => [s.index, s.step])).toEqual([
      [0, TSP_EMIT_STAGE],
      [1, SEED_IR_STAGE],
      [2, TWEAK_IR_STAGE],
      [3, FLATTEN_MODEL_STAGE],
      [4, CREATE_COMMAND_STAGE],
      [5, PS_DERIVE_STAGE],
    ]);
    // A run with no generate stage still succeeds; it is only warned about.
    expect(result.diagnostics.map((d) => d.code)).toContain(
      "@azure-client-engine/compiler/no-generator",
    );
  });

  it("skips a stage the config turns off, and the sequence closes up", async () => {
    const result = await compile(
      {
        entrypoint: ENTRYPOINT,
        config: {
          stages: { [FLATTEN_MODEL_STAGE]: { disabled: true }, [CSHARP_STAGE]: { disabled: true } },
        },
      },
      { emit: petsEmit, captureIR: true },
    );

    expect(result.success).toBe(true);
    expect(result.snapshots?.map((s) => s.step)).toEqual([
      TSP_EMIT_STAGE,
      SEED_IR_STAGE,
      TWEAK_IR_STAGE,
      CREATE_COMMAND_STAGE,
      PS_DERIVE_STAGE,
    ]);
    expect(
      result.ir?.operations.every((o) => o.requestBody?.rendering?.parameters === undefined),
    ).toBe(true);
  });

  it("stops at a transform that reports an error, as it does after a failed emit", async () => {
    // An invalid fact fails seed-ir: it reports the error and writes no target, and no
    // later stage runs on the document it leaves behind.
    const result = await compile(
      { entrypoint: ENTRYPOINT, config: { ...NO_GENERATOR, "service-name": 1 } },
      { emit: petsEmit, captureIR: true },
    );

    expect(result.success).toBe(false);
    expect(errorsOf(result).map((d) => d.code)).toEqual([
      "@azure-client-engine/transformers/seed-ir/invalid-fact",
    ]);
    expect(result.snapshots?.map((s) => s.step)).toEqual([TSP_EMIT_STAGE]);
    expect(result.ir?.target).toBeUndefined();
    expect((result.ir as TransformedIR | undefined)?.commands).toBeUndefined();
  });

  it("requires commands only when PowerShell derivation is opted in", async () => {
    for (const enabled of [false, true, null]) {
      const result = await compile({
        entrypoint: ENTRYPOINT,
        config: {
          stages: {
            [CSHARP_STAGE]: { disabled: true },
            [CREATE_COMMAND_STAGE]: { disabled: true },
            [PS_DERIVE_STAGE]: { options: { enabled } },
          },
        },
      }, { emit: petsEmit });

      expect(result.success).toBe(!enabled);
      expect(errorsOf(result).map((d) => d.code)).toEqual(enabled
        ? ["@azure-client-engine/transformers/ps.derive/missing-commands"]
        : []);
    }
  });

  it("returns the IR in its final state, including a stage's replacement document", async () => {
    // create-command returns a new object rather than mutating, so its commands
    // reaching the result proves the orchestrator carries on with what a stage returns.
    const result = await compile(
      { entrypoint: ENTRYPOINT, config: NO_GENERATOR },
      { emit: petsEmit },
    );

    expect(result.success).toBe(true);
    expect((result.ir as TransformedIR | undefined)?.commands.length).toBeGreaterThan(0);
  });

  it("copies each snapshot, so in-place mutation cannot rewrite an earlier one", async () => {
    // flatten-model writes its hints into the run's one IR in place, so the retaining
    // collector sink owns the copy — without it every snapshot would show the final state.
    const result = await compile(
      { entrypoint: ENTRYPOINT, config: NO_GENERATOR },
      { emit: petsEmit, captureIR: true },
    );

    const createBody = (step: string) =>
      result.snapshots!.find((s) => s.step === step)!.ir.operations.find(
        (o) => o.name === "create",
      )!.requestBody!;

    expect(createBody(TSP_EMIT_STAGE).rendering?.parameters).toBeUndefined();
    expect(createBody(FLATTEN_MODEL_STAGE).rendering?.parameters?.length).toBeGreaterThan(0);
  });
});

describe("orchestration: stage resolution", () => {
  it("hands seed-ir every config key that is not a compiler setting", async () => {
    const result = await compile(
      {
        entrypoint: ENTRYPOINT,
        config: {
          stages: {
            [CSHARP_STAGE]: { disabled: true },
            [FLATTEN_MODEL_STAGE]: { options: { inliningThreshold: 10 } },
          },
          "root-namespace": "Contoso.Pets",
          description: "Pets for AzClips",
        },
      },
      { emit: petsEmit },
    );

    expect(result.success).toBe(true);
    expect((result.ir as TransformedIR | undefined)?.target).toEqual({
      rootNamespace: ["Contoso", "Pets"],
      projectName: "Contoso.Pets",
      description: "Pets for AzClips",
    });
    // The compiler's own setting never reaches seed-ir, so nothing is reported as unknown.
    expect(result.diagnostics.map((d) => d.code)).not.toContain(
      "@azure-client-engine/transformers/seed-ir/unknown-fact",
    );
  });

  it("hands each stage its section's options, and ignores those of a disabled stage", async () => {
    const result = await compile(
      {
        entrypoint: ENTRYPOINT,
        config: {
          stages: {
            [CSHARP_STAGE]: { disabled: true },
            [FLATTEN_MODEL_STAGE]: { options: { noInlined: ["Pet"] } },
            [TWEAK_IR_STAGE]: { disabled: true, options: { anything: true } },
          },
        },
      },
      { emit: petsEmit },
    );

    expect(result.success).toBe(true);
    const unknownOptions = result.diagnostics
      .map((d) => d.code)
      .filter((code) => code.endsWith("/unknown-option"));
    // flatten-model ran and saw its own config; tweak-ir never ran, so its options went unread.
    expect(unknownOptions).toEqual(["@azure-client-engine/transformers/flatten-model/unknown-option"]);
  });

  it("rejects a malformed stages setting before any stage runs", async () => {
    const result = await compile(
      { entrypoint: ENTRYPOINT, config: { stages: { [FLATTEN_MODEL_STAGE]: { disabled: "yes" } } } },
      { emit: petsEmit, captureIR: true },
    );

    expect(result.success).toBe(false);
    expect(errorsOf(result).map((d) => d.code)).toEqual([
      "@azure-client-engine/compiler/invalid-setting",
    ]);
    expect(result.snapshots).toEqual([]);
  });

  it("leaves a top-level key nobody takes to seed-ir, which warns about it", async () => {
    const result = await compile(
      { entrypoint: ENTRYPOINT, config: { ...NO_GENERATOR, "root-namspace": "Contoso.Pets" } },
      { emit: petsEmit },
    );

    expect(result.success).toBe(true);
    expect(result.diagnostics.map((d) => d.code)).toContain(
      "@azure-client-engine/transformers/seed-ir/unknown-fact",
    );
  });

  it("fails when an enabled stage has no implementation", async () => {
    const result = await compile(
      { entrypoint: ENTRYPOINT },
      {
        emit: petsEmit,
        catalog: [
          { id: TSP_EMIT_STAGE, kind: "emit", default: "mandatory" },
          { id: "mystery", kind: "transform", default: "on" },
        ],
      },
    );

    expect(result.success).toBe(false);
    expect(result.diagnostics.map((d) => d.code)).toContain(
      "@azure-client-engine/compiler/unimplemented-stage",
    );
  });
});