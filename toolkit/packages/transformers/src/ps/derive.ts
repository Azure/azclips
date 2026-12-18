/**
 * Annotate `TransformedIR` commands with their PowerShell dialect -- the `ps.derive`
 * stage. Runs after `create-command`, which has already decided command identity,
 * the flat parameter surface (body leaves included, via `flatten-model`'s
 * projection), and merged nothing across operations.
 *
 * This step annotates canonical commands and derives the shared PowerShell client
 * surface. It creates no commands and no second command graph -- `IR.ps` is gone.
 *
 * ## What this derives
 *
 *   - **verb/subject** -- resolved per canonical command, then grouped by the
 *     case-insensitive public cmdlet identity. Different actions such as Get and
 *     List can contribute sets to the same cmdlet.
 *   - **defaultParameterSet** -- resolved from the family member whose own parameters
 *     need the fewest required values, then written identically onto every sibling.
 *     Ties use canonical identity, not command array order. Transformer-owned
 *     validation checks agreement and coverage by visible parameters.
 *   - **supportsShouldProcess/confirmImpact** -- per command, when any step mutates.
 *   - **parameter-set membership** -- only stated when a family has more than one
 *     sibling: a single-command family has exactly one implicit set, and
 *     `PsParameterDialect.parameterSets` being absent already means "every set"
 *     (see `ps-dialect.ts`).
 *   - **name shortening** -- a path parameter whose name restates the subject
 *     (`ElasticSanName` on `Get-AzElasticSan`) is shortened to `Name`, the full name
 *     kept as an alias, unless that would collide with another parameter anywhere
 *     in the cmdlet family.
 *   - **module metadata** -- target-owned name and optional prefixes.
 *
 * ## What it deliberately does not derive (schema gaps, not oversights)
 *
 *   - **No `createOrUpdate` -> New/Update fan-out.** `create-command` decided
 *     command identity once and never splits one operation into two commands, so a
 *     compound action uses the first inferred name (`New` for `CreateOrUpdate`)
 *     instead of the pair AutoRest emits.
 *   - **`completer`/`defaultValue`/`examples`/`helpUri`/lifecycle metadata.** These
 *     are not projected by this stage; authored overrides belong to `ps.directives`.
 */

import {
  commandKey,
  type IRCommand,
  type IRCommandParameter,
  type PsParameterDialect,
  type TransformedIR,
} from "@azure-client-engine/ir";
import { deduplicateNoun, inferCommandNames, singularize } from "./naming.js";
import { isVisiblePsParameter, psCommandFamilies, psParameterName, psParameterNames } from "./surface.js";

export type DeriveDialectOptions = {
  /** Module-level prefix applied to every noun, e.g. "Az". Default: undefined (none). */
  modulePrefix?: string | undefined;
  /** Authored service prefix, e.g. "ElasticSan" -> "AzElasticSanVolume". Default: undefined (none). */
  subjectPrefix?: string | undefined;
};

/** PUT/POST/PATCH/DELETE mutate; GET does not. */
const MUTATING_METHODS: ReadonlySet<string> = new Set(["PUT", "POST", "PATCH", "DELETE"]);

/**
 * Mutate every command in `ir.commands`, setting `dialect.ps` on each command and
 * its parameters. Returns the same document: commands are annotated in place, which
 * is the shape a `TransformStep` expects (see `transform.ts`).
 */
export function deriveDialect(ir: TransformedIR, options: DeriveDialectOptions = {}): TransformedIR {
  ir.target.dialect = {
    ...ir.target.dialect,
    ps: {
      ...ir.target.dialect?.ps,
      name: ir.target.projectName,
      ...(options.modulePrefix !== undefined ? { prefix: options.modulePrefix } : {}),
      ...(options.subjectPrefix !== undefined ? { subjectPrefix: options.subjectPrefix } : {}),
    },
  };

  const prefixes = new Map<IRCommand, readonly string[]>();
  for (const command of ir.commands) {
    prefixes.set(command, applyCommand(command, options));
  }

  for (const siblings of psCommandFamilies(ir.commands)) {
    applyFamily(siblings, prefixes);
  }

  return ir;
}

function requiredCount(command: IRCommand): number {
  return command.parameters.filter((parameter) => isVisiblePsParameter(parameter) && parameter.required).length;
}

function defaultSiblingOf(siblings: readonly IRCommand[]): IRCommand {
  return siblings.reduce((best, command) => {
    const difference = requiredCount(command) - requiredCount(best);
    return difference < 0 || (difference === 0 && commandKey(command.id) < commandKey(best.id))
      ? command
      : best;
  });
}

