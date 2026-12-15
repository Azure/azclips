/**
 * Project operations into commands — the node every client transform and the
 * generator actually consume.
 *
 * An `IROperation` is wire truth. An `IRCommand` is a processor: one flat parameter
 * surface, a declarative request, a projected response, and the placement the
 * generated project needs. Every decision the generator would otherwise infer is
 * made here, once, and written down:
 *
 *   - the **parameter surface** — today a union of path/query/header/body computed
 *     inside the C# generator, and the annotation target client transforms need;
 *   - the **request path**, as ordered segments rather than a template the generator
 *     string-replaces `{wireName}` in;
 *   - **pagination paths**, resolved to property ids rather than wire segments the
 *     generator PascalCases and hopes match an emitted member;
 *   - the **surface types** the processor's generics are built from.
 *
 * Nothing is removed: `IR.operations` is carried through untouched and every step
 * points back at the operation it projects, so a captured document can always be
 * traced to wire truth.
 *
 * The step returns a `TransformedIR` — `IR` plus `commands`, with the `target` that
 * `seed-ir` resolved now required — and says so in its type, so a client transform
 * that follows can read `ir.commands` without a cast. Two things enforce that at
 * runtime: the catalog's `requires: ["create-command"]` on the generate stage makes
 * skipping this step a config error, and `parseTransformedIR` at the generate
 * boundary rejects a document this step never ran on.
 *
 * It does not resolve the target. `seed-ir` writes it before this step runs, which
 * the catalog states as `requires: ["seed-ir"]`; a document without one is an error.
 *
 * ## What this step does not do
 *
 * **No client dialects.** It knows nothing about PowerShell or the CLI; `dialect` is
 * left absent for the client transforms that run after it.
 *
 * **Only base surfaces beyond the `by` split.** `id.variant` is always populated,
 * and is inferred where an operation name carries a `by` qualifier
 * (`listByResourceGroup` is `List` in its `ByResourceGroup` surface). Everything
 * else names its variant after the action. Surfaces that come from *parameters*
 * rather than the name — a resource-id form beside a path-parameter form — are a
 * later transform that adds commands sharing an `id.action`.
 *
 * **Only the `atomic` template.** Read-before-write (`getPut`) needs operation
 * pairing that belongs in its own pass, so every command here has exactly one step.
 */

import type { TransformContext, TransformStep } from "./transform.js";
import { NO_KEYS, warnUnknownKeys } from "./stage-config.js";
import {
  commandKey,
  idEquals,
  indexIR,
  serializeId,
  type IR,
  type IRCommand,
  type IRCommandId,
  type IRCommandPagination,
  type IRCommandContinuationToken,
  type IRCommandParameter,
  type IRCommandResponse,
  type IRCommandStep,
  type IRCommandUriSegment,
  type IRCommandWireEntry,
  type IRIndex,
  type IRId,
  type IRModel,
  type IROperation,
  type IRPagingProperty,
  type IRParameter,
  type IRPropertyRef,
  type IRTypeRef,
  type TransformedIR,
} from "@azure-client-engine/ir";

const STEP_NAME = "create-command";
const DIAGNOSTIC_PREFIX = `@azure-client-engine/transformers/${STEP_NAME}`;

/**
 * Headers the HTTP protocol owns, not the caller.
 *
 * TCGC synthesizes `Content-Type` and `Accept` as ordinary required header
 * parameters, so they arrive indistinguishable from a spec-declared header like
 * `If-Match`. Surfacing them would put `--accept` on every command; dropping them
 * would lose data the request needs. They are carried as parameters and marked
 * `internal`, so the transport supplies them and no client renders them.
 *
 * Matched on wire name because the IR records no provenance for synthesized
 * parameters — the one thing that would make this exact rather than conventional.
 */
const PROTOCOL_HEADERS = new Set(["content-type", "accept"]);

// ─── Pass plumbing ──────────────────────────────────────────────────────

type Report = (severity: "error" | "warning", code: string, message: string) => void;

