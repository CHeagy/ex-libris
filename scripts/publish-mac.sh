#!/bin/bash
# Usage: scripts/publish-mac.sh <build>
# Environment: EXLIBRIS_UPDATES_HOST (required), EXLIBRIS_UPDATES_DIR

set -euo pipefail
cd "$(dirname "$0")/.."

stop() { echo "publish: $*" >&2; exit 1; }

build=${1:-}
[ -n "$build" ] || stop "say which build: scripts/publish-mac.sh <build>"
host="${EXLIBRIS_UPDATES_HOST:-}"
[ -n "$host" ] || stop "set EXLIBRIS_UPDATES_HOST to the server's ssh address (e.g. you@lyfa.in)"
remote="${EXLIBRIS_UPDATES_DIR:-/var/www/lyfa.in/updates/exlibris}/mac"
dir="build/release/$build/upload/mac"
zip=$(ls "$dir"/ExLibris-*-"$build".zip 2>/dev/null | head -1)
[ -n "$zip" ] && [ -f "$dir/appcast.xml" ] || stop "no Mac release files in $dir; run scripts/release.sh --mac first"
grep -q "<sparkle:version>$build</sparkle:version>" "$dir/appcast.xml" || stop "$dir/appcast.xml doesn't list build $build"

scripts/publish-site.sh
curl -fsS https://lyfa.in/exlibris/changelog/mac.json | grep -q "\"build\": $build" \
    || stop "the changelog on lyfa.in has no entry for build $build"

share=(-o ControlMaster=auto -o "ControlPath=/tmp/exlibris-%C" -o ControlPersist=60)

echo "[Mac] Copying $(basename "$zip") to $host:$remote/…"
ssh "${share[@]}" "$host" "mkdir -p '$remote'"
scp -q "${share[@]}" "$zip" "$host:$remote/"
scp -q "${share[@]}" "$dir/appcast.xml" "$host:$remote/appcast.xml.new"
ssh "${share[@]}" "$host" "mv '$remote/appcast.xml.new' '$remote/appcast.xml'"
ssh "${share[@]}" -O exit "$host" 2>/dev/null || true

feed="https://lyfa.in/updates/exlibris/mac"
curl -fsS "$feed/appcast.xml" | grep -q "<sparkle:version>$build</sparkle:version>" \
    || stop "copied, but $feed/appcast.xml doesn't list build $build yet"
size=$(curl -fsSI "$feed/$(basename "$zip")" | tr -d '\r' | sed -n 's/^[Cc]ontent-[Ll]ength: *//p' | tail -1)
[ "$size" = "$(stat -f %z "$zip")" ] || stop "$feed/$(basename "$zip") isn't the right size (got ${size:-nothing})"
echo "[Mac] Published build $build: installed copies find it within a day, or at once with Check for Updates."
