# AzCLIPS OIDC (federated credential) test setup

**Owning Squad:** Identity

> The identity bug bash workflow (`.github/workflows/bug-bash-identity.yml`) has been
> removed. These scripts are kept as setup for future end-to-end identity tests.
> `bug-bash-identity-bootstrap-and-run.sh` triggers that removed workflow, so it no longer
> completes; use `bug-bash-identity-bootstrap.sh` directly.

The scripts create (and clean up) the Azure and GitHub setup for OIDC login via a
managed identity federated credential: a resource group, a managed identity with
Contributor on it, a federated credential trusting your fork's GitHub environment, and
that environment's variables. You only need to set your `ALIAS`.

## Prerequisite

- Azure CLI and GitHub CLI installed and signed in:
  - `az login --tenant <yourBAMITenant>` if you have not already login
  - `gh auth login` & `gh auth status` if you have not already login
- Your current branch must have an upstream tracking branch with the **same name**,
  pushed to your own fork (not `Azure/azclips`) - e.g. `git push -u origin
  $(git branch --show-current)`. `bug-bash-identity-env.sh` reads the remote/repo from
  that tracking info and refuses to run if no tracking branch is set, the tracked
  branch name differs from your local branch

## One-time setup

1. Set your alias in `bug-bash-identity-alias.sh`
    ```bash
   ALIAS="yourname"
   ```
2. Bootstrap Azure (resource group, managed identity, federated credential) and the
   matching GitHub environment:
   ```bash
   ./tests/Live.Tests/Identity/bug-bash-identity-bootstrap.sh
   ```

## Cleanup

```bash
./tests/Live.Tests/Identity/bug-bash-identity-cleanup.sh
```
Deletes the resource group (and everything in it) and the GitHub environment.

