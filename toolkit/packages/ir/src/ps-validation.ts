/**
 * PowerShell command-family validation for client consumers after neutral IR parsing.
 * Separate from ps-dialect.ts to avoid a command-schema dependency cycle.
 */

import { z } from "zod";
import { IRCommandSchema, commandActionKey, type IRCommand } from "./command.js";

export const PsCommandFamiliesSchema: z.ZodType<IRCommand[]> = z
  .array(IRCommandSchema)
  .superRefine((commands, ctx) => {
    const families = new Map<
      string,
      {
        commands: { index: number; name: string; defaultSet?: string | undefined }[];
        sets: Set<string>;
        hasAllSetsParameter: boolean;
      }
    >();

    commands.forEach((command, index) => {
      if (command.dialect?.ps === undefined) return;

      const familyKey = commandActionKey(command.id);
      const family = families.get(familyKey) ?? {
        commands: [],
        sets: new Set<string>(),
        hasAllSetsParameter: false,
      };
      family.commands.push({
        index,
        name: command.name,
        defaultSet: command.dialect.ps.defaultParameterSet,
      });
      command.parameters.forEach((parameter) => {
        if (parameter.access === "internal") return;

        const memberships = parameter.dialect?.ps?.parameterSets;
        if (memberships === undefined) {
          family.hasAllSetsParameter = true;
          return;
        }
        memberships.forEach((membership) => {
          if (membership.set === undefined) family.hasAllSetsParameter = true;
          else family.sets.add(membership.set);
        });
      });
      families.set(familyKey, family);
    });

    families.forEach((family) => {
      const defaults = new Set(
        family.commands.flatMap((command) =>
          command.defaultSet !== undefined ? [command.defaultSet] : [],
        ),
      );
      if (defaults.size === 0) return;

      const [defaultSet] = defaults;
      family.commands.forEach((command) => {
        if (defaults.size > 1 || command.defaultSet !== defaultSet) {
          ctx.addIssue({
            code: z.ZodIssueCode.custom,
            message: `PowerShell sibling commands must agree on one default parameter set; '${command.name}' does not.`,
            path: [command.index, "dialect", "ps", "defaultParameterSet"],
          });
        }
      });

      if (
        defaults.size === 1 &&
        defaultSet !== undefined &&
        !family.hasAllSetsParameter &&
        !family.sets.has(defaultSet)
      ) {
        const command = family.commands[0]!;
        ctx.addIssue({
          code: z.ZodIssueCode.custom,
          message: `PowerShell command family names default parameter set '${defaultSet}', which none of its public parameters declares.`,
          path: [command.index, "dialect", "ps", "defaultParameterSet"],
        });
      }
    });
  });
