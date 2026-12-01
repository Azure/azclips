# Local Observability Stack

A one-command local trace backend (Jaeger) for viewing traces/spans from
Debug-build `az` and PowerShell runs in real time, instead of remote Aria.

## Start / stop

```bash
# from the repo root
docker compose -f tools/observability/docker-compose.yml up -d
docker compose -f tools/observability/docker-compose.yml down
```

Open the UI at http://localhost:16686.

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

> In `both` mode the CLI, TUI and Agent buffer spans to disk and replay them after each command
> exits, so local traces appear within the per-command replay cadence (near-real-time). In `local`
> mode they skip the disk and export straight to Jaeger. PowerShell exports inline (immediate).

## Local mode is unfiltered

With `AZCLIPS_TELEMETRY_TARGET=local`, Jaeger is the only destination, so a Debug build switches
the telemetry privacy rules off. Jaeger then shows every span, every tag (including `url.full`),
status descriptions, exception messages and stack traces, and real parameter values in
`commandParameters`. Telemetry recorded through `TelemetryLayers.Agent` keeps its own allowlists,
but the CLI's own spans for `az agent` commands and AI recovery don't. Secret values such as
`--password` appear in Jaeger. Take care when screen sharing or recording.

- The default `both` mode and `remote` mode stay filtered. Release builds never bypass the rules.
- The CLI, TUI and Agent send local-mode telemetry straight to Jaeger and write no trace files.
  Start Jaeger first: if nothing listens on the OTLP port, the command's telemetry is dropped.
  Run the CLI with `--debug` to see `Local telemetry collector isn't reachable at localhost:4317;
  telemetry from this command was dropped.` (the address follows `AZCLIPS_OTLP_PORT` when it's
  set). The TUI checks once when it starts and drops its spans silently if Jaeger isn't running.
- Earlier builds of this feature kept local-mode traces in `~/.azclips/traces-local`. Nothing
  reads that folder now, so you can delete it.
- The mode is read once per process. In PowerShell, set the variable before `Import-Module`, and
  start a new session to change it.
- .NET still replaces query-string values in `url.full` with `*`. To see them too, set
  `DOTNET_SYSTEM_NET_HTTP_DISABLEURIREDACTION=1` before starting `az` or PowerShell.

## Overriding ports

Two host ports can be overridden if they're already in use:

| Variable | Default | What it changes |
|---|---|---|
| `AZCLIPS_OTLP_PORT` | `4317` | The gRPC port the app exports to **and** the stack publishes — one var drives both sides so they can't drift. |
| `AZCLIPS_JAEGER_UI_PORT` | `16686` | The host port the rebranded UI is served on. |

```bash
export AZCLIPS_OTLP_PORT=14317
export AZCLIPS_JAEGER_UI_PORT=26686
docker compose -f tools/observability/docker-compose.yml up -d
az group list                 # app exports to http://localhost:14317
# then open the UI at http://localhost:26686
```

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

then restart the `ui` service (`docker compose ... up -d`). No rebuild needed —
the file is served live from the mounted `branding/` folder. `logo.svg` currently
holds the Azure logo; replace that file to use a different mark. To adjust the
wordmark or styling, edit the `sub_filter` rule in `nginx.conf`.

## Manual validation

1. `docker compose -f tools/observability/docker-compose.yml up -d`
2. Confirm readiness: `docker compose -f tools/observability/docker-compose.yml ps` shows `healthy`.
3. Run a Debug-build command, e.g. `az group list`.
4. Open http://localhost:16686, pick the service, and confirm the trace/spans appear.
5. Set `AZCLIPS_TELEMETRY_TARGET=remote`, re-run, and confirm the trace does **not** appear locally.
6. Set `AZCLIPS_TELEMETRY_TARGET=local`, re-run `az group list`, and confirm the HTTP span shows
   `url.full`.
7. Run a command that fails, for example `az group show --name azclips-does-not-exist`, and confirm
   the root span shows the error as its status description and the real value
   `azclips-does-not-exist` in `commandParameters`. Failures that record an exception event also
   show `exception.message` and `exception.stacktrace`.
8. Confirm nothing new appeared in `~/.azclips/traces`: local mode writes no trace files.
9. In a new PowerShell session, set `$env:AZCLIPS_TELEMETRY_TARGET = 'local'` before
   `Import-Module`, run a cmdlet, and confirm its trace is unfiltered too.
10. Stop the stack (`docker compose -f tools/observability/docker-compose.yml down`), run
    `az group list --debug` with `AZCLIPS_TELEMETRY_TARGET=local`, and confirm the debug output says
    the local telemetry collector isn't reachable. Nothing new appears in `~/.azclips/traces`.
