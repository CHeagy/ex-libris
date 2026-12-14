#!/bin/bash
# Releases Ex Libris: the iPhone app to TestFlight, the Mac app as a direct download that
# updates itself (Sparkle).
#
#   scripts/release.sh --notes "What's new"   both
#   scripts/release.sh --ios                  only the iPhone app (--mac: only the Mac app)
#   scripts/release.sh --dry-run              do the checks and archive, but upload nothing
#
# The Mac app is signed with Developer ID, notarized by Apple, and zipped with a signed appcast.xml
# in build/release/<build>/upload/mac/. With EXLIBRIS_UPDATES_HOST set to the server's ssh address
# (e.g. you@lyfa.in), the script copies both with scp into /var/www/lyfa.in/updates/exlibris/mac/,
# the zip first, so installed Mac apps find the update; without it, upload them yourself. The appcast is signed with the Sparkle key in this Mac's keychain (account "exlibris";
# made once with generate_keys, its public half is SUPublicEDKey in ExLibrisMac/Info.plist).
#
# Needs an App Store Connect API key (App Store Connect → Users and Access → Integrations).
# Set these in your shell profile; nothing about the key is kept in the repository:
#
#   export ASC_KEY_ID=…          the key's ID
#   export ASC_ISSUER_ID=…       the issuer ID shown above the list of keys
#   export ASC_KEY_PATH=…        optional; defaults to ~/.appstoreconnect/private_keys/AuthKey_<ID>.p8
#   export EXLIBRIS_UPDATES_HOST=…  optional; the ssh address of lyfa.in, for publishing the Mac update
#   export EXLIBRIS_UPDATES_DIR=…   optional; defaults to /var/www/lyfa.in/updates/exlibris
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
notes=""
expect_notes=0
for arg in "$@"; do
    if [ $expect_notes -eq 1 ]; then notes=$arg; expect_notes=0; continue; fi
    case "$arg" in
        --ios) ios=1 ;;
        --mac) mac=1 ;;
        --notes) expect_notes=1 ;;
        --dry-run) upload=0 ;;
        -h|--help) sed -n '2,31p' "$0" | sed 's/^# \{0,1\}//'; exit 0 ;;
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

if [ $ios -eq 1 ]; then
    echo "Checking App Store Connect for the newest build…"
    latest=$(swift scripts/testflight-latest.swift) || stop "couldn't check App Store Connect (see above)"
    if [ "$build" -le "$latest" ]; then
        stop "build $build isn't higher than $latest, the newest on App Store Connect. Make a new commit, then run this again."
    fi
    echo "Newest on App Store Connect is $latest, so $build is new."
fi

feed="https://lyfa.in/updates/exlibris/mac"
updates_host="${EXLIBRIS_UPDATES_HOST:-}"
updates_dir="${EXLIBRIS_UPDATES_DIR:-/var/www/lyfa.in/updates/exlibris}/mac"
if [ $mac -eq 1 ]; then
    [ -n "$notes" ] || [ $upload -eq 0 ] || stop "say what's new for the Mac update: --notes \"…\""
    # Sparkle offers a build only if its number is higher than the installed one.
    published=$(curl -fsS "$feed/appcast.xml" 2>/dev/null \
        | sed -n 's/.*<sparkle:version>\([0-9]*\)<\/sparkle:version>.*/\1/p' | sort -n | tail -1 || true)
    if [ -n "$published" ] && [ "$build" -le "$published" ]; then
        stop "build $build isn't higher than $published, the newest Mac update on lyfa.in. Make a new commit, then run this again."
    fi
fi

