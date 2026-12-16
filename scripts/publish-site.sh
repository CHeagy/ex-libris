#!/bin/bash
# Usage: scripts/publish-site.sh
# Environment: EXLIBRIS_UPDATES_HOST (required), EXLIBRIS_SITE_DIR
#
# Publishes site/exlibris/ as it is on GitHub's main, so it stops if this copy is behind
# origin/main or has uncommitted changes there.

set -euo pipefail
cd "$(dirname "$0")/.."

stop() { echo "publish-site: $*" >&2; exit 1; }

host="${EXLIBRIS_UPDATES_HOST:-}"
[ -n "$host" ] || stop "set EXLIBRIS_UPDATES_HOST (e.g. you@lyfa.in)"
remote="${EXLIBRIS_SITE_DIR:-/var/www/lyfa.in/exlibris}"

[ -z "$(git status --porcelain -- site/exlibris)" ] \
    || stop "commit the changes in site/exlibris first: $(git status --porcelain -- site/exlibris | tr '\n' ' ')"
git fetch -q origin main || stop "couldn't check GitHub for newer changes"
git merge-base --is-ancestor origin/main HEAD \
    || stop "this copy is missing changes from origin/main, so publishing it would undo them. Run: git pull origin main"

for file in site/exlibris/changelog/*.json; do
    python3 -c 'import json, sys; json.load(open(sys.argv[1]))' "$file" || stop "$file isn't valid JSON"
done

share=(-o ControlMaster=auto -o "ControlPath=/tmp/exlibris-%C" -o ControlPersist=60)

ssh "${share[@]}" "$host" "mkdir -p '$remote/changelog' '$remote/docs'"
scp -q "${share[@]}" site/exlibris/*.* "$host:$remote/"
scp -q "${share[@]}" site/exlibris/changelog/*.json "$host:$remote/changelog/"
scp -q "${share[@]}" site/exlibris/docs/*.* "$host:$remote/docs/"
ssh "${share[@]}" -O exit "$host" 2>/dev/null || true

curl -fsS https://lyfa.in/exlibris/ | grep -q "<title>Ex Libris" \
    || stop "copied, but https://lyfa.in/exlibris/ isn't serving the page"
echo "Published https://lyfa.in/exlibris/"