interface PassContext {
  readonly ir: IR;
  readonly report: Report;
  readonly index: IRIndex;
  /** Command names already taken, so a collision resolves instead of colliding. */
  readonly usedNames: Set<string>;
  /**
   * Command identities already taken, mapped to the operation that claimed each.
   * Keeping the claimant (not just the key) is what lets a clash name *both* sides:
   * the incoming operation alone is rarely enough to see why they collided.
   */
  readonly usedIdentities: Map<string, IROperation>;
}

/** The `create-command` stage. It takes no options; any key it is given is warned about and ignored. */
export const createCommandStep: TransformStep<IR, TransformedIR> = {
  name: STEP_NAME,
  run(ir: IR, context: TransformContext): TransformedIR {
    const target = ir.target;
    if (target === undefined) {
      throw new Error(
        "The document has no target. The seed-ir stage writes it and must run before create-command.",
      );
    }

    const pass: PassContext = {
      ir,
      report: (severity, code, message) =>
        context.reportDiagnostic({ severity, code: `${DIAGNOSTIC_PREFIX}/${code}`, message }),
      index: indexIR(ir),
      usedNames: new Set<string>(),
      usedIdentities: new Map<string, IROperation>(),
    };
    warnUnknownKeys(context.config, NO_KEYS, "option", pass.report);

    // Grouping is scratch, not shape: commands land flat, and downstream regroups
    // by reading `id.subject` / `id.action` rather than relying on array order.
    const commands: IRCommand[] = [];
    for (const [, operations] of groupOperations(pass)) {
      for (const operation of operations) {
        const command = buildCommand(pass, operation);
        if (command !== undefined) commands.push(command);
      }
    }

    const transformed: TransformedIR = { ...ir, commands, target };
    return transformed;
  },
};

// ─── Grouping ───────────────────────────────────────────────────────────

/**
 * Bucket operations by `(server, subject)`.
 *
 * The server level is first because a server decides which generated base a command
 * derives from; the subject level scopes naming. Both are read back off
 * `IRCommandId` downstream — this map exists only so names resolve against the right
 * neighbours.
 */
function groupOperations(pass: PassContext): Map<string, IROperation[]> {
  const buckets = new Map<string, IROperation[]>();
  for (const operation of pass.ir.operations) {
    const key = `${serializeId(operation.server)}\u0000${subjectOf(operation)}`;
    const bucket = buckets.get(key);
    if (bucket === undefined) buckets.set(key, [operation]);
    else bucket.push(operation);
  }
  return buckets;
}

/**
 * The subject prefix of an operation's declared name, or `""` when the name is
 * exactly the action.
 *
 * A TypeSpec interface is not reliably the operation group. Brownfield specs use an
 * interface as a *file* container and put several resources in it, marking the real
 * group with `@tag` — which the IR does not carry, and which is free-form
 * documentation text anyway (inconsistently cased, sometimes not an identifier).
 * What survives reliably is the declared name: TCGC renders swagger's
 * `ExpressRouteCrossConnectionPeerings_Get` as
 * `expressRouteCrossConnectionPeeringsGet` while the client name stays `Get`.
 *
 * Compared word-wise, not by string suffix, so an action that happens to end another
 * word is not sliced out of it (`blocklist` does not yield subject `Block` for
 * action `List`).
 */
function subjectPrefixOf(operation: IROperation): string {
  const actionWords = deconstruct(operation.name);
  const nameWords = deconstruct(operation.id.name);
  const offset = nameWords.length - actionWords.length;
  if (actionWords.length === 0 || offset <= 0) return "";

  for (const [index, word] of actionWords.entries()) {
    if (nameWords[offset + index]?.toLowerCase() !== word.toLowerCase()) return "";
  }
  return nameWords.slice(0, offset).map(capitalize).join("");
}

/**
 * What a command acts on: the group the spec explicitly placed the operation in,
 * else its subject prefix, else the declaring interface, else the last namespace
 * segment for a namespace-level operation.
 *
 * `@clientLocation` wins because it is the author stating the grouping outright,
 * while the prefix merely infers it. Measured across 1,161 operations in three
 * specs the two never disagree, and the decorator covers 228 operations the prefix
 * cannot see — so preferring the inference would only ever discard a better answer.
 *
 * The prefix is kept beneath it for a spec that renames without relocating: it fires
 * nowhere in that sample, but costs nothing when it does not.
 *
 * Deliberately not written back onto `IROperation.id.interface`: that field asserts
 * *a TypeSpec interface declared this*, so synthesizing one would be a lie. A command
 * has no declaration site, so its own `subject` can be derived freely.
 */
