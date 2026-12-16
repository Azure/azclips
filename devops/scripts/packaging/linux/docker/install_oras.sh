#!/usr/bin/env bash
set -euo pipefail

ORAS_VERSION="${ORAS_VERSION:-1.2.3}"

if command -v oras >/dev/null 2>&1; then
  oras version
  exit 0
fi

case "$(uname -m)" in
  x86_64) arch=amd64 ;;
  aarch64 | arm64) arch=arm64 ;;
  *)
    echo "ERROR: Unsupported architecture '$(uname -m)' for ORAS."
    exit 1
    ;;
esac

base_url="https://github.com/oras-project/oras/releases/download/v${ORAS_VERSION}"
archive="oras_${ORAS_VERSION}_linux_${arch}.tar.gz"
checksums="oras_${ORAS_VERSION}_checksums.txt"
work_dir="$(mktemp -d)"
trap 'rm -rf "$work_dir"' EXIT

curl -fsSL --retry 3 -o "$work_dir/$archive" "$base_url/$archive"
curl -fsSL --retry 3 -o "$work_dir/$checksums" "$base_url/$checksums"
(cd "$work_dir" && grep -F " $archive" "$checksums" | sha256sum -c -)

tar -xzf "$work_dir/$archive" -C "$work_dir" oras
sudo install -m 0755 "$work_dir/oras" /usr/local/bin/oras
oras version
