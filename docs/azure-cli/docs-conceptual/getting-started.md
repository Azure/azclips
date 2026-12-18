---
title: Get started with Next-Generation Azure CLI (Public preview)
description: Install and sign in to Next-Generation Azure CLI, verify your active profile, and learn about supported environments, coexistence, and feedback during public preview.
---

# Get started with Next-Generation Azure CLI (Public preview)

Next-Generation Azure CLI & Azure PowerShell provides command-line and PowerShell experiences
for managing Azure, with shared authentication, profiles, and configuration. This article helps
you start using the CLI public preview. The preview doesn't yet cover every classic command
or workflow.

## Install and verify the preview

Follow the [installation overview](./install-overview.md) to choose a package for your operating
system. The CLI is self-contained and doesn't require the .NET SDK.

The installer downloads release assets from GitHub without requiring GitHub CLI (`gh`) sign-in.
Installing the preview doesn't sign you in to Azure.

The installer doesn't change `PATH`. Before using the examples below, follow the installation
overview to put the preview on `PATH` for the current session, or invoke its `az` executable by
full path. Confirm which executable is active:

```bash
# Bash / Zsh
command -v az
az version
az --help
```

```powershell
# PowerShell
Get-Command az -CommandType Application | Select-Object Source
az version
az --help
```

At the default install location, the preview executable is
`~/.local/share/azcli/az` on Linux and macOS, or
`%LOCALAPPDATA%\Programs\azcli\az.exe` on Windows.

## Find command help

Use `az --help` to list installed command groups, or append `--help` to a group or
command to read its full help. Help doesn't execute the resource command or require
its mandatory parameters.

To print only selected terminal sections, add separate assignments immediately after long
`--help`. These examples work in PowerShell and Bash:

```powershell
az vm create --help output=terminal sections=examples,arguments
az vm create --help sections=examples
az vm --help sections=commands,subgroups
az --help sections=groups
```

| Topic | Available sections |
| --- | --- |
| Root | `groups` |
| Group | `group`, `subgroups`, `commands`, `global-arguments` |
| Command | `command`, `arguments`, `global-arguments`, `examples` |

`command` and `group` select the topic's name and summary. `arguments` includes all
command parameter groups; `global-arguments` selects shared flags separately.
Selected sections with content retain their headings and appear in normal document
order, regardless of list order. No other sections are added. A supported but empty
section prints an explanation naming the command or group and succeeds. A section
that doesn't apply produces a usage error listing the available sections. Both
messages include a command to view full terminal help, overriding any online
preference. Full, unfiltered help keeps its existing layout and empty markers.
A runnable group root resolves as a command first.

Keys and values are case-insensitive. Don't put spaces around `=` or commas, repeat
keys or sections, or leave values empty. Another option ends the assignment block;
assignments can't resume after it. Help accepts `output=terminal` or `output=online`;
the output assignment is optional. Global `--output` formats command results, not help.

Bare aliases such as `-h` and `az help <path>` request full help and follow your
destination preference, but don't accept assignments. Use long `--help`, not
`--help=terminal` or `--help=online`, for composable help.

### Open online help

```powershell
az vm create --help output=online
az config set --key clients.cli.help.output --value online
az vm create --help
az vm create --help output=terminal sections=examples
```

An explicit help output overrides `clients.cli.help.output`, which defaults to
`terminal`. The preference also applies to explicit aliases such as `-h`. Bare
invocation (`az`), bare-group help (`az vm`), and automatic error help remain in
the terminal regardless of the preference.

Online help opens the resolved topic's authored HTTPS URL with the operating
system's default URL handler. After a successful handoff, the CLI prints
`Opening online help for '<invocation>' at <URL>.` in plain text. This doesn't confirm that a browser
opened or the page loaded, or identify the browser chosen by the OS.
Redirecting stdout doesn't suppress an online request.
On Linux/macOS, the CLI checks for an immediate opener failure for up to 500 ms
without waiting for the browser to close. Later browser or page-load failures
cannot be detected.
If sections are supplied with an effective online destination, the CLI explains
that section filtering is not supported online and opens the full topic. Use
`output=terminal` to select terminal sections instead.

Commands or groups without an online URL are named in an explanation and fall
back to terminal help, as does root help.
An invalid URL or failed browser handoff produces an error with a terminal-help
hint. Authored URLs must be well-formed; malformed text isn't silently repaired.
Preference writes accept only `terminal` or `online`, not JSON `null`; delete the
override to restore the default. Invalid stored preference values surface only when explicit help needs the
preference; `--help output=terminal` bypasses it. Reset the preference with:

```powershell
az config delete --key clients.cli.help.output
```

## Authentication

For an initial interactive sign-in, specify an Azure subscription that you can access.
Replace the placeholders with your tenant and subscription IDs:

```bash
az login --tenant-id <tenant-id> --subscription-id <subscription-id>
az profile show --active
az group list
```

