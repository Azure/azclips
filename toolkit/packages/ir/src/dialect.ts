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
