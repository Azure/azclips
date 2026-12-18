# Local Telemetry Observability

This guide goes through the setup needed to emit development telemetry to the
local Jaeger sink. Whether you're monitoring telemetry properties or observing
performance, you can run a command locally and view the traces and spans of a
Debug build in real time.

## Prerequisites

- [Install Podman Desktop](https://podman-desktop.io/docs/installation) and complete onboarding.
- Install the Podman-native [podman-compose provider](https://github.com/containers/podman-compose#installation).
- See [Running Compose files](https://podman-desktop.io/docs/compose/running-compose) for Compose usage and the Desktop Containers view.

## 1. Start Jaeger

From the repository root, start the Jaeger container:

```text
podman compose -f tools/observability/docker-compose.yml up -d
```

Then open the Jaeger UI at http://localhost:16686. The portal looks like the following

![alt text](image-1.png)

## 2. Send traces locally

First, build the solution in Debug:

```text
dotnet build azclips.slnx
```

Next, run a command locally with the Debug build, for example:
```
# CLI
az group list | ./artifacts/Debug/Core.Cli/az.exe group list

# Powershell
Import-Module ./src/PS/Accounts/Accounts.psd1
Import-Module ./src/PS/Resources/Resources.psd1
Get-AzResourceGroup
```


Go back to Jaeger at http://localhost:16686, select the service, and click
**Find Traces**. You can now observe all of the spans and telemetry properties
for that command.

![alt text](image-3.png)

With the trace expanded, you can observe all the spans the command execution emitted during its life time. 

By default almost all telemetry properties are bubbled up to the `Root` span, which should be observed when adding/updating telemetry properties

Each span records the execution time of that span's enclosed region, which should be used to observe the execution performance of the unit of work.

![alt text](image-4.png)

> **Pro tip:** After running another command, don't refresh the page (F5 or
> Ctrl+R) to see its trace. Click **Find Traces** again instead to load the
> latest traces.

> **Note:** By default, a Debug build emits telemetry both locally and to the
> dogfood environment, which results in some items being redacted. If you would
> like all spans and properties to be shown, including sensitive properties, set
> the `AZCLIPS_TELEMETRY_TARGET` environment variable to `local`:
>
> | Shell | Command |
> |---|---|
> | Bash/zsh | `export AZCLIPS_TELEMETRY_TARGET=local` |
> | PowerShell | `$env:AZCLIPS_TELEMETRY_TARGET = 'local'` |
>
> ![alt text](image-5.png)

## 3. Stop Jaeger

When you're done, stop and remove the Jaeger container from the repository root:

```text
podman compose -f tools/observability/docker-compose.yml down
```

