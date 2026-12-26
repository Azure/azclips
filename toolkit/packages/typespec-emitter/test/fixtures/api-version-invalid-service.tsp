import "@typespec/http";
import "@azure-tools/typespec-client-generator-core";

using TypeSpec.Http;
using Azure.ClientGenerator.Core;

@service
@server("https://example.test", "Test endpoint")
namespace InvalidVersions;

@route("/dynamic")
@get
op dynamic(@query("api-version") revision: string): string;

@route("/multiple")
@get
op multiple(@query("api-version") revision: "2020-01-01" | "2021-01-01"): string;

@route("/empty")
@get
op empty(@query("api-version") revision: ""): string;

@route("/conflicting")
@get
op conflicting(
  @query("api-version") revision: "2020-01-01",
  @apiVersion
  @header("x-ms-version") headerVersion: "2021-01-01",
): string;
