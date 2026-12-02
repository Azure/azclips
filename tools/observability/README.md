# Local Observability Stack

A one-command local trace backend (Jaeger) for viewing traces/spans from
Debug-build `az` and PowerShell runs in real time, instead of remote Aria.

## Prerequisites

Follow the upstream documentation rather than platform-specific setup commands:

- [Install Podman Desktop](https://podman-desktop.io/docs/installation) on Windows, macOS, or Linux, and complete Podman onboarding. On Windows and macOS, ensure your Podman machine is running.
- Install the Podman-native [podman-compose provider](https://github.com/containers/podman-compose#installation).
- See [Running Compose files](https://podman-desktop.io/docs/compose/running-compose) for Compose usage and the Desktop Containers view.

Docker Engine and Docker Desktop are not required. Some upstream Compose guides
also describe Docker tooling; use `podman-compose` here. If another provider is
selected, set `PODMAN_COMPOSE_PROVIDER` to `podman-compose` in your terminal
(see [environment variable syntax](#environment-variable-syntax) below and the
[Podman Compose reference](https://docs.podman.io/en/latest/markdown/podman-compose.1.html)).
The existing `docker-compose.yml` filename does not require Docker.

## Start / stop

From the repository root, start the stack:

```text
podman compose -f tools/observability/docker-compose.yml up -d
```

Open the UI at http://localhost:16686.
Podman Desktop also displays the containers in its Containers view.

To stop and remove the stack:

```text
podman compose -f tools/observability/docker-compose.yml down
```

These commands work in Bash/zsh, PowerShell, and Windows Command Prompt.

## Send traces locally

Build the solution in Debug, then select local-only telemetry in the terminal
where you will launch the built CLI, PowerShell session, or Agent:

```text
dotnet build azclips.slnx -c Debug
```

Set `AZCLIPS_TELEMETRY_TARGET` to `local` using the syntax for your shell below.
Start or restart the application from that terminal so it inherits the setting.
Run an operation, then open http://localhost:16686, select the service, and click
**Find Traces** to inspect activities/spans, durations, and tags. Make sure you
are running the Debug-built application, not an installed Release version.
Telemetry must be enabled (`telemetry.enabled` defaults to `true`).

### Environment variable syntax

Environment variable assignment is shell-specific, not OS-specific:

| Shell | Local-only telemetry |
|---|---|
| Bash/zsh | `export AZCLIPS_TELEMETRY_TARGET=local` |
| PowerShell (Windows, macOS, or Linux) | `$env:AZCLIPS_TELEMETRY_TARGET = 'local'` |
| Windows Command Prompt | `set "AZCLIPS_TELEMETRY_TARGET=local"` |

Use the same syntax with the appropriate name and value for
`PODMAN_COMPOSE_PROVIDER` and the port overrides below. Settings apply to the
current terminal and applications launched from it.

## How routing works

Telemetry direction is chosen by a hidden, developer-only switch:

- **Debug builds** default to **both** Local and Remote (traces go to Jaeger on
  `localhost:4317` **and** Aria simultaneously).
- **Release builds** default to **Remote only** (Aria / OneCollector).
- Override a Debug build with the environment variable `AZCLIPS_TELEMETRY_TARGET`,
  which accepts `local`, `remote`, or `both`. **Release builds ignore this variable
  entirely** — the suppression is deliberate and cannot be overridden at runtime.

This switch is intentionally **not** part of `az config` — it never appears in
`config get/list/set` or tab-completion. `telemetry.enabled` still controls
whether telemetry is emitted at all.

> CLI/TUI buffer spans to disk and replay them after each command exits, so local
> traces appear within the per-command replay cadence (near-real-time).
> PowerShell/Agent export inline (immediate).

## Overriding ports

Two host ports can be overridden if they're already in use:

| Variable | Default | What it changes |
|---|---|---|
| `AZCLIPS_OTLP_PORT` | `4317` | The gRPC port the app exports to **and** the stack publishes — one var drives both sides so they can't drift. |
| `AZCLIPS_JAEGER_UI_PORT` | `16686` | The host port the rebranded UI is served on. |

For example, set `AZCLIPS_OTLP_PORT` to `14317` and `AZCLIPS_JAEGER_UI_PORT`
to `26686` using your shell's syntax above, before starting both the stack and
the application. The app then exports to http://localhost:14317 and the UI opens
at http://localhost:26686.

Both default to their standard values and, like the telemetry switch, are
developer-only — they never appear in `az config`. The stack always talks to
`localhost`; the OTLP HTTP ingest port stays fixed at `4318`.

## Branding

The UI on `localhost:16686` is served through a small nginx reverse proxy (`ui`
service) that rebrands the stock Jaeger UI **without forking it**: it injects a
CSS overlay that swaps the logo and renames the top-left wordmark to **Azclips**.
Jaeger itself is unchanged and no longer publishes `16686` directly.

To change the logo, replace the SVG (or PNG) at:

```
tools/observability/branding/logo.svg
```

then restart the `ui` service (`podman compose ... up -d`). No rebuild needed —
the file is served live from the mounted `branding/` folder. `logo.svg` currently
holds the Azure logo; replace that file to use a different mark. To adjust the
wordmark or styling, edit the `sub_filter` rule in `nginx.conf`.

## Manual validation

1. `podman compose -f tools/observability/docker-compose.yml up -d`
2. Confirm readiness: `podman ps --filter name=azclips-jaeger` shows both containers as `healthy`. Open http://localhost:16686/api/services in a browser to check the API response; an empty `data` array is expected before any traces arrive.
3. Set `AZCLIPS_TELEMETRY_TARGET=local` in the application terminal and run a Debug-build command, e.g. `az group list`.
4. Open http://localhost:16686, pick the service, and confirm the trace/spans appear.
5. Set `AZCLIPS_TELEMETRY_TARGET=remote`, restart any long-running application, re-run, and confirm no **new** trace appears locally.