function applyCommand(
  command: IRCommand,
  options: DeriveDialectOptions,
): readonly string[] {
  // Naming may infer several surfaces, but this stage never fans out canonical commands.
  const inferred = inferCommandNames(command.id.subject, command.id.action)[0]!;
  const verb = inferred.verb === "Update" &&
    command.template === "atomic" && command.steps[0]!.request.method === "PUT"
    ? "Set"
    : inferred.verb;
  const deduped = deduplicateNoun(options.subjectPrefix ?? "", inferred.subject);
  const subject = (options.modulePrefix ?? "") + deduped.subjectPrefix + deduped.subject;
  const mutating = command.steps.some((step) => MUTATING_METHODS.has(step.request.method));

  command.dialect = {
    ...command.dialect,
    ps: {
      ...command.dialect?.ps,
      verb,
      subject,
      ...(mutating ? { supportsShouldProcess: true, confirmImpact: "Medium" } : {}),
      ...(command.access === "internal" ? { hidden: true } : {}),
    },
  };
  return [command.id.subject, singularize(command.id.subject), deduped.subject];
}

function applyFamily(
  siblings: readonly IRCommand[],
  prefixes: ReadonlyMap<IRCommand, readonly string[]>,
): void {
  // Only meaningful, and only valid, when more than one set exists: a single-command
  // family has one implicit set, and naming it would be noise no set declares.
  const multipleSets = siblings.length > 1;
  const winner = multipleSets ? defaultSiblingOf(siblings) : undefined;
  // A command with no parameters at all (a bare `List`) has no membership from which
  // to declare its variant as a set. Leave the family default unstated rather than
  // inventing a parameter solely to name it.
  const canStateDefault = winner !== undefined && winner.parameters.some(isVisiblePsParameter);
  const shortened = shortenedNames(siblings, prefixes);

  for (const command of siblings) {
    const ps = command.dialect!.ps!;
    if (canStateDefault) ps.defaultParameterSet = winner.id.variant;
    else delete ps.defaultParameterSet;

    for (const parameter of command.parameters) {
      applyParameter(parameter, command, multipleSets, shortened.get(parameter));
    }
  }
}

function applyParameter(
  parameter: IRCommandParameter,
  command: IRCommand,
  multipleSets: boolean,
  shortened: string | undefined,
): void {
  const ps: PsParameterDialect = {
    ...parameter.dialect?.ps,
    ...(shortened !== undefined
      ? {
          name: shortened,
          aliases: [...new Set([...(parameter.dialect?.ps?.aliases ?? []), parameter.name])],
        }
      : {}),
    ...(multipleSets
      ? {
          parameterSets: [{ set: command.id.variant, mandatory: parameter.required }],
        }
      : {}),
  };

  if (Object.keys(ps).length > 0) {
    parameter.dialect = { ...parameter.dialect, ps };
  }
}

function shortenedNames(
  siblings: readonly IRCommand[],
  prefixes: ReadonlyMap<IRCommand, readonly string[]>,
): Map<IRCommandParameter, string> {
  const candidates = new Map<IRCommandParameter, string>();
  for (const command of siblings) {
    for (const parameter of command.parameters) {
      if (parameter.source.kind !== "path") continue;
      const candidate = withoutSubjectPrefix(parameter.name, prefixes.get(command)!);
      if (candidate !== undefined) candidates.set(parameter, candidate);
    }
  }

  // Compare all proposals before renaming: command array order must not decide
  // which of two different parameters gets to use a colliding shortened name.
  const parameters = siblings.flatMap((command) => command.parameters);
  return new Map([...candidates].filter(([parameter, candidate]) =>
    !parameters.some((other) =>
      isVisiblePsParameter(other) &&
      psParameterName(other).toLowerCase() !== psParameterName(parameter).toLowerCase() &&
      [...psParameterNames(other), candidates.get(other)]
        .some((name) => name?.toLowerCase() === candidate.toLowerCase()),
    ),
  ));
}

/**
 * Drops a redundant subject prefix from a path parameter name, as `ps-namer-v2.ts`
 * does via `removeProhibitedPrefix`: `Get-AzElasticSan -ElasticSanName` reads better
 * as `-Name`. Refuses a result under two characters; the family checks collisions.
 */
function withoutSubjectPrefix(
  name: string,
  subjects: readonly string[],
): string | undefined {
  const subject = [...subjects]
    .filter((prefix) => prefix.length > 0)
    .sort((a, b) => b.length - a.length)
    .find((prefix) => name.toLowerCase().startsWith(prefix.toLowerCase()));
  if (subject === undefined) return undefined;

  const stripped = name.slice(subject.length);
  if (stripped.length < 2) return undefined;

  return stripped[0]!.toUpperCase() + stripped.slice(1);
}
