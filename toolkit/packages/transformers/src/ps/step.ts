import type { IR, TransformedIR } from "@azure-client-engine/ir";
import type { TransformStep } from "../transform.js";
import { describeValue, warnUnknownKeys } from "../stage-config.js";
import { deriveDialect, type DeriveDialectOptions } from "./derive.js";
import { validatePsDialect } from "./validation.js";

export const PS_DERIVE_STEP_ID = "ps.derive";

export interface PsDeriveOptions extends DeriveDialectOptions {
  /** Derive PowerShell metadata. False when absent or null. */
  enabled?: boolean;
}

const OPTION_KEYS: ReadonlySet<string> = new Set<keyof PsDeriveOptions>([
  "enabled",
  "modulePrefix",
  "subjectPrefix",
]);

export const psDeriveStep: TransformStep = {
  name: PS_DERIVE_STEP_ID,
  run(ir, context) {
    let failed = false;
    const report = (severity: "error" | "warning", code: string, message: string): void => {
      if (severity === "error") failed = true;
      context.reportDiagnostic({
        severity,
        code: `@azure-client-engine/transformers/${PS_DERIVE_STEP_ID}/${code}`,
        message,
      });
    };
    warnUnknownKeys(context.config, OPTION_KEYS, "option", report);

    const enabled = context.config["enabled"];
    if (enabled !== undefined && enabled !== null && typeof enabled !== "boolean") {
      report("error", "invalid-option", `'enabled' must be a boolean, not ${describeValue(enabled)}.`);
    }
    const options: DeriveDialectOptions = {};
    for (const key of ["modulePrefix", "subjectPrefix"] as const) {
      const value = context.config[key];
      if (value === undefined || value === null) continue;
      if (typeof value !== "string" || value.length === 0) {
        report("error", "invalid-option", `'${key}' must be a non-empty string, not ${describeValue(value)}.`);
      } else {
        options[key] = value;
      }
    }

    if (!failed && enabled === true) {
      if (!hasCommands(ir)) {
        report("error", "missing-commands", "PowerShell derivation requires create-command and its resolved target.");
        return ir;
      }
      deriveDialect(ir, options);
      validatePsDialect(ir, context.reportDiagnostic);
    }
    return ir;
  },
};

function hasCommands(ir: IR): ir is TransformedIR {
  return "commands" in ir && Array.isArray(ir.commands) && ir.target !== undefined;
}