function subjectOf(operation: IROperation): string {
  const located = operation.clientLocation;
  if (located !== undefined && located.length > 0) return pascal(located);
  const prefix = subjectPrefixOf(operation);
  if (prefix.length > 0) return prefix;
  const declared = operation.id.interface;
  if (declared !== undefined && declared.length > 0) return pascal(declared);
  const tail = operation.id.namespace.at(-1);
  return tail !== undefined && tail.length > 0 ? pascal(tail) : "Operations";
}

/**
 * Split an operation name into `(action, variant)` on a `by` qualifier:
 * `listByResourceGroup` is the `List` action in its `ByResourceGroup` surface.
 *
 * This is the one place a variant is *inferred* rather than assigned. It is exactly
 * the variant axis: `List` and `ListByResourceGroup` are the same action differing
 * only in what the caller must supply (`ListByResourceGroup` requires a resource
 * group; `List` does not), which is what makes them siblings rather than two
 * unrelated commands.
 *
 * Scoped to `by` alone. AutoRest splits on `with/at/by/for/in/of` and then needs a
 * `specialWords` table to stop `signIn` becoming `Sign` + `""`; across 776 Network
 * and 30 ElasticSan operations only `by` ever fires, so the wider set buys nothing
 * and costs that hazard. A leading `by` is not a qualifier, so index 0 never splits.
 */
function splitAction(name: string): { action: string; variant: string } {
  const words = deconstruct(name);
  const at = words.findIndex((word, index) => index > 0 && word.toLowerCase() === "by");
  if (at < 0 || at === words.length - 1) {
    return { action: pascal(name), variant: "" };
  }
  return {
    action: words.slice(0, at).map(capitalize).join(""),
    variant: words.slice(at).map(capitalize).join(""),
  };
}

// ─── One command ────────────────────────────────────────────────────────

function buildCommand(pass: PassContext, operation: IROperation): IRCommand | undefined {
  if (operation.name.length === 0) {
    pass.report("warning", "empty-operation-name", "Skipped an operation with an empty name.");
    return undefined;
  }

  const subject = subjectOf(operation);
  const { action, variant } = splitAction(operation.name);
  const id: IRCommandId = {
    module: operation.source,
    subject,
    action,
    // Always populated, so consumers never branch on an absent variant. An operation
    // with no `by` qualifier is its action's only surface, and names that surface
    // after the action itself.
    variant: variant.length > 0 ? variant : action,
  };

  // Identity is `(module, subject, action, variant)`. `subject` is derived from the
  // operation's own name, so sibling resources under one interface no longer
  // collapse — what remains is a genuine clash (same subject, action, and surface).
  // Reported rather than emitted: a second command under one identity is an invalid
  // document, and inventing a distinguishing name here would silently rename a
  // user-facing command.
  const identity = commandKey(id);
  const claimant = pass.usedIdentities.get(identity);
  if (claimant !== undefined) {
    pass.report("error", "duplicate-command-identity", duplicateIdentityMessage(identity, claimant, operation));
    return undefined;
  }
  pass.usedIdentities.set(identity, operation);

  const parameters = buildParameters(pass, operation);
  const request = buildRequest(pass, operation, parameters);
  const responses = operation.responses.map(toCommandResponse);
  const pagination = buildPagination(pass, operation, parameters);

  const step: IRCommandStep = {
    operation: operation.id,
    request,
    // A step mirrors its operation, which must declare at least one response.
    responses: responses.length > 0 ? responses : [{ statusCodes: [{ kind: "default" }], isError: false }],
    ...(operation.semantics?.longRunning !== undefined
      ? { longRunning: operation.semantics.longRunning }
      : {}),
    ...(pagination !== undefined ? { pagination } : {}),
  };

  const success = responses.find((response) => !response.isError && response.type !== undefined);

  return {
    id,
    name: uniqueName(pass, commandName(id)),
    template: "atomic",
    server: operation.server,
    steps: [step],
    parameters,
    surface: {
      ...(request.body?.type !== undefined ? { request: request.body.type } : {}),
      ...(success?.type !== undefined ? { response: success.type } : {}),
      // A paged command writes items, not the envelope that carries them.
      ...(pagination !== undefined ? { output: pagination.itemType } : {}),
      paginated: pagination !== undefined,
    },
    ...(operation.access !== undefined ? { access: operation.access } : {}),
    ...(operation.docs !== undefined ? { docs: operation.docs } : {}),
    ...(operation.summary !== undefined ? { summary: operation.summary } : {}),
  };
}

