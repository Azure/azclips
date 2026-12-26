import "@typespec/http";
import "@typespec/versioning";

using TypeSpec.Http;
using TypeSpec.Versioning;

@service
@server("https://example.test", "Test endpoint")
@versioned(Versions)
namespace IncompatibleVersions;

enum Versions {
  v1: "2024-01-01",
  v2: "2025-01-01",
}

@get
@route("/incompatible-union")
op incompatibleUnion(
  @query("api-version") apiVersion: "2020-01-01" | "2021-01-01",
): string;
