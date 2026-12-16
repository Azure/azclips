/**
 * CLI dialects: how a command and its parameters are spoken by the Azure CLI.
 *
 * Built on the owner-scoped bases in `dialect.ts`. Only declarative checks live here:
 * shapes, types, non-empty values, formats and dates. Rules that relate fields or
 * commands to each other (spelling collisions, parameter accounting, set selection)
 * are deferred to the CLI transformer, as PowerShell's are.
 */

import { z } from "zod";
import {
  CommandDialectSchema,
  ParameterDialectSchema,
  type CommandDialect,
  type ParameterDialect,
} from "./dialect.js";
import { IRLiteralValueSchema, type IRLiteralValue } from "./literal.js";
import { HttpMethods, type HttpMethod } from "./operation.js";

/**
 * Stored CLI spellings are bare: no leading dashes, matching the runtime's parameter
 * and alias dictionaries. A command-name token or long option is lowercase kebab-case;
 * a short option is a single ASCII letter or digit.
 */
export const CLI_TOKEN_PATTERN = /^[a-z0-9]+(?:-[a-z0-9]+)*$/;
export const CLI_SHORT_OPTION_PATTERN = /^[A-Za-z0-9]$/;
/** A command name: tokens separated by single spaces, without the executable. */
export const CLI_COMMAND_NAME_PATTERN = /^[a-z0-9]+(?:-[a-z0-9]+)*(?: [a-z0-9]+(?:-[a-z0-9]+)*)*$/;
/** A parameter alias: a short option or a long option. */
const CLI_ALIAS_PATTERN = /^(?:[A-Za-z0-9]|[a-z0-9]+(?:-[a-z0-9]+)*)$/;

const commandName = z
  .string()
  .regex(CLI_COMMAND_NAME_PATTERN, "A CLI command name is lowercase kebab-case tokens separated by single spaces.");
const longOption = z
  .string()
  .min(2, "A CLI long option is at least two characters; one character is a short option alias.")
  .regex(CLI_TOKEN_PATTERN, "A CLI long option is bare lowercase kebab-case.");
const parameterAlias = z
  .string()
  .regex(CLI_ALIAS_PATTERN, "A CLI alias is bare: one letter or digit, or lowercase kebab-case.");

// ─── Supporting types ───────────────────────────────────────────────────

/**
 * Preview marker. Field names follow `PSPreview` so the two can later move into a
 * shared parent; `message` is optional here because the CLI runtime can print a
 * standard notice. GA is the default when neither `preview` nor `deprecated` is set.
 */
export type CliPreview = {
  message?: string | undefined;
  /** Expected GA date, ISO 8601 (`2027-03-31`). */
  estimatedGaDate?: string | undefined;
};

export const CliPreviewSchema: z.ZodType<CliPreview> = z
  .object({
    message: z.string().min(1).optional(),
    estimatedGaDate: z.string().date().optional(),
  })
  .strict();

/**
 * Deprecation marker. A superset of `PSDeprecated`: Azure CLI deprecations also
 * name a replacement and when the item goes away. Hiding a deprecated item is the
 * existing `hidden` field.
 */
export type CliDeprecated = {
  message?: string | undefined;
  /** Replacement command name or long option, bare. */
  replacement?: string | undefined;
  /** ISO 8601 date after which the item may be removed. */
  removalDate?: string | undefined;
  /** Release in which the item is removed. */
  removalVersion?: string | undefined;
};

export const CliDeprecatedSchema: z.ZodType<CliDeprecated> = z
  .object({
    message: z.string().min(1).optional(),
    replacement: z.string().min(1).optional(),
    removalDate: z.string().date().optional(),
    removalVersion: z.string().min(1).optional(),
  })
  .strict();

/**
 * An old spelling that keeps working while users move to the parameter's `name`, as
 * Azure CLI's `c.deprecate(target='--old-name', redirect='--name')` inside an
 * `options_list`. The replacement is always the parameter's `name`; the other fields
 * follow `CliDeprecated`.
 */