/**
 * The generated C# type stem: action, then the surface qualifier, then subject —
 * `ListByResourceGroupElasticSans`. The variant sits in the middle because it
 * qualifies the action, not the subject.
 *
 * Concatenation only. AutoRest additionally collapses a subject its qualifier
 * already named (`ListByElasticSan` over `ElasticSans`) by singularizing every word
 * through an English pluralization service — but that is a PowerShell cmdlet-naming
 * rule, and a client dialect's business, not this step's. Measured across 1,105
 * operations, every such collapse depended on the singularization: a strict
 * comparison never fires once. So there is no non-linguistic rule to keep, and a
 * doubled word is preferred over guessing at English here.
 *
 * C# naming is still applied — `uniqueName` runs the stem through `identifier`, so
 * the result is PascalCase, legal, and unique document-wide.
 */
function commandName(id: IRCommandId): string {
  const variant = id.variant !== undefined && id.variant !== id.action ? id.variant : "";
  return `${id.action}${variant}${id.subject}`;
}

/**
 * Report a clash by naming **both** operations, each by declared `IRId` *and* client
 * name.
 *
 * Both halves are needed to see the cause. Identity is derived from the client name
 * (`operation.name`), but an `IRId` records the declared one, so the two are
 * routinely different — a `@clientName` rename is the usual reason two operations
 * collide at all, and printing only the id hides the very rename that caused it.
 * Printing only the incoming operation hides the other half entirely.
 *
 * The path is included because when the names have been flattened together it is
 * often the only thing left that tells a reader these are different resources.
 */
function duplicateIdentityMessage(
  identity: string,
  claimant: IROperation,
  incoming: IROperation,
): string {
  const describe = (operation: IROperation): string =>
    `${serializeId(operation.id)} (client name '${operation.name}', ${operation.method} ${operation.pathTemplate})`;

  return (
    `Command identity ${identity} is derived by two operations:\n` +
    `  1. ${describe(claimant)}\n` +
    `  2. ${describe(incoming)}\n` +
    "Only the first is emitted. Identity comes from the client name and the subject " +
    "derived from the declared name, so two operations collide when a rename leaves " +
    "them sharing both. Disambiguate with @clientName, or give one an explicit subject."
  );
}

/**
 * `name` is the generated C# type stem, so it must be unique document-wide. A
 * collision qualifies with a counter rather than silently emitting two types under
 * one name.
 */
function uniqueName(pass: PassContext, preferred: string): string {
  let name = identifier(preferred);
  for (let suffix = 2; pass.usedNames.has(name); suffix++) {
    name = `${identifier(preferred)}${suffix}`;
  }
  pass.usedNames.add(name);
  return name;
}

// ─── Parameters ─────────────────────────────────────────────────────────

/**
 * The whole processor surface as one list: path, query, and header parameters, then
 * the request body — expanded into flat members when `flatten-model` projected it,
 * otherwise as a single payload.
 *
 * Operation parameters are named first and keep their names, so a projected body
 * member yields to them on collision. That ordering is the reason the surface is
 * built here rather than unioned by each consumer.
 */
