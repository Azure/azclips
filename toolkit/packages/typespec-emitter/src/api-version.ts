import { getTypeName } from "@typespec/compiler";
import {
  getIsApiVersion,
  isApiVersion,
  type SdkHeaderParameter,
  type SdkHttpOperation,
  type SdkQueryParameter,
} from "@azure-tools/typespec-client-generator-core";
import type { IRApiVersionStamp } from "@azure-client-engine/ir";

import type { BuildContext } from "./context.js";
import { reportDiagnostic } from "./lib.js";

export type ApiVersionParameter = SdkQueryParameter | SdkHeaderParameter;

export function apiVersionParameters(
  ctx: BuildContext,
  operation: SdkHttpOperation,
): ApiVersionParameter[] {
  return operation.parameters.filter((parameter): parameter is ApiVersionParameter => {
    if (parameter.kind !== "query" && parameter.kind !== "header") return false;
    if (parameter.__raw && getIsApiVersion(ctx.sdkContext, parameter.__raw) === false) return false;
    return parameter.isApiVersionParam ||
      (parameter.__raw !== undefined && isApiVersion(ctx.sdkContext, parameter.__raw)) ||
      (parameter.kind === "query" && parameter.serializedName === "api-version");
  });
}

type ApiVersionResolution = {
  stamp: IRApiVersionStamp;
  parameter?: ApiVersionParameter;
};

/** An unresolved binding is diagnosed and its operation must not be emitted. */
export function resolveOperationApiVersion(
  ctx: BuildContext,
  operation: SdkHttpOperation,
  sourceDefault: IRApiVersionStamp,
): ApiVersionResolution | undefined {
  const parameters = apiVersionParameters(ctx, operation);
  const rawOperation = operation.__raw.operation;
  if (parameters.length > 1) {
    reportDiagnostic(ctx.program, {
      code: "ambiguous-api-version",
      format: {
        operation: getTypeName(rawOperation),
        bindings: parameters.map((parameter) => `${parameter.kind}:${parameter.serializedName}`).join(", "),
      },
      target: rawOperation,
    });
    return undefined;
  }

  const parameter = parameters[0];
  if (!parameter) return { stamp: { ...sourceDefault, value: "unknown" } };

  // The instantiated raw property retains generic-spread literals even when
  // TCGC normalizes a client-level parameter for version projection.
  const rawType = parameter.__raw?.type;
  const fixedValue = rawType?.kind === "String" ? rawType.value :
    parameter.type.kind === "constant" && typeof parameter.type.value === "string"
      ? parameter.type.value : undefined;
  const recognized = parameter.isApiVersionParam ||
    (parameter.__raw !== undefined && isApiVersion(ctx.sdkContext, parameter.__raw));
  const value = fixedValue ?? (recognized ? sourceDefault.value : undefined);
  if (value === undefined || value.trim().length === 0 || value === "unknown") {
    reportDiagnostic(ctx.program, {
      code: "missing-api-version",
      format: {
        operation: getTypeName(rawOperation),
        binding: `${parameter.kind}:${parameter.serializedName}`,
      },
      target: parameter.__raw ?? rawOperation,
    });
    return undefined;
  }

  return {
    stamp: {
      value,
      location: parameter.kind,
      parameterName: parameter.serializedName,
    },
    parameter,
  };
}
