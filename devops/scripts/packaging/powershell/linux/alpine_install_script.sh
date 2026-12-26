#!/bin/sh
set -eu

powershell_version="${1:?PowerShell version is required.}"
work_root="${2:-/opt}"

powershell_platform=linux-musl
pwsh_root="$work_root/pwsh"
mkdir -p "$work_root"

apk add --no-cache \
  ca-certificates \
  less \
  ncurses-terminfo-base \
  krb5-libs \
  libgcc \
  libintl \
  libssl3 \
  libstdc++ \
  tzdata \
  userspace-rcu \
  zlib \
  icu-libs \
  curl \
  jq

script_dir=$(CDPATH= cd -- "$(dirname -- "$0")" && pwd)
. "$script_dir/../shared/bootstrap_powershell.sh"
echo "PowerShell installed at: $pwsh_path"