function buildParameters(pass: PassContext, operation: IROperation): IRCommandParameter[] {
  const parameters: IRCommandParameter[] = [];
  const used = new Set<string>();

  const add = (parameter: IRCommandParameter): void => {
    used.add(parameter.name);
    parameters.push(parameter);
  };

  for (const parameter of operation.pathParameters) add(fromParameter(parameter, "path", used));
  for (const parameter of operation.queryParameters) add(fromParameter(parameter, "query", used));
  for (const parameter of operation.headerParameters) add(fromParameter(parameter, "header", used));

  for (const parameter of bodyParameters(pass, operation, used)) add(parameter);

  return parameters;
}

function fromParameter(
  parameter: IRParameter,
  kind: "path" | "query" | "header",
  used: ReadonlySet<string>,
): IRCommandParameter {
  const protocolHeader = kind === "header" && PROTOCOL_HEADERS.has(parameter.wireName.toLowerCase());
  return {
    name: distinct(identifier(parameter.name), used),
    source: { kind, parameter: parameter.id },
    type: parameter.type,
    // A path parameter is structural: the URI cannot be built without it.
    required: kind === "path" ? true : !parameter.optional,
    nullable: parameter.nullable,
    ...(parameter.defaultValue !== undefined ? { defaultValue: parameter.defaultValue } : {}),
    ...(parameter.collectionFormat !== undefined
      ? { collectionFormat: parameter.collectionFormat }
      : {}),
    ...(parameter.format !== undefined ? { format: parameter.format } : {}),
    ...(parameter.allowReserved !== undefined ? { allowReserved: parameter.allowReserved } : {}),
    ...(protocolHeader ? { access: "internal" as const } : {}),
    ...(parameter.docs !== undefined ? { docs: parameter.docs } : {}),
    ...(parameter.summary !== undefined ? { summary: parameter.summary } : {}),
  };
}

/**
 * Body members, from the projection `flatten-model` resolved.
 *
 * `RequestBodyHints.parameters` already filtered by lifecycle phase and resolved
 * naming, so this only re-homes them onto the command surface. Without that hint the
 * body stays a single payload member and no flat parameters are emitted.
 */
function bodyParameters(
  pass: PassContext,
  operation: IROperation,
  used: ReadonlySet<string>,
): IRCommandParameter[] {
  const body = operation.requestBody;
  const projected = body?.rendering?.parameters;
  if (body === undefined || projected === undefined || projected.length === 0) return [];

  const taken = new Set(used);
  const parameters: IRCommandParameter[] = [];

  for (const parameter of projected) {
    const leaf = pass.index.property(parameter.property);
    if (leaf === undefined) {
      pass.report(
        "warning",
        "unresolved-body-parameter",
        `Operation '${operation.name}' projects body parameter '${parameter.name}', whose property ` +
          "does not resolve to a model property. The parameter is skipped; the body member remains.",
      );
      continue;
    }

    const name = distinct(identifier(parameter.name), taken);
    taken.add(name);
    parameters.push({
      name,
      source: { kind: "body", property: parameter.property, via: parameter.via },
      type: leaf.type,
      required: parameter.required,
      nullable: leaf.nullable,
      ...(leaf.defaultValue !== undefined ? { defaultValue: leaf.defaultValue } : {}),
      ...(leaf.access !== undefined ? { access: leaf.access } : {}),
      ...(leaf.docs !== undefined ? { docs: leaf.docs } : {}),
      ...(leaf.summary !== undefined ? { summary: leaf.summary } : {}),
    });
  }

  return parameters;
}

/** Qualify a name until it is free within the command. */
function distinct(preferred: string, used: ReadonlySet<string>): string {
  if (!used.has(preferred)) return preferred;
  for (let suffix = 2; ; suffix++) {
    const candidate = `${preferred}${suffix}`;
    if (!used.has(candidate)) return candidate;
  }
}

// ─── Request ────────────────────────────────────────────────────────────

