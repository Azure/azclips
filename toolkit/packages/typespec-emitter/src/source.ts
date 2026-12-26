/**
 * IRSource construction.
 *
 * One IRSource per service namespace. The plan calls for a single source
 * per emit (multi-service is warned and only the first is emitted).
 *
 * Composition:
 *   - `id`           ← user-supplied `sourceId` option, or the service
 *                     namespace's FQN.
 *   - `entrypoint`   ← the program's main file path.
 *   - `apiVersion`   ← source metadata / version projection default, never a
 *                     literal borrowed from one operation. An unavailable
 *                     default remains "unknown" for source-schema compatibility.
 *   - `server`       ← reference to the shared definition built from
 *                     rootClient.clientInitialization's endpoint parameter.
 *   - `rootNamespace`← FQN split by '.'.
 */

import { NoTarget } from "@typespec/compiler";
import type { Namespace } from "@typespec/compiler";
import { getNamespaceFullName, getSourceLocation } from "@typespec/compiler";
import type {
  SdkClientType,
  SdkEndpointParameter,
  SdkHttpOperation,
} from "@azure-tools/typespec-client-generator-core";
import { getDefaultApiVersion } from "@azure-tools/typespec-client-generator-core";
import type {
  IRApiVersionStamp,
  IRServer,
  IRServerDefinition,
  IRSource,
} from "@azure-client-engine/ir";

import type { BuildContext } from "./context.js";
import { authFrom } from "./auth.js";
import { reportDiagnostic } from "./lib.js";
import { serverFrom } from "./server.js";
import { apiVersionParameters, type ApiVersionParameter } from "./api-version.js";

function rootClientOfPackage(
  ctx: BuildContext,
): SdkClientType<SdkHttpOperation> | undefined {
  const clients = ctx.sdkContext.sdkPackage.clients;
  return clients[0];
}

function findEndpointParameter(
  client: SdkClientType<SdkHttpOperation>,
): SdkEndpointParameter | undefined {
  const params = client.clientInitialization.parameters;
  for (const p of params) {
    if (p.kind === "endpoint") return p as SdkEndpointParameter;
  }
  return undefined;
}

function apiVersionValueFor(
  ctx: BuildContext,
  serviceNs: Namespace,
  fqn: string,
): string {
  const fromMetadata = ctx.sdkContext.sdkPackage.metadata.apiVersions?.get(fqn);
  if (fromMetadata !== undefined && fromMetadata.length > 0) return fromMetadata;
  const def = getDefaultApiVersion(ctx.sdkContext, serviceNs);
  if (def && def.value) return def.value;
  return "unknown";
}

/**
 * The source carries a default location only. Each operation resolves its own
 * binding, so differing locations and names are not source-wide conflicts.
 */
function apiVersionLocationFor(
  ctx: BuildContext,
): { location: "query" | "header"; parameterName: string } {
  const find = (client: SdkClientType<SdkHttpOperation>): ApiVersionParameter | undefined => {
    for (const method of client.methods) {
      if (method.isOverride) continue;
      const parameter = apiVersionParameters(ctx, method.operation)[0];
      if (parameter) return parameter;
    }
    for (const child of client.children ?? []) {
      const parameter = find(child);
      if (parameter) return parameter;
    }
    return undefined;
  };
  for (const client of ctx.sdkContext.sdkPackage.clients) {
    const parameter = find(client);
    if (parameter) return { location: parameter.kind, parameterName: parameter.serializedName };
  }
  return { location: "query", parameterName: "api-version" };
}

export type SourceContext = {
  source: IRSource;
  apiVersion: IRApiVersionStamp;
  server: IRServerDefinition;
};

export function buildSource(
  ctx: BuildContext,
  serviceNs: Namespace,
): SourceContext {
  const fqn = getNamespaceFullName(serviceNs);

  const apiVersionLoc = apiVersionLocationFor(ctx);
  const apiVersionValue = apiVersionValueFor(ctx, serviceNs, fqn);
  const apiVersion: IRApiVersionStamp = {
    value: apiVersionValue,
    location: apiVersionLoc.location,
    parameterName: apiVersionLoc.parameterName,
  };

  const rootClient = rootClientOfPackage(ctx);
  let server: IRServer | undefined;
  if (rootClient) {
    const endpointParam = findEndpointParameter(rootClient);
    if (endpointParam) {
      server = serverFrom(ctx, endpointParam.type);
    }
  }
  if (!server) {
    reportDiagnostic(ctx.program, {
      code: "cannot-resolve-endpoint",
      format: { source: fqn },
      target: NoTarget,
    });
    // Synthesize a placeholder so we can still emit the IR for inspection.
    server = { kind: "literal", url: "https://invalid.example/" };
  }

  // entrypoint: the file path where the service namespace is declared.
  // `program.projectRoot` is a *directory*, not the entry file, so we resolve
  // the actual .tsp file via the namespace's source location, falling back to
  // `<unknown>` if the location can't be determined (e.g. synthetic types).
  let entrypoint = "<unknown>";
  const path = getSourceLocation(serviceNs, { locateId: true })?.file?.path;
  if (path && path.length > 0) entrypoint = path;

  const rootNamespace = fqn.length === 0 ? [] : fqn.split(".");
  const definition: IRServerDefinition = {
    id: { module: ctx.options.sourceId, namespace: rootNamespace, name: "server" },
    endpoint: server,
  };

  const auth = authFrom(ctx, serviceNs);

  const source: IRSource = {
    id: ctx.options.sourceId,
    entrypoint,
    apiVersion,
    server: definition.id,
    rootNamespace,
    ...(auth !== undefined ? { auth } : {}),
  };
  return { source, apiVersion, server: definition };
}
