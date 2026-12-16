/**
 * PowerShell compatibility casing, intentionally separate from neutral IR and
 * emitter naming. See the upstream pins and update procedure in toolkit/README.md.
 */

/** Split identifiers as `@azure-tools/codegen` does, without its stray literal `|`. */
export function deconstruct(identifier: string): string[] {
  return identifier
    .replace(/([a-z]+)([A-Z])/g, "$1 $2")
    .replace(/(\d+)([a-zA-Z]+)/g, "$1 $2")
    .replace(/\b([A-Z]+)([A-Z])([a-z])/, "$1 $2$3")
    .split(/[\W_]+/)
    .filter((word) => word.length > 0)
    .map((word) => word.toLowerCase());
}

/** AutoRest's `isEqual`: case- and accent-insensitive, and false for empty words. */
function wordsEqual(a: string | undefined, b: string | undefined): boolean {
  return b !== undefined && a !== undefined && a.length > 0 && a.localeCompare(b, undefined, { sensitivity: "base" }) === 0;
}

/** Drop adjacent repeats and adjacent repeated pairs (`a b a b` -> `a b`). */
export function removeSequentialDuplicates(words: readonly string[]): string[] {
  const ids = [...words].filter((word) => word.length > 0);
  for (let i = 0; i < ids.length; i++) {
    while (wordsEqual(ids[i], ids[i - 1])) ids.splice(i, 1);
    while (wordsEqual(ids[i], ids[i - 2]) && wordsEqual(ids[i + 1], ids[i - 1])) ids.splice(i, 2);
  }
  return ids;
}

/** The only acronyms `@azure-tools/codegen` upper-cases. */
const ACRONYMS: ReadonlySet<string> = new Set(["ip", "os", "ms", "vm"]);

function capitalize(word: string): string {
  if (ACRONYMS.has(word)) return word.toUpperCase();
  return word.length > 0 ? word[0]!.toUpperCase() + word.slice(1) : word;
}

export function pascalCase(words: readonly string[]): string {
  return removeSequentialDuplicates(words).map(capitalize).join("");
}