function buildRequest(
  pass: PassContext,
  operation: IROperation,
  parameters: readonly IRCommandParameter[],
): IRCommandStep["request"] {
  const byId = new Map<string, string>();
  for (const parameter of parameters) {
    if (parameter.source.kind !== "body") {
      byId.set(serializeId(parameter.source.parameter), parameter.name);
    }
  }

  const query: IRCommandWireEntry[] = [];
  const headers: IRCommandWireEntry[] = [];

  // The API version is pinned, not supplied: the IR was emitted *at* a version, so
  // the models correspond to it and a caller override would mismatch model and wire.
  const stamp = operation.apiVersion;
  // Unversioned specs retain this metadata sentinel for IR schema compatibility.
  // It is not a wire value and must never become an executable request entry.
  if (stamp.value !== "unknown") {
    const stampEntry: IRCommandWireEntry = {
      wireName: stamp.parameterName,
      value: { kind: "literal", text: stamp.value },
    };
    if (stamp.location === "query") query.push(stampEntry);
    else headers.push(stampEntry);
  }

  for (const parameter of operation.queryParameters) {
    const name = byId.get(serializeId(parameter.id));
    if (name !== undefined) {
      query.push({ wireName: parameter.wireName, value: { kind: "parameter", parameter: name } });
    }
  }
  for (const parameter of operation.headerParameters) {
    const name = byId.get(serializeId(parameter.id));
    if (name !== undefined) {
      headers.push({ wireName: parameter.wireName, value: { kind: "parameter", parameter: name } });
    }
  }

  const body = operation.requestBody;
  return {
    method: operation.method,
    path: buildPath(pass, operation, parameters),
    query,
    headers,
    ...(body !== undefined
      ? {
          body: {
            ...(body.type !== undefined ? { type: body.type } : {}),
            contentType: body.contentType,
            ...(body.multipart !== undefined ? { multipart: body.multipart } : {}),
            // Flat members cover the body, so the payload can leave the public
            // surface instead of duplicating every one of them.
            projected: parameters.some((parameter) => parameter.source.kind === "body"),
            ...(body.docs !== undefined ? { docs: body.docs } : {}),
            ...(body.summary !== undefined ? { summary: body.summary } : {}),
          },
        }
      : {}),
  };
}

/**
 * Split the path template into literal and parameter segments.
 *
 * Declarative so the generator only spells it: rebuilding the path by replacing
 * `{wireName}` with a C# identifier leaks identifier rules into path handling, and
 * silently leaves the placeholder behind when a parameter is missing.
 */
function buildPath(
  pass: PassContext,
  operation: IROperation,
  parameters: readonly IRCommandParameter[],
): IRCommandUriSegment[] {
  const byWireName = new Map<string, string>();
  for (const [index, parameter] of operation.pathParameters.entries()) {
    const projected = parameters.find(
      (candidate) =>
        candidate.source.kind === "path" &&
        serializeId(candidate.source.parameter) === serializeId(parameter.id),
    );
    byWireName.set(parameter.wireName, projected?.name ?? identifier(parameter.name));
    void index;
  }

  const segments: IRCommandUriSegment[] = [];
  const pattern = /\{([^{}]*)\}/g;
  let cursor = 0;

  for (let match = pattern.exec(operation.pathTemplate); match !== null; match = pattern.exec(operation.pathTemplate)) {
    if (match.index > cursor) {
      segments.push({ kind: "literal", text: operation.pathTemplate.slice(cursor, match.index) });
    }
    const wireName = match[1] ?? "";
    const parameter = byWireName.get(wireName);
    if (parameter === undefined) {
      // An unbound placeholder would otherwise reach the generator as a literal and
      // ship as part of the URI.
      pass.report(
        "warning",
        "unbound-path-placeholder",
        `Operation '${operation.name}' has path placeholder '{${wireName}}' with no matching ` +
          "path parameter. It is emitted literally.",
      );
      segments.push({ kind: "literal", text: match[0] });
    } else {
      segments.push({ kind: "parameter", parameter });
    }
    cursor = match.index + match[0].length;
  }

  if (cursor < operation.pathTemplate.length) {
    segments.push({ kind: "literal", text: operation.pathTemplate.slice(cursor) });
  }
  return segments;
}

// ─── Responses ──────────────────────────────────────────────────────────

/**
 * One response per declaration, error responses included.
 *
 * Every status code is kept rather than collapsing to the first success: which error
 * model to deserialize is a `status -> type` decision the runtime makes, and it needs
 * the whole table.
 */
