#!/bin/bash
# Usage: scripts/test-mac.sh [--open]
#
# Builds the Mac app from the working copy, uncommitted changes included, and signs it with
# Developer ID like a release, so it shares the installed app's keychain access. Not notarized
# or published. The app is build/test/Ex Libris.app; --open quits the running copy and opens it.
#
# Environment: ASC_KEY_ID, ASC_ISSUER_ID, ASC_KEY_PATH as for release.sh.

set -euo pipefail

cd "$(dirname "$0")/.."

open_app=0
for arg in "$@"; do
    case "$arg" in
        --open) open_app=1 ;;
        -h|--help) sed -n '2,8p' "$0" | sed 's/^# \{0,1\}//'; exit 0 ;;
        *) echo "Unknown option: $arg (try --help)" >&2; exit 1 ;;
    esac
done

stop() { echo "test-mac: $*" >&2; exit 1; }

[ -n "${ASC_KEY_ID:-}" ] || stop "set ASC_KEY_ID (see release.sh --help)"
[ -n "${ASC_ISSUER_ID:-}" ] || stop "set ASC_ISSUER_ID (see release.sh --help)"
ASC_KEY_PATH="${ASC_KEY_PATH:-$HOME/.appstoreconnect/private_keys/AuthKey_${ASC_KEY_ID}.p8}"
[ -f "$ASC_KEY_PATH" ] || stop "no API key at $ASC_KEY_PATH"

out=build/test
rm -rf "$out"
mkdir -p "$out"
auth=(-allowProvisioningUpdates
      -authenticationKeyPath "$ASC_KEY_PATH"
      -authenticationKeyID "$ASC_KEY_ID"
      -authenticationKeyIssuerID "$ASC_ISSUER_ID")

cat > "$out/ExportOptions.plist" <<'EOF'
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0">
<dict>
	<key>method</key>
	<string>developer-id</string>
	<key>destination</key>
	<string>export</string>
	<key>teamID</key>
	<string>45A9XWT5JD</string>
	<key>signingStyle</key>
	<string>automatic</string>
</dict>
</plist>
EOF

echo "Archiving… (log: $out/archive.log)"
xcodebuild -project ExLibris.xcodeproj -scheme ExLibrisMac -configuration Release \
    -destination "generic/platform=macOS" -archivePath "$out/ExLibris.xcarchive" "${auth[@]}" archive \
    > "$out/archive.log" 2>&1 || { grep -E "error:" "$out/archive.log" | head -20 >&2; stop "archive failed"; }

echo "Signing with Developer ID… (log: $out/export.log)"
xcodebuild -exportArchive -archivePath "$out/ExLibris.xcarchive" -exportOptionsPlist "$out/ExportOptions.plist" \
    -exportPath "$out/export" "${auth[@]}" > "$out/export.log" 2>&1 \
    || { grep -E "error:" "$out/export.log" | head -20 >&2; stop "export failed"; }

app="$out/Ex Libris.app"
mv "$out/export/Ex Libris.app" "$app"
rm -rf "$out/export" "$out/ExLibris.xcarchive"
echo "Built $app"

if [ $open_app -eq 1 ]; then
    osascript -e 'tell application id "in.lyfa.exlibris" to quit' 2>/dev/null || true
    for _ in $(seq 1 20); do
        pgrep -f "Ex Libris.app/Contents/MacOS/Ex Libris" >/dev/null || break
        sleep 0.5
    done
    pgrep -f "Ex Libris.app/Contents/MacOS/Ex Libris" >/dev/null && stop "the running copy didn't quit; quit it and try again"
    open "$app"
fi
