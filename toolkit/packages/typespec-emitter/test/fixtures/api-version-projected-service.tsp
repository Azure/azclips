import "@typespec/http";
import "@typespec/versioning";

using TypeSpec.Http;
using TypeSpec.Versioning;

@service
@server("https://example.test", "Test endpoint")
@versioned(Versions)
namespace ProjectedVersions;

enum Versions {
  v1: "2024-01-01",
  v2: "2025-01-01",
}

@route("/widgets")
interface Widgets {
  @get
  @route("/health")
  health(@query version?: string, @header("x-trace") trace?: string): string;

  @get
  projected(@query("api-version") revision: Versions): string;

  @get
  @route("/compatible-union")
  compatibleUnion(
    @query("api-version") apiVersion: "2024-01-01" | "2025-01-01",
  ): string;

  @get
  @route("/compatible-string")
  compatibleString(@query("api-version") apiVersion: string): string;

  @get
  @route("/fixed")
  fixed(@query("api-version") revision: "2021-01-01"): string;

  @get
  @route("/header")
  header(
    @header("x-ms-version") apiVersion: Versions,
    @query filter?: string,
  ): string;
}