export type CliDeprecatedAlias = {
  /** The old spelling, bare, under the same rules as `aliases`. */
  name: string;
  /** Keep the old spelling out of help and completion; it still parses. */
  hidden?: boolean | undefined;
  message?: string | undefined;
  /** ISO 8601 date after which the spelling may be removed. */
  removalDate?: string | undefined;
  /** Release in which the spelling is removed. */
  removalVersion?: string | undefined;
};

export const CliDeprecatedAliasSchema: z.ZodType<CliDeprecatedAlias> = z
  .object({
    name: parameterAlias,
    hidden: z.boolean().optional(),
    message: z.string().min(1).optional(),
    removalDate: z.string().date().optional(),
    removalVersion: z.string().min(1).optional(),
  })
  .strict();

/**
 * One source API a command calls. Split into the same parts `IROperation` stores, so
 * the transformer can copy them from `steps[].operation`; a handwritten customization
 * writes them itself. A `getPut` command or an orchestrator lists several. Same concept
 * as PowerShell's `httpPath` (AutoRest's `[HttpPath]`).
 */
export type ApiReference = {
  method: HttpMethod;
  path: string;
  apiVersion: string;
};

export const ApiReferenceSchema: z.ZodType<ApiReference> = z
  .object({
    method: z.enum(HttpMethods),
    path: z.string().min(1),
    apiVersion: z.string().min(1),
  })
  .strict();

/**
 * One command-line example. Structured because the help consumer receives
 * `"title | command"` strings and splits them at the first pipe, so a shell pipe in an
 * untitled raw string would be misread as a title separator. Regular code generation
 * leaves examples empty; a build-time step fills them.
 */
export type CliExample = {
  /** Short description of what the example does. Must not contain `|`. */
  title?: string | undefined;
  /** The full command line. May contain shell pipes. */
  command: string;
};

export const CliExampleSchema: z.ZodType<CliExample> = z
  .object({
    title: z
      .string()
      .min(1)
      .regex(/^[^|]*$/, "An example title cannot contain `|`; help splits title and command at the first pipe.")
      .optional(),
    command: z.string().min(1),
  })
  .strict();

// ─── Command ────────────────────────────────────────────────────────────

/**
 * A command as a CLI command.
 *
 * Every command is one atomic processor, and its `id.variant` is its parameter set.
 * Sibling commands (same `commandActionKey`) with the same `name` form one public
 * command, one set per sibling. Siblings may also take different names, as
 * scope-specific deployment commands do.
 *
 * Two ways not to be offered:
 *   - no `dialect.cli` at all: the CLI has nothing to do with the command;
 *   - `hidden: true`: the CLI metadata exists and stays usable internally, for example
 *     by a customization wrapping the processor, but users cannot invoke it.
 */
export type CliCommandDialect = CommandDialect & {
  /** Identifier and invocation: `elastic-san list`, without the executable. */
  name: string;
  /**
   * Set chosen when selection cannot decide between candidate sets. A family-level
   * fact: same-name siblings must agree on it, and it must name one sibling's
   * `id.variant`.
   */
  defaultParameterSet?: string | undefined;
  /** CLI command-line examples, not API request samples. */
  examples?: CliExample[] | undefined;
  preview?: CliPreview | undefined;
  deprecated?: CliDeprecated | undefined;
  /** The source API(s) behind this command: API → IR operation → IR command → dialect. */
  api?: ApiReference[] | undefined;
};
// Inherited: `aliases` are alternate complete names, space-joined like
// `CommandMetadata.Aliases`; `hidden`; `description`.

export const CliCommandDialectSchema: z.ZodType<CliCommandDialect> = CommandDialectSchema.extend({
  name: commandName,
  aliases: z.array(commandName).optional(),
  defaultParameterSet: z.string().min(1).optional(),
  examples: z.array(CliExampleSchema).min(1).optional(),
  preview: CliPreviewSchema.optional(),
  deprecated: CliDeprecatedSchema.optional(),
  api: z.array(ApiReferenceSchema).min(1).optional(),
}).strict();

/** Command name tokens, outermost first. */
export function cliCommandTokens(dialect: CliCommandDialect): string[] {
  return dialect.name.split(" ");
}

// ─── Parameter ──────────────────────────────────────────────────────────

