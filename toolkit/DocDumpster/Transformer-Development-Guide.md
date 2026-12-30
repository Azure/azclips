# Transformer Development Guide

How to add an IR → IR transform step to the Azure Client Engine compiler.

## Where things live

| Concern | File |
| --- | --- |
| Step contract (`TransformStep`, `TransformContext`) | `packages/transformers/src/transform.ts` |
| Config-checking helpers | `packages/transformers/src/stage-config.ts` |
| Step implementations | `packages/transformers/src/<id>-step.ts` |
| Package exports | `packages/transformers/src/index.ts` |
| Stage order, defaults, `requires` | `packages/compiler/src/stages.ts` (`STAGE_CATALOG`) |
| Stage id → step map | `packages/compiler/src/transforms.ts` (`TRANSFORMS`) |
| Step tests | `packages/transformers/test/<id>-step.test.ts` |
| Pipeline order tests | `packages/compiler/test/pipeline.test.ts` |

Existing steps to use as references:

- `seed-ir`: reads the document facts and writes `ir.target`. It shows how to validate config values.
- `tweak-ir`: takes no options. It is the only step that renames anything.
- `flatten-model`: takes options, runs ordered sub-passes and adds rendering hints.
- `create-command`: changes the document type from `IR` to `TransformedIR`.
- `ps.derive`: annotates commands with PowerShell metadata when its `enabled` option is true; otherwise it is a no-op, including for emit-only IR.

The steps run in this order (`STAGE_CATALOG`):

```
tsp-emit → seed-ir → tweak-ir → flatten-model → create-command → ps.derive → csharp
```

## The contract

```ts
interface TransformContext {
  readonly reportDiagnostic: (d: { severity: "error" | "warning"; code: string; message: string }) => void;
  readonly config: Readonly<Record<string, unknown>>; // stages.<id>.options, unchecked
  readonly signal?: AbortSignal;
}

interface TransformStep<In extends IR = IR, Out extends IR = In> {
  readonly name: string; // = stage id; labels the snapshot ir/<index>-<stage>.json
  run(ir: In, context: TransformContext): Out | Promise<Out>;
}
```

- A run has only one IR. The normal approach is to change it in place and return it. Returning a new object also works.
- `In`/`Out` declare which kind of document the step works on:
  - Steps that run before `create-command` use `TransformStep` (`IR → IR`).
  - A step that projects operations into commands uses `TransformStep<IR, TransformedIR>`.
  - Steps that run after commands exist use `TransformStep<TransformedIR, TransformedIR>`.
  - An opt-in annotation step such as `ps.derive` may use `TransformStep` so its
    unconfigured no-op also accepts emit-only IR; when enabled it must diagnose
    missing commands before accessing them.
- The compiler does not check these types when it runs the steps. What actually guarantees the input type is the catalog order plus `requires`.

## Step skeleton

```ts
import type { TransformContext, TransformStep } from "./transform.js";
import { describeValue, warnUnknownKeys } from "./stage-config.js";
import { indexIR, type IR, type IRIndex } from "@azure-client-engine/ir";

const STEP_NAME = "my-step";
const DIAGNOSTIC_PREFIX = `@azure-client-engine/transformers/${STEP_NAME}`;

// ─── Options ────────────────────────────────────────────────────────────

export interface MyStepOptions {
  /** Doc: meaning, default, what is invalid. */
  someOption?: number;
}

const OPTION_KEYS: ReadonlySet<string> = new Set<keyof MyStepOptions>(["someOption"]);

interface ResolvedOptions { someOption: number }

function resolveOptions(config: Readonly<Record<string, unknown>>, report: Report): ResolvedOptions | undefined {
  let valid = true;
  const invalid = (key: string, expected: string, value: unknown): void => {
    report("error", "invalid-option", `'${key}' must be ${expected}, not ${describeValue(value)}.`);
    valid = false;
  };
  const present = (v: unknown): boolean => v !== undefined && v !== null;

  let someOption = 10;
  if (present(config.someOption)) {
    if (typeof config.someOption === "number") someOption = config.someOption;
    else invalid("someOption", "a number", config.someOption);
  }
  return valid ? { someOption } : undefined;
}

// ─── Pass plumbing ──────────────────────────────────────────────────────

type Report = (severity: "error" | "warning", code: string, message: string) => void;

interface PassContext {
  readonly ir: IR;
  readonly options: ResolvedOptions;
  readonly report: Report;
  readonly index: IRIndex;
}

export const myStep: TransformStep = {
  name: STEP_NAME,
  run(ir: IR, context: TransformContext): IR {
    const report: Report = (severity, code, message) =>
      context.reportDiagnostic({ severity, code: `${DIAGNOSTIC_PREFIX}/${code}`, message });

    warnUnknownKeys(context.config, OPTION_KEYS, "option", report);
    const options = resolveOptions(context.config, report);
    if (options === undefined) return ir; // error already reported → compiler stops

    const pass: PassContext = { ir, options, report, index: indexIR(ir) };
    for (const subPass of SUB_PASSES) subPass.run(pass);
    return ir;
  },
};

const SUB_PASSES: readonly { name: string; run(pass: PassContext): void }[] = [
  // ordered; later passes may read what earlier ones wrote
];
```

