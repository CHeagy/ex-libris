#!/bin/bash
# Archives Ex Libris for iPhone and Mac and uploads both to TestFlight.
#
#   scripts/release.sh             archive and upload both
#   scripts/release.sh --ios       only the iPhone app (--mac: only the Mac app)
#   scripts/release.sh --dry-run   do the checks and archive, but don't upload
#
# Needs an App Store Connect API key (App Store Connect → Users and Access → Integrations).
# Set these in your shell profile; nothing about the key is kept in the repository:
#
#   export ASC_KEY_ID=…          the key's ID
#   export ASC_ISSUER_ID=…       the issuer ID shown above the list of keys
#   export ASC_KEY_PATH=…        optional; defaults to ~/.appstoreconnect/private_keys/AuthKey_<ID>.p8
#
# The build number is the git commit count (scripts/set-build-number.sh), so each release needs a
# new commit. Before archiving, this checks that the working tree is clean and that the number is
# higher than the newest build on App Store Connect.
#
# Archives and logs go to build/release/<build number>/ (ignored by git).

set -euo pipefail

cd "$(dirname "$0")/.."

ios=0
mac=0
upload=1
for arg in "$@"; do
    case "$arg" in
        --ios) ios=1 ;;
        --mac) mac=1 ;;
        --dry-run) upload=0 ;;
        -h|--help) sed -n '2,19p' "$0" | sed 's/^# \{0,1\}//'; exit 0 ;;
        *) echo "Unknown option: $arg (try --help)" >&2; exit 1 ;;
    esac
done
if [ $ios -eq 0 ] && [ $mac -eq 0 ]; then ios=1; mac=1; fi

stop() { echo "release: $*" >&2; exit 1; }

# --- Checks -------------------------------------------------------------------------------

[ -n "${ASC_KEY_ID:-}" ] || stop "set ASC_KEY_ID to your App Store Connect API key's ID (see --help)"
[ -n "${ASC_ISSUER_ID:-}" ] || stop "set ASC_ISSUER_ID to your App Store Connect issuer ID (see --help)"
export ASC_KEY_ID ASC_ISSUER_ID
export ASC_KEY_PATH="${ASC_KEY_PATH:-$HOME/.appstoreconnect/private_keys/AuthKey_${ASC_KEY_ID}.p8}"
[ -f "$ASC_KEY_PATH" ] || stop "no API key at $ASC_KEY_PATH"

if [ -n "$(git status --porcelain)" ]; then
    git status --short >&2
    stop "commit or stash these changes first: the build number names a commit, so it must be what's built"
fi
[ "$(git rev-parse --is-shallow-repository)" = false ] \
    || stop "this is a shallow clone, so the commit count (the build number) would be wrong; run: git fetch --unshallow"

build=$(git rev-list --count HEAD)
version=$(sed -n 's/^ *MARKETING_VERSION: *"\{0,1\}\([^"]*\)"\{0,1\} *$/\1/p' project.yml | head -1)
commit=$(git rev-parse --short HEAD)
echo "Ex Libris $version ($build), commit $commit"

echo "Checking App Store Connect for the newest build…"
latest=$(swift scripts/testflight-latest.swift) || stop "couldn't check App Store Connect (see above)"
if [ "$build" -le "$latest" ]; then
    stop "build $build isn't higher than $latest, the newest on App Store Connect. Make a new commit, then run this again."
fi
echo "Newest on App Store Connect is $latest, so $build is new."

out="build/release/$build"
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
	<string>app-store-connect</string>
	<key>destination</key>
	<string>upload</string>
	<key>teamID</key>
	<string>45A9XWT5JD</string>
	<key>signingStyle</key>
	<string>automatic</string>
	<key>manageAppVersionAndBuildNumber</key>
	<false/>
</dict>
</plist>
EOF

# --- Archive and upload ---------------------------------------------------------------------

# release <name> <scheme> <destination>
release() {
    local name=$1 scheme=$2 destination=$3
    local archive="$out/ExLibris-$name.xcarchive"

    echo "[$name] Archiving… (log: $out/archive-$name.log)"
    if ! xcodebuild -project ExLibris.xcodeproj -scheme "$scheme" -configuration Release \
            -destination "$destination" -archivePath "$archive" "${auth[@]}" archive \
            > "$out/archive-$name.log" 2>&1; then
        grep -E "error:" "$out/archive-$name.log" | head -20 >&2 || true
        stop "[$name] archive failed; the full log is $out/archive-$name.log"
    fi

    local archived
    archived=$(/usr/libexec/PlistBuddy -c "Print :ApplicationProperties:CFBundleVersion" "$archive/Info.plist")
    [ "$archived" = "$build" ] || stop "[$name] the archive is build $archived, expected $build"

    if [ $upload -eq 0 ]; then
        echo "[$name] Archived $version ($build). Not uploading (--dry-run)."
        return
    fi

    echo "[$name] Uploading… (log: $out/upload-$name.log)"
    if ! xcodebuild -exportArchive -archivePath "$archive" -exportOptionsPlist "$out/ExportOptions.plist" \
            -exportPath "$out/export-$name" "${auth[@]}" > "$out/upload-$name.log" 2>&1; then
        grep -E "error:" "$out/upload-$name.log" | head -20 >&2 || true
        stop "[$name] upload failed; the full log is $out/upload-$name.log"
    fi
    echo "[$name] Uploaded $version ($build)."
}

[ $ios -eq 1 ] && release iOS ExLibris "generic/platform=iOS"
[ $mac -eq 1 ] && release Mac ExLibrisMac "generic/platform=macOS"

if [ $upload -eq 1 ]; then
    echo "Done. App Store Connect usually takes 10–30 minutes to process the upload before TestFlight offers it."
else
    echo "Done (dry run). Archives are in $out."
fi
