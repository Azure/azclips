# View Telemetry Locally with Jaeger

This guide goes through the setup needed to emit development telemetry to the
local Jaeger sink. Whether you're monitoring telemetry properties or observing
performance, you can run a command locally and view the traces and spans of a
Debug build in real time.

## Prerequisites

- [Install Podman Desktop](https://podman-desktop.io/docs/installation) and complete onboarding.
- Install the Podman-native [podman-compose provider](https://github.com/containers/podman-compose#installation).
- See [Running Compose files](https://podman-desktop.io/docs/compose/running-compose) for Compose usage and the Desktop Containers view.

## 1. Start Jaeger

From the repository root, start the Jaeger stack:

```text
podman compose -f tools/observability/docker-compose.yml up -d
```

Then open the Jaeger UI at http://localhost:16686. It looks like this:

![Jaeger UI search page](images/telemetry/jaeger-search.png)

## 2. Send traces locally

First, build the solution in Debug:

```text
dotnet build azclips.slnx
```

Next, run a command with the Debug build. For example, from the repository root:

**CLI**

```text
./artifacts/Debug/Core.Cli/az.exe group list
```

**PowerShell**

```powershell
Import-Module ./src/PS/Accounts/Accounts.psd1
Import-Module ./src/PS/Resources/Resources.psd1
Get-AzResourceGroup
```

Go back to Jaeger at http://localhost:16686, select the service, and click
**Find Traces**.

> TIP: After running another command, click **Find Traces** again to load its trace.
> Refreshing the page (F5 or Ctrl+R) doesn't show it.

![Jaeger search results listing traces](images/telemetry/jaeger-traces.png)

Expand a trace to see all the spans the command emitted during its lifetime:

- **Telemetry properties:** almost all properties are bubbled up to the `Root`
  span. Check this span when adding or updating telemetry properties.
- **Performance:** each span records the execution time of the region it
  encloses. Use span durations to measure the performance of a unit of work. These all add up to the execution time a user experiences when running a command.

![Expanded trace showing spans and their durations](images/telemetry/jaeger-trace-spans.png)

> NOTE: By default, a Debug build emits telemetry both locally and to the dogfood
> environment, which results in some items being redacted. To show all spans and
> properties, including sensitive properties, set the `AZCLIPS_TELEMETRY_TARGET`
> environment variable to `local`, then start the CLI or PowerShell session from
> that terminal:
>
> | Shell | Command |
> |---|---|
> | Bash/zsh | `export AZCLIPS_TELEMETRY_TARGET=local` |
> | PowerShell | `$env:AZCLIPS_TELEMETRY_TARGET = 'local'` |
>
> ![Trace with all properties shown when the target is local](images/telemetry/jaeger-local-target.png)

## 3. Stop Jaeger

When you're done, stop and remove the Jaeger stack from the repository root:

```text
podman compose -f tools/observability/docker-compose.yml down
```