function toCommandResponse(response: IROperation["responses"][number]): IRCommandResponse {
  return {
    statusCodes: [response.statusCode],
    ...(response.type !== undefined ? { type: response.type } : {}),
    ...(response.contentType !== undefined ? { contentType: response.contentType } : {}),
    ...(response.multipart !== undefined ? { multipart: response.multipart } : {}),
    ...(response.headers !== undefined ? { headers: response.headers } : {}),
    isError: response.isError,
    ...(response.docs !== undefined ? { docs: response.docs } : {}),
  };
}

// ─── Pagination ─────────────────────────────────────────────────────────

/**
 * Resolve declared paging roles into property references.
 *
 * `IRPageableSemantics` records paths as *wire* segments, which leaves the generator
 * PascalCasing each one and hoping it matches an emitted member — explicitly a
 * heuristic, and a fragile one now that flattening renames members. Resolving here
 * through each role's `sourcePath` property ids makes the reference exact, the same
 * way a `FlattenedMember`'s is.
 *
 * A declared next link wins. Otherwise a declared continuation token is resolved at
 * both ends — the response property carrying it and the command parameter sending it
 * back — so the generator only wires the two together.
 */
function buildPagination(
  pass: PassContext,
  operation: IROperation,
  parameters: readonly IRCommandParameter[],
): IRCommandPagination | undefined {
  const pageable = operation.semantics?.pageable;
  if (pageable === undefined) return undefined;

  const envelope = responseModel(pass, operation);
  if (envelope === undefined) {
    pass.report(
      "warning",
      "paging-response-unresolved",
      `Operation '${operation.name}' is pageable, but its success response is not a model. ` +
        "Pagination is omitted; the command renders as a plain call.",
    );
    return undefined;
  }

  const items = resolveSourcePath(pass, envelope, pageable.output.pageItems);
  if (items === undefined) {
    pass.report(
      "warning",
      "paging-binding-unresolved",
      `Operation '${operation.name}' declares page items by a path that does not resolve to ` +
        `properties of '${envelope.name}'. Pagination is omitted; its wiring requires customization.`,
    );
    return undefined;
  }

  const nextLink =
    pageable.output.nextLink !== undefined
      ? resolveSourcePath(pass, envelope, pageable.output.nextLink)
      : undefined;
  if (pageable.output.nextLink !== undefined && nextLink === undefined) {
    pass.report(
      "warning",
      "paging-binding-unresolved",
      `Operation '${operation.name}' declares a continuation link by a path that does not ` +
        `resolve to properties of '${envelope.name}'. Pagination is omitted.`,
    );
    return undefined;
  }

  const continuationToken =
    nextLink === undefined ? buildContinuationToken(pass, operation, envelope, parameters) : undefined;

  return {
    itemType: pageable.itemType,
    items,
    ...(nextLink !== undefined ? { nextLink } : {}),
    nextLinkVerb: pageable.sdk.nextLinkVerb,
    ...(continuationToken !== undefined ? { continuationToken } : {}),
  };
}

/**
 * Pair the response's continuation token with the request parameter that sends it back.
 *
 * Either end failing keeps the pagination, items only: the command still writes the
 * first page's items, as it did before tokens were followed, rather than degrading
 * to the envelope. Only a body-bound token resolves; a header-bound one never reaches
 * the processor's response model.
 */
function buildContinuationToken(
  pass: PassContext,
  operation: IROperation,
  envelope: IRModel,
  parameters: readonly IRCommandParameter[],
): IRCommandContinuationToken | undefined {
  const pageable = operation.semantics?.pageable;
  const output = pageable?.output.continuationToken;
  if (output === undefined) return undefined;

  const response = resolveSourcePath(pass, envelope, output);
  const parameter = continuationParameter(pageable?.input.continuationToken, parameters);
  if (response === undefined || parameter === undefined) {
    const unresolved =
      response === undefined
        ? `its response token does not resolve to a body property of '${envelope.name}'`
        : "its request token does not resolve to a string query or header parameter";
    pass.report(
      "warning",
      "paging-continuation-unresolved",
      `Operation '${operation.name}' declares a continuation token, but ${unresolved}. ` +
        "Only the first page is written; following the token requires customization.",
    );
    return undefined;
  }
  return { response, parameter: parameter.name };
}

