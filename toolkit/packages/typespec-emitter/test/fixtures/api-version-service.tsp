import "@typespec/http";

using TypeSpec.Http;

@service
@server("https://example.test", "Test endpoint")
namespace OperationVersions;

model FixedVersion<V extends string> {
  @query("api-version") selectedVersion: V;
}

@route("/widgets")
interface Widgets {
  @get
  read(
    ...FixedVersion<"2020-01-01">,
    @query filter?: string,
    @header("x-trace") trace?: string,
  ): string;

  @post
  restart(
    ...FixedVersion<"2022-01-01">,
    @body body: { version: string },
  ): string;

  @get
  @route("/unversioned")
  health(@query version?: string): string;
}

namespace Nested.Deep {
  @get
  @route("/nested/{id}")
  op read(
    @path id: string,
    ...FixedVersion<"2023-01-01">,
  ): string;
}
