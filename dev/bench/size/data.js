window.BENCHMARK_DATA = {
  "lastUpdate": 1797383185415,
  "repoUrl": "https://github.com/Azure/azclips",
  "entries": {
    "Download size": [
      {
        "commit": {
          "author": {
            "email": "dlanguiller@microsoft.com",
            "name": "DanielMicrosoft",
            "username": "DanielMicrosoft"
          },
          "committer": {
            "email": "noreply@github.com",
            "name": "GitHub",
            "username": "web-flow"
          },
          "distinct": true,
          "id": "721060a8cff9ec1db348ea929d07636e69c1da80",
          "message": "{Docs} Configure preview promotion paths (#1596)\n\n**Related command**\n<!-- If applicable, provide the related command, for example: az vm\ncreate, az login, or Az.Compute. -->\n\nCLI and PowerShell preview documentation promotion.\n\n**Description**\n<!-- Why this PR? What changed? What is the user or maintainer impact?\n-->\n\nCloses Azure/CLIPS#1224.\n\n- Move the existing promotion paths into each product's sync config,\nincluding the PowerShell preview mapping file.\n- Read and validate nonempty, literal repo-relative paths before\ncontacting GitHub; use literal Git pathspecs when restoring content.\n- Preserve the current preview scope and document that config changes\ndefine promotion scope and require review.\n\n**Testing Guide**\n<!-- List validation commands or manual test steps. -->\n\n- `$r=Invoke-Pester -Path\n'.\\tests\\Cli.DocsSync.Tests\\CliDocsPromotion.Tests.ps1' -Output Normal\n-PassThru; if ($r.FailedCount -gt 0) { exit 1 }` — passed, 20 tests\nusing local Git fixtures and mocked GitHub calls.\n- `$r=Invoke-Pester -Path\n'.\\tests\\Cli.DocsSync.Tests\\Sync-AzClipsCliDocs.Tests.ps1','..\\azclips-backup\\tests\\Ps.DocsSync.Tests\\Sync-AzclipsPowerShellDocs.Tests.ps1'\n-Output Normal -PassThru; if ($r.FailedCount -gt 0) { exit 1 }` —\npassed, 106 tests.\n- `git diff --check` — passed.\n- No ADO promotion run was performed. A `dry-run` does not exercise\npromotion; a `create-pr` run can create real sync and promotion PRs and\nneeds coordinated review.\n- Full solution build was not run; changes are limited to PowerShell\nscripts, JSON configuration, tests, and documentation.\n\n**History Notes**\n<!--\nRelease notes are generated from PR metadata during stable release\npreparation.\n\nUse [Component Name] for customer-facing changes that should appear in\nrelease notes.\nUse {Component Name} for internal, test-only, docs-only, or\nrelease-process changes that should not appear in release notes.\n\nPR titles must not end with trailing punctuation or trailing spaces.\n\nIf one PR needs multiple release-note entries, or if the PR title is\nonly a summary, add notes below in this format:\n\n[Component Name] `az command`: Add customer-facing behavior\n[Component Name] BREAKING CHANGE: `az command`: Remove deprecated\nbehavior\n\nHistory note lines must not end with trailing punctuation or trailing\nspaces.\n\nCommon components: CLI, PowerShell, Agent, Auth, Packaging, DevOps,\nDocs.\nDelete this section only when no release note is needed.\n-->\n\n---\n\n- [x] The PR title starts with `[Component Name]` for customer-facing\nchanges or `{Component Name}` for non-customer-facing changes, and does\nnot end with trailing punctuation or spaces.\n- [ ] Customer-facing changes include a useful release note in the PR\ntitle or the **History Notes** section.\n- [x] I added or updated tests for behavior changes.\n- [x] I updated documentation when behavior, setup, support, or security\nguidance changed.\n\nCo-authored-by: Copilot <223556219+Copilot@users.noreply.github.com>",
          "timestamp": "2026-12-15T22:22:36Z",
          "tree_id": "19b28a3effea40db1e0a41580830417256830553",
          "url": "https://github.com/Azure/azclips/commit/721060a8cff9ec1db348ea929d07636e69c1da80"
        },
        "date": 1797383185415,
        "tool": "customSmallerIsBetter",
        "benches": [
          {
            "name": "Core linux-arm64",
            "value": 158629763,
            "unit": "bytes"
          },
          {
            "name": "Full linux-arm64",
            "value": 159290505,
            "unit": "bytes"
          },
          {
            "name": "Core linux-musl-arm64",
            "value": 158524453,
            "unit": "bytes"
          },
          {
            "name": "Full linux-musl-arm64",
            "value": 159191957,
            "unit": "bytes"
          },
          {
            "name": "Core linux-musl-x64",
            "value": 167330943,
            "unit": "bytes"
          },
          {
            "name": "Full linux-musl-x64",
            "value": 167996554,
            "unit": "bytes"
          },
          {
            "name": "Core linux-x64",
            "value": 162226188,
            "unit": "bytes"
          },
          {
            "name": "Full linux-x64",
            "value": 162879340,
            "unit": "bytes"
          },
          {
            "name": "Core macos-arm64",
            "value": 142409663,
            "unit": "bytes"
          },
          {
            "name": "Full macos-arm64",
            "value": 143075537,
            "unit": "bytes"
          },
          {
            "name": "Core macos-x86_64",
            "value": 161270647,
            "unit": "bytes"
          },
          {
            "name": "Full macos-x86_64",
            "value": 161937873,
            "unit": "bytes"
          },
          {
            "name": "Core win-arm64",
            "value": 152697068,
            "unit": "bytes"
          },
          {
            "name": "Full win-arm64",
            "value": 153388390,
            "unit": "bytes"
          },
          {
            "name": "Core win-x64",
            "value": 145507754,
            "unit": "bytes"
          },
          {
            "name": "Full win-x64",
            "value": 146181005,
            "unit": "bytes"
          }
        ]
      }
    ],
    "Size on disk": [
      {
        "commit": {
          "author": {
            "email": "dlanguiller@microsoft.com",
            "name": "DanielMicrosoft",
            "username": "DanielMicrosoft"
          },
          "committer": {
            "email": "noreply@github.com",
            "name": "GitHub",
            "username": "web-flow"
          },
          "distinct": true,
          "id": "721060a8cff9ec1db348ea929d07636e69c1da80",
          "message": "{Docs} Configure preview promotion paths (#1596)\n\n**Related command**\n<!-- If applicable, provide the related command, for example: az vm\ncreate, az login, or Az.Compute. -->\n\nCLI and PowerShell preview documentation promotion.\n\n**Description**\n<!-- Why this PR? What changed? What is the user or maintainer impact?\n-->\n\nCloses Azure/CLIPS#1224.\n\n- Move the existing promotion paths into each product's sync config,\nincluding the PowerShell preview mapping file.\n- Read and validate nonempty, literal repo-relative paths before\ncontacting GitHub; use literal Git pathspecs when restoring content.\n- Preserve the current preview scope and document that config changes\ndefine promotion scope and require review.\n\n**Testing Guide**\n<!-- List validation commands or manual test steps. -->\n\n- `$r=Invoke-Pester -Path\n'.\\tests\\Cli.DocsSync.Tests\\CliDocsPromotion.Tests.ps1' -Output Normal\n-PassThru; if ($r.FailedCount -gt 0) { exit 1 }` — passed, 20 tests\nusing local Git fixtures and mocked GitHub calls.\n- `$r=Invoke-Pester -Path\n'.\\tests\\Cli.DocsSync.Tests\\Sync-AzClipsCliDocs.Tests.ps1','..\\azclips-backup\\tests\\Ps.DocsSync.Tests\\Sync-AzclipsPowerShellDocs.Tests.ps1'\n-Output Normal -PassThru; if ($r.FailedCount -gt 0) { exit 1 }` —\npassed, 106 tests.\n- `git diff --check` — passed.\n- No ADO promotion run was performed. A `dry-run` does not exercise\npromotion; a `create-pr` run can create real sync and promotion PRs and\nneeds coordinated review.\n- Full solution build was not run; changes are limited to PowerShell\nscripts, JSON configuration, tests, and documentation.\n\n**History Notes**\n<!--\nRelease notes are generated from PR metadata during stable release\npreparation.\n\nUse [Component Name] for customer-facing changes that should appear in\nrelease notes.\nUse {Component Name} for internal, test-only, docs-only, or\nrelease-process changes that should not appear in release notes.\n\nPR titles must not end with trailing punctuation or trailing spaces.\n\nIf one PR needs multiple release-note entries, or if the PR title is\nonly a summary, add notes below in this format:\n\n[Component Name] `az command`: Add customer-facing behavior\n[Component Name] BREAKING CHANGE: `az command`: Remove deprecated\nbehavior\n\nHistory note lines must not end with trailing punctuation or trailing\nspaces.\n\nCommon components: CLI, PowerShell, Agent, Auth, Packaging, DevOps,\nDocs.\nDelete this section only when no release note is needed.\n-->\n\n---\n\n- [x] The PR title starts with `[Component Name]` for customer-facing\nchanges or `{Component Name}` for non-customer-facing changes, and does\nnot end with trailing punctuation or spaces.\n- [ ] Customer-facing changes include a useful release note in the PR\ntitle or the **History Notes** section.\n- [x] I added or updated tests for behavior changes.\n- [x] I updated documentation when behavior, setup, support, or security\nguidance changed.\n\nCo-authored-by: Copilot <223556219+Copilot@users.noreply.github.com>",
          "timestamp": "2026-12-15T22:22:36Z",
          "tree_id": "19b28a3effea40db1e0a41580830417256830553",
          "url": "https://github.com/Azure/azclips/commit/721060a8cff9ec1db348ea929d07636e69c1da80"
        },
        "date": 1797383185415,
        "tool": "customSmallerIsBetter",
        "benches": [
          {
            "name": "Core linux-arm64",
            "value": 385145772,
            "unit": "bytes"
          },
          {
            "name": "Full linux-arm64",
            "value": 387394206,
            "unit": "bytes"
          },
          {
            "name": "Core linux-musl-arm64",
            "value": 384734224,
            "unit": "bytes"
          },
          {
            "name": "Full linux-musl-arm64",
            "value": 386982658,
            "unit": "bytes"
          },
          {
            "name": "Core linux-musl-x64",
            "value": 416501996,
            "unit": "bytes"
          },
          {
            "name": "Full linux-musl-x64",
            "value": 418750430,
            "unit": "bytes"
          },
          {
            "name": "Core linux-x64",
            "value": 403223884,
            "unit": "bytes"
          },
          {
            "name": "Full linux-x64",
            "value": 405472318,
            "unit": "bytes"
          },
          {
            "name": "Core macos-arm64",
            "value": 337043711,
            "unit": "bytes"
          },
          {
            "name": "Full macos-arm64",
            "value": 339292145,
            "unit": "bytes"
          },
          {
            "name": "Core macos-x86_64",
            "value": 381704061,
            "unit": "bytes"
          },
          {
            "name": "Full macos-x86_64",
            "value": 383952495,
            "unit": "bytes"
          },
          {
            "name": "Core win-arm64",
            "value": 354116852,
            "unit": "bytes"
          },
          {
            "name": "Full win-arm64",
            "value": 356365286,
            "unit": "bytes"
          },
          {
            "name": "Core win-x64",
            "value": 372009958,
            "unit": "bytes"
          },
          {
            "name": "Full win-x64",
            "value": 374258392,
            "unit": "bytes"
          }
        ]
      }
    ],
    "Component size on disk": [
      {
        "commit": {
          "author": {
            "email": "dlanguiller@microsoft.com",
            "name": "DanielMicrosoft",
            "username": "DanielMicrosoft"
          },
          "committer": {
            "email": "noreply@github.com",
            "name": "GitHub",
            "username": "web-flow"
          },
          "distinct": true,
          "id": "721060a8cff9ec1db348ea929d07636e69c1da80",
          "message": "{Docs} Configure preview promotion paths (#1596)\n\n**Related command**\n<!-- If applicable, provide the related command, for example: az vm\ncreate, az login, or Az.Compute. -->\n\nCLI and PowerShell preview documentation promotion.\n\n**Description**\n<!-- Why this PR? What changed? What is the user or maintainer impact?\n-->\n\nCloses Azure/CLIPS#1224.\n\n- Move the existing promotion paths into each product's sync config,\nincluding the PowerShell preview mapping file.\n- Read and validate nonempty, literal repo-relative paths before\ncontacting GitHub; use literal Git pathspecs when restoring content.\n- Preserve the current preview scope and document that config changes\ndefine promotion scope and require review.\n\n**Testing Guide**\n<!-- List validation commands or manual test steps. -->\n\n- `$r=Invoke-Pester -Path\n'.\\tests\\Cli.DocsSync.Tests\\CliDocsPromotion.Tests.ps1' -Output Normal\n-PassThru; if ($r.FailedCount -gt 0) { exit 1 }` — passed, 20 tests\nusing local Git fixtures and mocked GitHub calls.\n- `$r=Invoke-Pester -Path\n'.\\tests\\Cli.DocsSync.Tests\\Sync-AzClipsCliDocs.Tests.ps1','..\\azclips-backup\\tests\\Ps.DocsSync.Tests\\Sync-AzclipsPowerShellDocs.Tests.ps1'\n-Output Normal -PassThru; if ($r.FailedCount -gt 0) { exit 1 }` —\npassed, 106 tests.\n- `git diff --check` — passed.\n- No ADO promotion run was performed. A `dry-run` does not exercise\npromotion; a `create-pr` run can create real sync and promotion PRs and\nneeds coordinated review.\n- Full solution build was not run; changes are limited to PowerShell\nscripts, JSON configuration, tests, and documentation.\n\n**History Notes**\n<!--\nRelease notes are generated from PR metadata during stable release\npreparation.\n\nUse [Component Name] for customer-facing changes that should appear in\nrelease notes.\nUse {Component Name} for internal, test-only, docs-only, or\nrelease-process changes that should not appear in release notes.\n\nPR titles must not end with trailing punctuation or trailing spaces.\n\nIf one PR needs multiple release-note entries, or if the PR title is\nonly a summary, add notes below in this format:\n\n[Component Name] `az command`: Add customer-facing behavior\n[Component Name] BREAKING CHANGE: `az command`: Remove deprecated\nbehavior\n\nHistory note lines must not end with trailing punctuation or trailing\nspaces.\n\nCommon components: CLI, PowerShell, Agent, Auth, Packaging, DevOps,\nDocs.\nDelete this section only when no release note is needed.\n-->\n\n---\n\n- [x] The PR title starts with `[Component Name]` for customer-facing\nchanges or `{Component Name}` for non-customer-facing changes, and does\nnot end with trailing punctuation or spaces.\n- [ ] Customer-facing changes include a useful release note in the PR\ntitle or the **History Notes** section.\n- [x] I added or updated tests for behavior changes.\n- [x] I updated documentation when behavior, setup, support, or security\nguidance changed.\n\nCo-authored-by: Copilot <223556219+Copilot@users.noreply.github.com>",
          "timestamp": "2026-12-15T22:22:36Z",
          "tree_id": "19b28a3effea40db1e0a41580830417256830553",
          "url": "https://github.com/Azure/azclips/commit/721060a8cff9ec1db348ea929d07636e69c1da80"
        },
        "date": 1797383185415,
        "tool": "customSmallerIsBetter",
        "benches": [
          {
            "name": "Core linux-arm64 / (core runtime)",
            "value": 97967492,
            "unit": "bytes"
          },
          {
            "name": "Core linux-arm64 / Agent",
            "value": 285323687,
            "unit": "bytes"
          },
          {
            "name": "Core linux-arm64 / Extension",
            "value": 1720289,
            "unit": "bytes"
          },
          {
            "name": "Core linux-arm64 / Accounts",
            "value": 97678,
            "unit": "bytes"
          },
          {
            "name": "Core linux-arm64 / Config",
            "value": 36626,
            "unit": "bytes"
          },
          {
            "name": "Full linux-arm64 / (core runtime)",
            "value": 97967492,
            "unit": "bytes"
          },
          {
            "name": "Full linux-arm64 / Agent",
            "value": 285323687,
            "unit": "bytes"
          },
          {
            "name": "Full linux-arm64 / Extension",
            "value": 1720289,
            "unit": "bytes"
          },
          {
            "name": "Full linux-arm64 / Storage",
            "value": 672729,
            "unit": "bytes"
          },
          {
            "name": "Full linux-arm64 / Network",
            "value": 623848,
            "unit": "bytes"
          },
          {
            "name": "Full linux-arm64 / Resources",
            "value": 386098,
            "unit": "bytes"
          },
          {
            "name": "Full linux-arm64 / Compute",
            "value": 218464,
            "unit": "bytes"
          },
          {
            "name": "Full linux-arm64 / KeyVault",
            "value": 163998,
            "unit": "bytes"
          },
          {
            "name": "Full linux-arm64 / MsGraph",
            "value": 98245,
            "unit": "bytes"
          },
          {
            "name": "Full linux-arm64 / Accounts",
            "value": 97678,
            "unit": "bytes"
          },
          {
            "name": "Full linux-arm64 / ManagedServiceIdentity",
            "value": 85052,
            "unit": "bytes"
          },
          {
            "name": "Full linux-arm64 / Config",
            "value": 36626,
            "unit": "bytes"
          },
          {
            "name": "Core linux-musl-arm64 / (core runtime)",
            "value": 97720504,
            "unit": "bytes"
          },
          {
            "name": "Core linux-musl-arm64 / Agent",
            "value": 285159127,
            "unit": "bytes"
          },
          {
            "name": "Core linux-musl-arm64 / Extension",
            "value": 1720289,
            "unit": "bytes"
          },
          {
            "name": "Core linux-musl-arm64 / Accounts",
            "value": 97678,
            "unit": "bytes"
          },
          {
            "name": "Core linux-musl-arm64 / Config",
            "value": 36626,
            "unit": "bytes"
          },
          {
            "name": "Full linux-musl-arm64 / (core runtime)",
            "value": 97720504,
            "unit": "bytes"
          },
          {
            "name": "Full linux-musl-arm64 / Agent",
            "value": 285159127,
            "unit": "bytes"
          },
          {
            "name": "Full linux-musl-arm64 / Extension",
            "value": 1720289,
            "unit": "bytes"
          },
          {
            "name": "Full linux-musl-arm64 / Storage",
            "value": 672729,
            "unit": "bytes"
          },
          {
            "name": "Full linux-musl-arm64 / Network",
            "value": 623848,
            "unit": "bytes"
          },
          {
            "name": "Full linux-musl-arm64 / Resources",
            "value": 386098,
            "unit": "bytes"
          },
          {
            "name": "Full linux-musl-arm64 / Compute",
            "value": 218464,
            "unit": "bytes"
          },
          {
            "name": "Full linux-musl-arm64 / KeyVault",
            "value": 163998,
            "unit": "bytes"
          },
          {
            "name": "Full linux-musl-arm64 / MsGraph",
            "value": 98245,
            "unit": "bytes"
          },
          {
            "name": "Full linux-musl-arm64 / Accounts",
            "value": 97678,
            "unit": "bytes"
          },
          {
            "name": "Full linux-musl-arm64 / ManagedServiceIdentity",
            "value": 85052,
            "unit": "bytes"
          },
          {
            "name": "Full linux-musl-arm64 / Config",
            "value": 36626,
            "unit": "bytes"
          },
          {
            "name": "Core linux-musl-x64 / (core runtime)",
            "value": 91651028,
            "unit": "bytes"
          },
          {
            "name": "Core linux-musl-x64 / Agent",
            "value": 322996375,
            "unit": "bytes"
          },
          {
            "name": "Core linux-musl-x64 / Extension",
            "value": 1720289,
            "unit": "bytes"
          },
          {
            "name": "Core linux-musl-x64 / Accounts",
            "value": 97678,
            "unit": "bytes"
          },
          {
            "name": "Core linux-musl-x64 / Config",
            "value": 36626,
            "unit": "bytes"
          },
          {
            "name": "Full linux-musl-x64 / (core runtime)",
            "value": 91651028,
            "unit": "bytes"
          },
          {
            "name": "Full linux-musl-x64 / Agent",
            "value": 322996375,
            "unit": "bytes"
          },
          {
            "name": "Full linux-musl-x64 / Extension",
            "value": 1720289,
            "unit": "bytes"
          },
          {
            "name": "Full linux-musl-x64 / Storage",
            "value": 672729,
            "unit": "bytes"
          },
          {
            "name": "Full linux-musl-x64 / Network",
            "value": 623848,
            "unit": "bytes"
          },
          {
            "name": "Full linux-musl-x64 / Resources",
            "value": 386098,
            "unit": "bytes"
          },
          {
            "name": "Full linux-musl-x64 / Compute",
            "value": 218464,
            "unit": "bytes"
          },
          {
            "name": "Full linux-musl-x64 / KeyVault",
            "value": 163998,
            "unit": "bytes"
          },
          {
            "name": "Full linux-musl-x64 / MsGraph",
            "value": 98245,
            "unit": "bytes"
          },
          {
            "name": "Full linux-musl-x64 / Accounts",
            "value": 97678,
            "unit": "bytes"
          },
          {
            "name": "Full linux-musl-x64 / ManagedServiceIdentity",
            "value": 85052,
            "unit": "bytes"
          },
          {
            "name": "Full linux-musl-x64 / Config",
            "value": 36626,
            "unit": "bytes"
          },
          {
            "name": "Core linux-x64 / (core runtime)",
            "value": 91893604,
            "unit": "bytes"
          },
          {
            "name": "Core linux-x64 / Agent",
            "value": 309475687,
            "unit": "bytes"
          },
          {
            "name": "Core linux-x64 / Extension",
            "value": 1720289,
            "unit": "bytes"
          },
          {
            "name": "Core linux-x64 / Accounts",
            "value": 97678,
            "unit": "bytes"
          },
          {
            "name": "Core linux-x64 / Config",
            "value": 36626,
            "unit": "bytes"
          },
          {
            "name": "Full linux-x64 / (core runtime)",
            "value": 91893604,
            "unit": "bytes"
          },
          {
            "name": "Full linux-x64 / Agent",
            "value": 309475687,
            "unit": "bytes"
          },
          {
            "name": "Full linux-x64 / Extension",
            "value": 1720289,
            "unit": "bytes"
          },
          {
            "name": "Full linux-x64 / Storage",
            "value": 672729,
            "unit": "bytes"
          },
          {
            "name": "Full linux-x64 / Network",
            "value": 623848,
            "unit": "bytes"
          },
          {
            "name": "Full linux-x64 / Resources",
            "value": 386098,
            "unit": "bytes"
          },
          {
            "name": "Full linux-x64 / Compute",
            "value": 218464,
            "unit": "bytes"
          },
          {
            "name": "Full linux-x64 / KeyVault",
            "value": 163998,
            "unit": "bytes"
          },
          {
            "name": "Full linux-x64 / MsGraph",
            "value": 98245,
            "unit": "bytes"
          },
          {
            "name": "Full linux-x64 / Accounts",
            "value": 97678,
            "unit": "bytes"
          },
          {
            "name": "Full linux-x64 / ManagedServiceIdentity",
            "value": 85052,
            "unit": "bytes"
          },
          {
            "name": "Full linux-x64 / Config",
            "value": 36626,
            "unit": "bytes"
          },
          {
            "name": "Core macos-arm64 / (core runtime)",
            "value": 96026236,
            "unit": "bytes"
          },
          {
            "name": "Core macos-arm64 / Agent",
            "value": 239162882,
            "unit": "bytes"
          },
          {
            "name": "Core macos-arm64 / Extension",
            "value": 1720289,
            "unit": "bytes"
          },
          {
            "name": "Core macos-arm64 / Accounts",
            "value": 97678,
            "unit": "bytes"
          },
          {
            "name": "Core macos-arm64 / Config",
            "value": 36626,
            "unit": "bytes"
          },
          {
            "name": "Full macos-arm64 / (core runtime)",
            "value": 96026236,
            "unit": "bytes"
          },
          {
            "name": "Full macos-arm64 / Agent",
            "value": 239162882,
            "unit": "bytes"
          },
          {
            "name": "Full macos-arm64 / Extension",
            "value": 1720289,
            "unit": "bytes"
          },
          {
            "name": "Full macos-arm64 / Storage",
            "value": 672729,
            "unit": "bytes"
          },
          {
            "name": "Full macos-arm64 / Network",
            "value": 623848,
            "unit": "bytes"
          },
          {
            "name": "Full macos-arm64 / Resources",
            "value": 386098,
            "unit": "bytes"
          },
          {
            "name": "Full macos-arm64 / Compute",
            "value": 218464,
            "unit": "bytes"
          },
          {
            "name": "Full macos-arm64 / KeyVault",
            "value": 163998,
            "unit": "bytes"
          },
          {
            "name": "Full macos-arm64 / MsGraph",
            "value": 98245,
            "unit": "bytes"
          },
          {
            "name": "Full macos-arm64 / Accounts",
            "value": 97678,
            "unit": "bytes"
          },
          {
            "name": "Full macos-arm64 / ManagedServiceIdentity",
            "value": 85052,
            "unit": "bytes"
          },
          {
            "name": "Full macos-arm64 / Config",
            "value": 36626,
            "unit": "bytes"
          },
          {
            "name": "Core macos-x86_64 / (core runtime)",
            "value": 89117996,
            "unit": "bytes"
          },
          {
            "name": "Core macos-x86_64 / Agent",
            "value": 290731472,
            "unit": "bytes"
          },
          {
            "name": "Core macos-x86_64 / Extension",
            "value": 1720289,
            "unit": "bytes"
          },
          {
            "name": "Core macos-x86_64 / Accounts",
            "value": 97678,
            "unit": "bytes"
          },
          {
            "name": "Core macos-x86_64 / Config",
            "value": 36626,
            "unit": "bytes"
          },
          {
            "name": "Full macos-x86_64 / (core runtime)",
            "value": 89117996,
            "unit": "bytes"
          },
          {
            "name": "Full macos-x86_64 / Agent",
            "value": 290731472,
            "unit": "bytes"
          },
          {
            "name": "Full macos-x86_64 / Extension",
            "value": 1720289,
            "unit": "bytes"
          },
          {
            "name": "Full macos-x86_64 / Storage",
            "value": 672729,
            "unit": "bytes"
          },
          {
            "name": "Full macos-x86_64 / Network",
            "value": 623848,
            "unit": "bytes"
          },
          {
            "name": "Full macos-x86_64 / Resources",
            "value": 386098,
            "unit": "bytes"
          },
          {
            "name": "Full macos-x86_64 / Compute",
            "value": 218464,
            "unit": "bytes"
          },
          {
            "name": "Full macos-x86_64 / KeyVault",
            "value": 163998,
            "unit": "bytes"
          },
          {
            "name": "Full macos-x86_64 / MsGraph",
            "value": 98245,
            "unit": "bytes"
          },
          {
            "name": "Full macos-x86_64 / Accounts",
            "value": 97678,
            "unit": "bytes"
          },
          {
            "name": "Full macos-x86_64 / ManagedServiceIdentity",
            "value": 85052,
            "unit": "bytes"
          },
          {
            "name": "Full macos-x86_64 / Config",
            "value": 36626,
            "unit": "bytes"
          },
          {
            "name": "Core win-arm64 / (core runtime)",
            "value": 99902782,
            "unit": "bytes"
          },
          {
            "name": "Core win-arm64 / Agent",
            "value": 252070925,
            "unit": "bytes"
          },
          {
            "name": "Core win-arm64 / Extension",
            "value": 2008841,
            "unit": "bytes"
          },
          {
            "name": "Core win-arm64 / Accounts",
            "value": 97678,
            "unit": "bytes"
          },
          {
            "name": "Core win-arm64 / Config",
            "value": 36626,
            "unit": "bytes"
          },
          {
            "name": "Full win-arm64 / (core runtime)",
            "value": 99902782,
            "unit": "bytes"
          },
          {
            "name": "Full win-arm64 / Agent",
            "value": 252070925,
            "unit": "bytes"
          },
          {
            "name": "Full win-arm64 / Extension",
            "value": 2008841,
            "unit": "bytes"
          },
          {
            "name": "Full win-arm64 / Storage",
            "value": 672729,
            "unit": "bytes"
          },
          {
            "name": "Full win-arm64 / Network",
            "value": 623848,
            "unit": "bytes"
          },
          {
            "name": "Full win-arm64 / Resources",
            "value": 386098,
            "unit": "bytes"
          },
          {
            "name": "Full win-arm64 / Compute",
            "value": 218464,
            "unit": "bytes"
          },
          {
            "name": "Full win-arm64 / KeyVault",
            "value": 163998,
            "unit": "bytes"
          },
          {
            "name": "Full win-arm64 / MsGraph",
            "value": 98245,
            "unit": "bytes"
          },
          {
            "name": "Full win-arm64 / Accounts",
            "value": 97678,
            "unit": "bytes"
          },
          {
            "name": "Full win-arm64 / ManagedServiceIdentity",
            "value": 85052,
            "unit": "bytes"
          },
          {
            "name": "Full win-arm64 / Config",
            "value": 36626,
            "unit": "bytes"
          },
          {
            "name": "Core win-x64 / (core runtime)",
            "value": 89949498,
            "unit": "bytes"
          },
          {
            "name": "Core win-x64 / Agent",
            "value": 279917315,
            "unit": "bytes"
          },
          {
            "name": "Core win-x64 / Extension",
            "value": 2008841,
            "unit": "bytes"
          },
          {
            "name": "Core win-x64 / Accounts",
            "value": 97678,
            "unit": "bytes"
          },
          {
            "name": "Core win-x64 / Config",
            "value": 36626,
            "unit": "bytes"
          },
          {
            "name": "Full win-x64 / (core runtime)",
            "value": 89949498,
            "unit": "bytes"
          },
          {
            "name": "Full win-x64 / Agent",
            "value": 279917315,
            "unit": "bytes"
          },
          {
            "name": "Full win-x64 / Extension",
            "value": 2008841,
            "unit": "bytes"
          },
          {
            "name": "Full win-x64 / Storage",
            "value": 672729,
            "unit": "bytes"
          },
          {
            "name": "Full win-x64 / Network",
            "value": 623848,
            "unit": "bytes"
          },
          {
            "name": "Full win-x64 / Resources",
            "value": 386098,
            "unit": "bytes"
          },
          {
            "name": "Full win-x64 / Compute",
            "value": 218464,
            "unit": "bytes"
          },
          {
            "name": "Full win-x64 / KeyVault",
            "value": 163998,
            "unit": "bytes"
          },
          {
            "name": "Full win-x64 / MsGraph",
            "value": 98245,
            "unit": "bytes"
          },
          {
            "name": "Full win-x64 / Accounts",
            "value": 97678,
            "unit": "bytes"
          },
          {
            "name": "Full win-x64 / ManagedServiceIdentity",
            "value": 85052,
            "unit": "bytes"
          },
          {
            "name": "Full win-x64 / Config",
            "value": 36626,
            "unit": "bytes"
          }
        ]
      }
    ]
  }
}