If the step takes no options, skip the options code and call `warnUnknownKeys(context.config, NO_KEYS, "option", report)`.

## Conventions

### Config

- `context.config` arrives exactly as written in the config file. Treat every value as untrusted.
- An unknown key is a warning (`unknown-option`) and the step ignores it. This is how a misspelled key gets noticed. Use `warnUnknownKeys`.
- A missing or `null` value means the option is absent, so the step uses its default.
- An invalid value is an error (`invalid-option`) and is never replaced by the default. Check every option before giving up so the user sees all the errors from one run. If any option is invalid, return without changing the IR.
- Build error messages with `describeValue`, for example: `'x' must be a number, not 'abc'.`
- Export an options interface from `index.ts` (for example `FlattenModelOptions`). Derive `OPTION_KEYS` from `keyof` so the interface and the key set stay in sync.

### Diagnostics

- Codes look like `@azure-client-engine/transformers/<step>/<code>`, where `<code>` is kebab-case (for example `type-name-collision`).
- Report every problem, then return. **Any error-level diagnostic fails the stage**, and the compiler stops the run after the step returns.
- Throw only when something the step depends on is broken, not when the user's config is wrong. For example, `create-command` throws when `ir.target` is missing. The compiler turns a thrown error into a stage error, but lets abort errors through unchanged.
- When the step changes something the user might not expect (for example a rename), report a warning that explains why.

### Changing the IR

- Change the IR in place. Don't make a defensive deep copy: on a large spec it doubles peak memory.
- Build `indexIR(ir)` once per step and share it with all sub-passes.
- Keep temporary working data inside the step; don't add it to the IR.
- Make the output deterministic. When there is a tie, decide it by declaration order.

### Rules for each kind of step (enforced by review, not by code)

1. **Never change `id`.** An `IRId` records where a declaration came from, and references follow ids.
2. **Only `tweak-ir` renames IR declarations.** Later steps copy names (into `ModelHints.flattened` and `IRCommand`), so a rename after them leaves stale copies behind. Steps may name the `IRCommand`s they create however they like.
3. **Prefer adding over changing.** For example, `flatten-model` keeps `IRModel.properties` exactly as on the wire and writes its decisions under `rendering`.
4. **Steps that change existing IR must run before the first generate stage.** Stages after a generate stage may only add new fields, each under a namespace for its backend.
5. `seed-ir` writes only top-level IR nodes.

## Registering a step

1. **Export** the step (and its options type, if any) from `packages/transformers/src/index.ts`:
   ```ts
   export { myStep, type MyStepOptions } from "./my-step.js";
   ```
2. **Add it to the catalog** in `packages/compiler/src/stages.ts`:
   ```ts
   export const MY_STEP_STAGE = "my-step";
   // in STAGE_CATALOG, at the correct position (array position = execution order):
   { id: MY_STEP_STAGE, kind: "transform", default: "on", requires: [/* earlier stage ids */] },
   ```
   - `default`: `"on"` means the config can disable the step. `"mandatory"` means it always runs. There is no default-off setting; behavior that should be opt-in becomes an option of the step.
   - `requires`: list a stage only if this step gives wrong output without it. Each id must be an earlier stage that produces IR, not a generate stage. Disabling a stage that another enabled stage requires is a config error.
   - Add a comment explaining why the step sits at this position.
3. **Map the stage id to the step** in `packages/compiler/src/transforms.ts`:
   ```ts
   [MY_STEP_STAGE, myStep],
   ```

Users then configure the step with:

```yaml
stages:
  my-step:
    disabled: false
    options:
      someOption: 5
```

## Testing

Put the tests in `packages/transformers/test/<id>-step.test.ts` (vitest). Typical setup:

```ts
import { describe, expect, it } from "vitest";
import { IR_SCHEMA_VERSION, parseIR, type IR } from "@azure-client-engine/ir";
import { myStep } from "../src/index.js";

type Diagnostic = { severity: string; code: string; message: string };

function run(ir: IR, config: Record<string, unknown> = {}) {
  const diagnostics: Diagnostic[] = [];
  const out = myStep.run(ir, { reportDiagnostic: (d) => diagnostics.push(d as Diagnostic), config });
  parseIR(out); // output must still be a valid IR (use parseTransformedIR after create-command)
  return { out, diagnostics };
}

const codes = (ds: Diagnostic[]) => ds.map((d) => d.code.split("/").pop()!);
```

- Build the smallest IR the test needs with `parseIR({ schemaVersion: IR_SCHEMA_VERSION, sources, servers, models, enums, operations })`. `tweak-ir-step.test.ts` has good helper functions to copy.
- Check that the output is still valid by passing it to `parseIR` / `parseTransformedIR`.
- Assert on the last part of each diagnostic code (`codes(diagnostics)`), not on the full message text.
- Cover these cases:
  - an unknown option produces `unknown-option`
  - an invalid option produces `invalid-option` and leaves the IR unchanged
  - an IR with nothing to change stays the same and produces no diagnostics
  - each behavior and edge case the step handles
  - `id`s are unchanged
- In `packages/compiler/test/pipeline.test.ts`, update the expected stage order and snapshot list.

Run:

```powershell
cd packages\transformers; npm test
cd ..\compiler; npm test
```
