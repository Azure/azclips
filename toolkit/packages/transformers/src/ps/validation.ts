import {
  type IRCommand,
  type IRCommandParameter,
} from "@azure-client-engine/ir";
import type { TransformContext } from "../transform.js";
import { isVisiblePsParameter, psCommandFamilies, psParameterName, psParameterNames } from "./surface.js";

/** Reusable after derivation or directives; generic IR parsing stays client-neutral. */
export function validatePsDialect(
  ir: { commands: readonly IRCommand[] },
  report: TransformContext["reportDiagnostic"],
): void {
  const error = (code: string, message: string): void =>
    report({ severity: "error", code: `@azure-client-engine/transformers/ps/${code}`, message });

  for (const command of ir.commands) {
    for (const parameter of command.parameters) {
      const ps = parameter.dialect?.ps;
      const location = `'${command.name}.${parameter.name}'`;
      const duplicate = (code: string, label: string, values: readonly string[]): void => {
        const seen = new Set<string>();
        for (const value of values) {
          if (seen.has(value)) error(code, `${location} declares ${label} '${value}' more than once.`);
          seen.add(value);
        }
      };

      duplicate(
        "duplicate-completer-value",
        "completion value",
        (ps?.completer ?? []).map((value) =>
          JSON.stringify([value.kind, value.kind === "null" ? null : value.value])),
      );
      duplicate("duplicate-validate-set-value", "ValidateSet value", ps?.validateSet ?? []);
      duplicate(
        "duplicate-parameter-set",
        "parameter-set membership",
        (ps?.parameterSets ?? []).flatMap((membership) =>
          membership.set === undefined ? [] : [membership.set.toLowerCase()]),
      );
      if ((ps?.parameterSets ?? []).filter((membership) => membership.set === undefined).length > 1) {
        error("duplicate-parameter-set-fallback", `${location} declares more than one all-set fallback.`);
      }

    }
  }

  for (const family of psCommandFamilies(ir.commands)) {
    const names = new Map<string, { command: IRCommand; parameter: IRCommandParameter; effectiveName: string }>();
    for (const command of family) {
      for (const parameter of command.parameters) {
        if (!isVisiblePsParameter(parameter)) continue;
        const effectiveName = psParameterName(parameter).toLowerCase();
        for (const name of psParameterNames(parameter)) {
          const key = name.toLowerCase();
          const previous = names.get(key);
          if (previous !== undefined && previous.parameter !== parameter &&
            (previous.command === command || previous.effectiveName !== effectiveName)) {
            error("duplicate-parameter-name", `'${command.name}.${parameter.name}' uses PowerShell name or alias '${name}', already used by '${previous.command.name}.${previous.parameter.name}'.`);
          }
          names.set(key, { command, parameter, effectiveName });
        }
      }
    }
    const defaults = family.map((command) => command.dialect?.ps?.defaultParameterSet);
    const defaultSet = defaults.find((value) => value !== undefined);
    if (defaultSet === undefined) continue;
    if (defaults.some((value) => value?.toLowerCase() !== defaultSet.toLowerCase())) {
      error("inconsistent-default-parameter-set", `PowerShell siblings of '${family[0]!.name}' must agree on one default parameter set.`);
      continue;
    }

    const covered = family.some((command) => command.parameters.some((parameter) => {
      if (!isVisiblePsParameter(parameter)) return false;
      const memberships = parameter.dialect?.ps?.parameterSets;
      return memberships === undefined || memberships.some((membership) =>
        membership.set === undefined || membership.set.toLowerCase() === defaultSet.toLowerCase());
    }));
    if (!covered) {
      error("uncovered-default-parameter-set", `PowerShell siblings of '${family[0]!.name}' name default parameter set '${defaultSet}', which no visible parameter covers.`);
    }
  }
}