out="build/release/$build"
# Clear only what this run makes, so releasing one app keeps the other's files.
if [ $ios -eq 1 ]; then rm -rf "$out/ExLibris-iOS.xcarchive" "$out/export-iOS" "$out"/*-iOS.log; fi
if [ $mac -eq 1 ]; then rm -rf "$out/ExLibris-Mac.xcarchive" "$out/export-mac" "$out/upload/mac" "$out"/*-Mac.log "$out"/*-mac.log "$out/notarize-mac.zip"; fi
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

cat > "$out/ExportOptions-DeveloperID.plist" <<'EOF'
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

# --- Archive and upload ---------------------------------------------------------------------

# archive <name> <scheme> <destination>
archive() {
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
}

# testflight <name> <scheme> <destination>
testflight() {
    local name=$1
    local archive="$out/ExLibris-$name.xcarchive"
    archive "$@"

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

# The Mac app: Developer ID, notarized, zipped, and listed in a signed appcast.
direct_mac() {
    local archive="$out/ExLibris-Mac.xcarchive"
    archive Mac ExLibrisMac "generic/platform=macOS"

    echo "[Mac] Signing with Developer ID… (log: $out/export-mac.log)"
    if ! xcodebuild -exportArchive -archivePath "$archive" -exportOptionsPlist "$out/ExportOptions-DeveloperID.plist" \
            -exportPath "$out/export-mac" "${auth[@]}" > "$out/export-mac.log" 2>&1; then
        grep -E "error:" "$out/export-mac.log" | head -20 >&2 || true
        stop "[Mac] Developer ID export failed; the full log is $out/export-mac.log"
    fi
    local app="$out/export-mac/Ex Libris.app"
    [ -d "$app" ] || stop "[Mac] no app in $out/export-mac"

    if [ $upload -eq 0 ]; then
        echo "[Mac] Signed $version ($build). Not notarizing (--dry-run)."
        return
    fi

    echo "[Mac] Notarizing (usually a few minutes)… (log: $out/notarize-mac.log)"
    ditto -c -k --keepParent "$app" "$out/notarize-mac.zip"
    if ! xcrun notarytool submit "$out/notarize-mac.zip" --key "$ASC_KEY_PATH" --key-id "$ASC_KEY_ID" \
            --issuer "$ASC_ISSUER_ID" --wait > "$out/notarize-mac.log" 2>&1 \
            || ! grep -q "status: Accepted" "$out/notarize-mac.log"; then
        cat "$out/notarize-mac.log" >&2
        stop "[Mac] notarization failed; 'xcrun notarytool log <id>' with the same key shows why"
    fi
    xcrun stapler staple "$app" > "$out/staple-mac.log" 2>&1 || stop "[Mac] stapling failed; see $out/staple-mac.log"

    # Sparkle's tools come with the package, which xcodebuild fetched into the archive's build folder.
    local bin
    bin=$(find "$HOME/Library/Developer/Xcode/DerivedData" build -path "*artifacts/sparkle/Sparkle/bin/generate_appcast" 2>/dev/null | head -1)
    [ -n "$bin" ] || stop "[Mac] couldn't find Sparkle's generate_appcast"

    local dir="$out/upload/mac" zipname="ExLibris-$version-$build.zip"
    mkdir -p "$dir"
    ditto -c -k --sequesterRsrc --keepParent "$app" "$dir/$zipname"
    # The published appcast, so earlier versions stay listed.
    curl -fsS "$feed/appcast.xml" -o "$dir/appcast.xml" 2>/dev/null || rm -f "$dir/appcast.xml"
    # Release notes beside the zip, with the same name, become the update's notes.
    local escaped=${notes//&/&amp;}
    escaped=${escaped//</&lt;}
    escaped=${escaped//>/&gt;}
    printf '<p>%s</p>\n' "$escaped" > "$dir/${zipname%.zip}.html"

    echo "[Mac] Making the appcast… (the keychain may ask to let generate_appcast use the key)"
    if ! "$bin" --account exlibris --download-url-prefix "$feed/" --embed-release-notes \
            "$dir" > "$out/appcast-mac.log" 2>&1; then
        cat "$out/appcast-mac.log" >&2
        stop "[Mac] generate_appcast failed"
    fi
    rm -f "$dir/${zipname%.zip}.html"
    rm -rf "$dir/old_updates" 2>/dev/null || true
    grep -q "<sparkle:version>$build</sparkle:version>" "$dir/appcast.xml" || stop "[Mac] build $build isn't in the appcast"

    if [ -z "$updates_host" ]; then
        echo "[Mac] Ready: upload $dir/$zipname, then $dir/appcast.xml, into $updates_dir/ on lyfa.in"
        echo "      (or set EXLIBRIS_UPDATES_HOST and run scripts/publish-mac.sh $build)."
        return
    fi
    scripts/publish-mac.sh "$build"
}

if [ $ios -eq 1 ]; then testflight iOS ExLibris "generic/platform=iOS"; fi
if [ $mac -eq 1 ]; then direct_mac; fi

if [ $upload -eq 1 ]; then
    if [ $ios -eq 1 ]; then
        echo "Done. App Store Connect usually takes 10–30 minutes to process the upload before TestFlight offers it."
    fi
    if [ $mac -eq 1 ] && [ -z "$updates_host" ]; then
        echo "Upload the Mac files to lyfa.in (above); installed copies find the update within a day, or at once with Check for Updates."
    fi
else
    echo "Done (dry run). Archives are in $out."
fi
