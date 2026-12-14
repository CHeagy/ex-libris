#!/bin/sh
# Sets CFBundleVersion to the git commit count.
set -e
count=$(git -C "$SRCROOT" rev-list --count HEAD 2>/dev/null || true)
if [ -z "$count" ]; then
  echo "warning: git not available; leaving the build number at $CURRENT_PROJECT_VERSION"
  exit 0
fi
plist="$TARGET_BUILD_DIR/$INFOPLIST_PATH"
/usr/libexec/PlistBuddy -c "Set :CFBundleVersion $count" "$plist"
echo "Build number set to $count"
