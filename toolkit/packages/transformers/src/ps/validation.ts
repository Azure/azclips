import {
  commandActionKey,
  type IRCommand,
  type IRCommandParameter,
} from "@azure-client-engine/ir";
import type { TransformContext } from "../transform.js";

export function isVisiblePsParameter(parameter: IRCommandParameter): boolean {
  return parameter.access !== "internal" && parameter.dialect?.ps?.hidden !== true;
}

/** Reusable after derivation or directives; generic IR parsing stays client-neutral. */
export function validatePsDialect(
  ir: { commands: readonly IRCommand[] },
  report: TransformContext["reportDiagnostic"],
): void {
  const error = (code: string, message: string): void =>
    report({ severity: "error", code: `@azure-client-engine/transformers/ps/${code}`, message });
  const families = new Map<string, IRCommand[]>();

  for (const command of ir.commands) {
    if (command.dialect?.ps !== undefined) {
      const key = commandActionKey(command.id);
      const family = families.get(key);
      if (family === undefined) families.set(key, [command]);
      else family.push(command);
    }

    const names = new Map<string, IRCommandParameter>();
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

      if (!isVisiblePsParameter(parameter)) continue;
      for (const name of [ps?.name ?? parameter.name, ...(ps?.aliases ?? [])]) {
        const key = name.toLowerCase();
        const previous = names.get(key);
        if (previous !== undefined && previous !== parameter) {
          error("duplicate-parameter-name", `${location} uses PowerShell name or alias '${name}', already used by '${previous.name}'.`);
        }
        names.set(key, parameter);
      }
    }
  }

  for (const family of families.values()) {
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
