/**
 * Client dialects: how one command is *spoken* by one client.
 *
 * A command is client-neutral — a name, a parameter surface, a sequence of calls.
 * A dialect is everything a particular client needs to present it: PowerShell's
 * verb-noun and parameter sets, the CLI's command path and flags.
 *
 * ## Why this is its own contract
 *
 * The same shape is needed in three independent places, each with its own type
 * system, and each generated from this single source of truth:
 *
 *   1. **The compiler pipeline** (ir / emitter / transformers) — these Zod schemas.
 *   2. **The generator's POCOs** — via `ir.schema.json`, the same Zod → JSON Schema
 *      → C# chain that produces `Ir.Generated.cs`.
 *   3. **The generated extension at runtime** — the emitted `ExtensionIndex` feeds
 *      `CommandMetadata` / `ParameterMetadata` to `Core.ArgumentParsing`, whose
 *      providers (`PSArgumentParsingProvider`, `CLIArgumentParsingProvider`) resolve
 *      argument combinations from it.
 *
 * Keeping dialects in a file of their own is what makes (2) and (3) mechanical
 * projections rather than hand-maintained parallel definitions.
 *
 * ## Ownership
 *
 * The command transform does **not** write dialects — it knows nothing about
 * clients. Each client's own transform fills in its own member, later in the
 * sequence. A command with no dialect is complete and valid; the field is simply
 * absent.
 *
 * ## Bases are scoped to their owner
 *
 * `CommandDialect`, `ParameterDialect`, and `TargetDialect` hold the shared fields
 * for their respective owners. Client-specific fields belong in the corresponding
 * PowerShell or CLI subtype, not in a universal client base.
 */

import { z } from "zod";

// ─── Shared base ────────────────────────────────────────────────────────

const presentationFields = {
  name: z.string().min(1).optional(),
  aliases: z.array(z.string().min(1)).optional(),
  hidden: z.boolean().optional(),
  description: z.string().optional(),
};

export const CommandDialectSchema = z.object(presentationFields).strict();
export type CommandDialect = z.infer<typeof CommandDialectSchema>;

export const ParameterDialectSchema = z.object(presentationFields).strict();
export type ParameterDialect = z.infer<typeof ParameterDialectSchema>;

export const TargetDialectSchema = z
  .object({
    name: z.string().min(1),
    description: z.string().optional(),
  })
  .strict();
export type TargetDialect = z.infer<typeof TargetDialectSchema>;

// ─── CLI ────────────────────────────────────────────────────────────────

/**
 * A command as a CLI verb.
 *
 * Where PowerShell folds sibling variants into one cmdlet with several parameter
 * sets, the CLI generally surfaces them as one command whose flags differ — so
 * `path` is normally shared across siblings too.
 */
export type CliCommandDialect = CommandDialect & {
  /** Invocation path, outermost first (`["elastic-san", "create"]`). */
  path: string[];
};

export const CliCommandDialectSchema: z.ZodType<CliCommandDialect> = CommandDialectSchema
  .extend({
    path: z.array(z.string().min(1)).min(1),
  })
  .strict();

/** A command parameter as a CLI flag. */
export type CliParameterDialect = ParameterDialect & {
  /** Long flag, without leading dashes (`base-size-tib`). */
  flag: string;
  /** Single-character short flag, without its dash (`n`). */
  shorthand?: string | undefined;
  /** Help grouping, for commands with a large flag surface. */
  group?: string | undefined;
};

export const CliParameterDialectSchema: z.ZodType<CliParameterDialect> = ParameterDialectSchema
  .extend({
    flag: z.string().min(1),
    shorthand: z.string().length(1).optional(),
    group: z.string().min(1).optional(),
  })
  .strict();