/** The command parameter projected from the request token's query or header binding. */
function continuationParameter(
  input: IRPagingProperty | undefined,
  parameters: readonly IRCommandParameter[],
): IRCommandParameter | undefined {
  for (const binding of input?.bindings ?? []) {
    if (binding.parameter === undefined) continue;
    if (binding.location !== "query" && binding.location !== "header") continue;
    const match = parameters.find(
      (candidate) =>
        (candidate.source.kind === "query" || candidate.source.kind === "header") &&
        idEquals(candidate.source.parameter, binding.parameter!),
    );
    // The generated setter assigns the token as text.
    if (match !== undefined && match.type.kind === "primitive" && match.type.name === "string") {
      return match;
    }
  }
  return undefined;
}

/** The model behind an operation's first typed success response. */
function responseModel(pass: PassContext, operation: IROperation): IRModel | undefined {
  for (const response of operation.responses) {
    if (response.isError || response.type === undefined) continue;
    const model = modelOf(pass, response.type);
    if (model !== undefined) return model;
  }
  return undefined;
}

function modelOf(pass: PassContext, type: IRTypeRef): IRModel | undefined {
  return type.kind === "model" ? pass.index.model(type.id) : undefined;
}

/**
 * Walk a paging role's declared source path to the property it names, through the
 * containers on the way.
 *
 * Resolved by property id, not by binding wire path: a wire path is spelled in its
 * content type's names (`@Xml.name`, `@encodedName`), while a model property records
 * only one `wireName`, so an XML page would never match. Only a role bound in the
 * response body names a model property; a header-bound role resolves to nothing.
 * Leading segments that are not properties of the envelope are the source wrappers
 * around it (an `@body` property), which the response type has already unwrapped.
 */
function resolveSourcePath(
  pass: PassContext,
  envelope: IRModel,
  property: IRPagingProperty,
): IRPropertyRef | undefined {
  const bindings = property.bindings.filter((binding) => binding.response !== undefined);
  if (bindings.length === 0 || bindings.some((binding) => binding.location !== "body")) {
    return undefined;
  }

  const segments = property.sourcePath.map((segment) => segment.id);
  const start = segments.findIndex((segment) =>
    envelope.properties.some((candidate) => idEquals(candidate.id, segment)),
  );
  if (start < 0) return undefined;

  const hops: IRId[] = [];
  let current: IRModel | undefined = envelope;
  for (const segment of segments.slice(start)) {
    if (current === undefined) return undefined;
    const match: IRModel["properties"][number] | undefined = current.properties.find(
      (candidate) => idEquals(candidate.id, segment),
    );
    if (match === undefined) return undefined;
    hops.push(match.id);
    current = nested(pass, match.type);
  }
  const leaf = hops.pop();
  return leaf !== undefined ? { property: leaf, via: hops } : undefined;
}

/** The model a property's type leads into, following an array's element type. */
function nested(pass: PassContext, type: IRTypeRef): IRModel | undefined {
  if (type.kind === "model") return pass.index.model(type.id);
  if (type.kind === "array") return nested(pass, type.element);
  return undefined;
}

// ─── Naming ─────────────────────────────────────────────────────────────

/** PascalCase a spec name, splitting on the usual separators and case boundaries. */
function pascal(value: string): string {
  return deconstruct(value).map(capitalize).join("");
}

/** A C#-safe identifier: PascalCase, no illegal characters, never leading a digit. */
function identifier(value: string): string {
  const pascalCased = pascal(value).replace(/[^A-Za-z0-9_]/g, "_");
  return /^[0-9]/.test(pascalCased) ? `_${pascalCased}` : pascalCased || "_";
}

function deconstruct(identifierText: string): string[] {
  return identifierText
    .replace(/([a-z0-9])([A-Z])/g, "$1 $2")
    .split(/[^A-Za-z0-9]+|\s+/)
    .filter((part) => part.length > 0);
}

function capitalize(word: string): string {
  return word.length === 0 ? word : word[0]!.toUpperCase() + word.slice(1);
}
