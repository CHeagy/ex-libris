#!/bin/bash
# Publishes the download page (site/exlibris/) to https://lyfa.in/exlibris/ with scp.
# The page reads the newest Mac and Windows versions from the update files when it loads,
# so it only needs publishing again when the page itself changes.
#
#   export EXLIBRIS_UPDATES_HOST=…   the server's ssh address, e.g. you@lyfa.in
#   export EXLIBRIS_SITE_DIR=…       optional; defaults to /var/www/lyfa.in/exlibris

set -euo pipefail
cd "$(dirname "$0")/.."

host="${EXLIBRIS_UPDATES_HOST:-}"
[ -n "$host" ] || { echo "publish-site: set EXLIBRIS_UPDATES_HOST (e.g. you@lyfa.in)" >&2; exit 1; }
remote="${EXLIBRIS_SITE_DIR:-/var/www/lyfa.in/exlibris}"
share=(-o ControlMaster=auto -o "ControlPath=/tmp/exlibris-%C" -o ControlPersist=60)

ssh "${share[@]}" "$host" "mkdir -p '$remote'"
scp -q "${share[@]}" site/exlibris/* "$host:$remote/"
ssh "${share[@]}" -O exit "$host" 2>/dev/null || true

curl -fsS https://lyfa.in/exlibris/ | grep -q "<title>Ex Libris" \
    || { echo "publish-site: copied, but https://lyfa.in/exlibris/ isn't serving the page" >&2; exit 1; }
echo "Published https://lyfa.in/exlibris/"