/**
 * A parameter's membership in its command's parameter set — the CLI subset of
 * `PsParameterSetMembership`. PowerShell's `position`, `valueFromPipeline` and
 * `valueFromPipelineByPropertyName` have no CLI meaning: generated commands take no
 * positionals and the CLI has no object pipeline.
 */
export type CliParameterSetMembership = {
  /** The command's `id.variant`. Absent means the command's own (only) set. */
  set?: string | undefined;
  /** Whether this set requires a value. Overrides `IRCommandParameter.required`. */
  mandatory: boolean;
};

export const CliParameterSetMembershipSchema: z.ZodType<CliParameterSetMembership> = z
  .object({
    set: z.string().min(1).optional(),
    mandatory: z.boolean(),
  })
  .strict();

/**
 * A command parameter as a CLI argument.
 *
 * Every non-internal parameter of an exposed command is expected to carry one: either
 * presented through `name`, or kept out of the syntax with `hidden`, because silently
 * dropping a parameter changes what the command does.
 */
export type CliParameterDialect = ParameterDialect & {
  /**
   * Membership in the command's set. A generated command is one processor, so at most
   * one entry, naming the command's own variant. Absent means a member, with shared
   * `IRCommandParameter.required` as its requiredness. Extra sets declared by
   * customizations live on their C# attributes and are merged at build time.
   */
  parameterSets?: CliParameterSetMembership[] | undefined;
  /**
   * Help section only, never parameter-set membership: arguments from different groups
   * are combined in one invocation. Transformer default, as in AAZ: the name of the body
   * object that was flattened into this flag (`source.via`), e.g. `Properties`, `Sku`.
   * Stored bare, as legacy `arg_group` is; the generator appends ` Arguments` for
   * `[ParameterGroup]`. `Global` is reserved for the global arguments.
   */
  group?: string | undefined;
  /**
   * Values the CLI accepts, nothing else: a closed enum, projected by the transformer
   * from the shared enum as PowerShell's is. Never an open enum's members, which the
   * service may extend; those go in `completer`. An empty string is a valid member,
   * since enum wire values may be empty.
   */
  validateSet?: string[] | undefined;
  /**
   * Values offered for completion without restricting input: an open enum's known
   * members. Same shape as PowerShell's `completer`. The alternative to `validateSet`.
   */
  completer?: IRLiteralValue[] | undefined;
  preview?: CliPreview | undefined;
  deprecated?: CliDeprecated | undefined;
  /** Old spellings that still parse but are deprecated in favour of `name`. */
  deprecatedAliases?: CliDeprecatedAlias[] | undefined;
};
// Inherited: `name` is the canonical long option, required unless `hidden`; `aliases`
// are extra spellings, one character meaning a short option; `hidden` keeps the
// parameter out of the CLI syntax while its shared binding stays; `description`.

export const CliParameterDialectSchema: z.ZodType<CliParameterDialect> = ParameterDialectSchema.extend({
  name: longOption.optional(),
  aliases: z.array(parameterAlias).optional(),
  parameterSets: z.array(CliParameterSetMembershipSchema).min(1).max(1).optional(),
  group: z.string().min(1).optional(),
  validateSet: z.array(z.string()).min(1).optional(),
  completer: z.array(IRLiteralValueSchema).min(1).optional(),
  preview: CliPreviewSchema.optional(),
  deprecated: CliDeprecatedSchema.optional(),
  deprecatedAliases: z.array(CliDeprecatedAliasSchema).min(1).optional(),
}).strict();

/** Every spelling an exposed CLI parameter answers to, bare, deprecated ones included. Empty when hidden. */
export function cliSpellings(dialect: CliParameterDialect): string[] {
  if (dialect.hidden === true || dialect.name === undefined) return [];
  return [dialect.name, ...(dialect.aliases ?? []), ...(dialect.deprecatedAliases ?? []).map((alias) => alias.name)];
}

/** Whether the CLI requires this parameter in its command's set. */
export function cliMandatory(dialect: CliParameterDialect, sharedRequired: boolean): boolean {
  return dialect.parameterSets?.[0]?.mandatory ?? sharedRequired;
}