`az group list` is a read-only check; an empty result is valid if the subscription has no
resource groups. On a lean installation, the command requires the Resources extension. See
[install CLI extensions](./install-cli-extensions.md), or use the full package.

If a browser isn't available, use device code sign-in:

```bash
az login --tenant-id <tenant-id> --subscription-id <subscription-id> --use-device-code
```

The preview implements the following authentication methods:

| Method | CLI options |
| --- | --- |
| Interactive user | `az login` with `--subscription-id`; optionally specify `--tenant-id`. |
| Device code | Add `--use-device-code` to user sign-in. |
| Managed identity | `--identity` with `--subscription-id`; select a user-assigned identity with `--client-id`, `--object-id`, or `--resource-id`. Requires an environment that exposes the identity. |
| Service principal with a client secret | `--client-id`, `--client-secret`, `--tenant-id`, and `--subscription-id`. |
| Service principal with workload identity federation (OIDC) | `--service-principal`, `--federated-token`, `--client-id`, `--tenant-id`, and `--subscription-id`. Requires a configured federated credential. |

Use `az login --help` for the options in your installed build. Don't assume every classic
authentication option is available. Avoid putting secrets in scripts, shell history, or feedback.

### Shared profiles and configuration

Sign-in saves and activates a profile. Without `--out-profile`, sign-in uses the reserved
`default` profile. To keep multiple contexts, see [manage sign-in profiles](./profile-base-login.md).

The two preview surfaces share profiles and authentication state when run as the same operating
system user with the same state directory. This isn't shared sign-in with classic Azure CLI or
classic Azure PowerShell; sign in to the preview separately.

By default, configuration (`config.json`), profiles (`profiles.json`), the active profile pointer,
and authentication cache files use `~/.azclips` (`$HOME\.azclips` on Windows). The environment
variable `AZCLIPS_HOME` overrides this root. See [configuration management](./config.md) for
settings and precedence.

## Coexistence with classic tools

The preview CLI installs separately from classic Azure CLI. Adding the preview directory to
`PATH` makes `az` resolve to the preview instead of the classic executable. Use a session-only
`PATH` change or a full executable path while evaluating it; existing scripts use whichever
`az` their environment resolves.

To switch between the classic Azure CLI and the preview build within the same session, see
[Switch between the classic Azure CLI and the preview build](./switch-cli-versions.md).

## Supported environments

CLI release archives are provided for Windows, Linux (glibc and musl), and macOS on x64 and
Arm64. See the [supported platform table](./install-overview.md#supported-platforms) to select
the matching archive.

Use Bash or Zsh on Linux/macOS, or PowerShell 7 or later on Windows for the documented installer
commands. The separate [PowerShell preview modules](../../azure-powershell/docs-conceptual/getting-started.md)
require PowerShell 7.6 or later; that module requirement doesn't apply to the CLI executable.

## Table output width

Interactive `--output table` shares available width across long columns and truncates
values with `...`. It preserves full column headers and enough space for each
value's first visible character plus the truncation marker, unless the full value
requires less space. This normally requires four display cells, or five when a
value starts with a double-width character such as a CJK character or emoji.
If these minimums cannot fit, the table exceeds the terminal width and may wrap
rather than silently removing columns. Use `--query` to select fewer columns.
Redirected table output is not constrained to the terminal width.

## Automation support

Service principal and managed identity sign-in can be used for non-interactive scenarios when
their credentials or identity environment are available. Confirm that your installed preview
supports every command, parameter, and output shape your script needs before using it in automation.
Federated tokens are short-lived and must be refreshed by the issuing identity provider.

## Logging issues and providing feedback

Your feedback helps improve the public preview.

If you encounter an issue:

1. Verify that you're using a supported operating system and shell.
1. Reproduce the issue, if possible.
1. Collect any relevant error messages or command output.
1. Search [existing issues][01], then use the appropriate bug report, feature request, or feedback
   template in the GitHub repository. Submitting an issue requires a GitHub account.

When reporting an issue, include:

- Operating system
- Shell (PowerShell, Bash, or Zsh)
- Next-Generation Azure CLI version (`az version`) and the active executable path
- Classic Azure CLI or Azure PowerShell version, if relevant to a coexistence problem
- Steps to reproduce the problem
- Expected behavior
- Actual behavior
- Any relevant error messages

Remove secrets, tokens, usernames, subscription IDs, tenant IDs, and other sensitive information
from commands, output, logs, and screenshots before submitting.

## Known preview limitations

During the public preview, you should expect some limitations:

- Not all Azure CLI and Azure PowerShell scenarios are available.
- Optional [AI-based error recovery](./ai-based-error-recovery.md) can produce incomplete or
  inaccurate suggestions. Review suggestions before running commands.
- Feature availability may change between preview releases.
- In Zsh, the `-?` and `--?` help aliases fail with `zsh: no matches found` unless you quote them
  (`'-?'`, `'--?'`), because Zsh treats an unquoted `?` as a wildcard. Use `-h` or `--help` instead.

<!-- link references -->

[01]: https://github.com/Azure/azclips/issues
