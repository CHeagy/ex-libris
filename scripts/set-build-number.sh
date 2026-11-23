#!/bin/sh
# Sets the built app's build number (CFBundleVersion) to the number of git commits,
# so every build you install has its own number. The version (1.1, …) is MARKETING_VERSION
# in project.yml. Runs as the last build phase of both the iPhone and Mac targets.
set -e
count=$(git -C "$SRCROOT" rev-list --count HEAD 2>/dev/null || true)
if [ -z "$count" ]; then
  echo "warning: git not available; leaving the build number at $CURRENT_PROJECT_VERSION"
  exit 0
fi
plist="$TARGET_BUILD_DIR/$INFOPLIST_PATH"
/usr/libexec/PlistBuddy -c "Set :CFBundleVersion $count" "$plist"
echo "Build number set to $count"
