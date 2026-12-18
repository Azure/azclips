import type { IRCommand, IRCommandParameter } from "@azure-client-engine/ir";

/** Canonical actions such as Get and List can resolve to the same public cmdlet. */
export function psCommandFamilies(commands: readonly IRCommand[]): IRCommand[][] {
  const grouped = new Map<string, IRCommand[]>();
  const families: IRCommand[][] = [];
  for (const command of commands) {
    const ps = command.dialect?.ps;
    if (ps === undefined) {
      families.push([command]);
      continue;
    }
    const key = JSON.stringify([ps.verb.toLowerCase(), ps.subject.toLowerCase()]);
    const family = grouped.get(key);
    if (family !== undefined) family.push(command);
    else {
      const members = [command];
      grouped.set(key, members);
      families.push(members);
    }
  }
  return families;
}

export function isVisiblePsParameter(parameter: IRCommandParameter): boolean {
  return parameter.access !== "internal" && parameter.dialect?.ps?.hidden !== true;
}

export function psParameterName(parameter: IRCommandParameter): string {
  return parameter.dialect?.ps?.name ?? parameter.name;
}

export function psParameterNames(parameter: IRCommandParameter): string[] {
  return [psParameterName(parameter), ...(parameter.dialect?.ps?.aliases ?? [])];
}
