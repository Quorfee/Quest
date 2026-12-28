#!/usr/bin/env bash
# Installs the APK on an emulator, opens the app and fails if it crashes or never draws its window,
# then changes the system font size to see that it survives being made again.
# Usage: android-smoke.sh <apk> <output folder>
set -euo pipefail

apk=$1
out=$2
package=uk.quorfee.quest
image="system-images;android-34;default;x86_64"
tools="$ANDROID_HOME/cmdline-tools/latest/bin"
adb="$ANDROID_HOME/platform-tools/adb"
mkdir -p "$out"
# avdmanager and the emulator otherwise disagree about where devices live when XDG_CONFIG_HOME is set.
export ANDROID_AVD_HOME="$HOME/.android/avd"
mkdir -p "$ANDROID_AVD_HOME"

echo "::group::Start the emulator"
# The hosted runners have KVM, but only root may use it until this is changed.
sudo chmod 666 /dev/kvm
(yes || true) | "$tools/sdkmanager" --licenses > /dev/null
"$tools/sdkmanager" --install emulator "$image" > /dev/null
echo no | "$tools/avdmanager" create avd --force --name smoke --package "$image" --device pixel_6
"$ANDROID_HOME/emulator/emulator" -avd smoke -no-window -no-audio -no-boot-anim -no-snapshot \
  -gpu swiftshader_indirect > "$out/emulator.log" 2>&1 &
emulator=$!
trap 'kill "$emulator" 2> /dev/null || true' EXIT
booted=
for _ in $(seq 150); do
  if ! kill -0 "$emulator" 2> /dev/null; then break; fi
  if [ "$("$adb" shell getprop sys.boot_completed 2> /dev/null | tr -d '\r')" = 1 ]; then booted=yes; break; fi
  sleep 2
done
if [ -z "$booted" ]; then
  echo "::error::The emulator didn't start."
  tail -40 "$out/emulator.log"
  exit 1
fi
echo "::endgroup::"

"$adb" install "$apk"
"$adb" logcat -c
"$adb" shell am start -W -n "$("$adb" shell cmd package resolve-activity --brief "$package" | tail -1 | tr -d '\r')"

# First launch copies the packs out and builds the island, so give it time to do both.
sleep 45
"$adb" logcat -d > "$out/logcat.txt"
"$adb" exec-out screencap -p > "$out/screen.png"

# A new system font size makes Android throw the activity away and make another, with the game going on.
"$adb" shell settings put system font_scale 1.3
sleep 10
"$adb" logcat -d > "$out/logcat.txt"
"$adb" exec-out screencap -p > "$out/screen-larger-font.png"

if ! "$adb" shell pidof "$package" > /dev/null; then
  echo "::error::Quest stopped, either as it opened or when the system font size changed."
  grep -E 'AndroidRuntime|DOTNET|monodroid|mono-rt|Quest|libc  ' "$out/logcat.txt" | tail -80
  exit 1
fi
if ! "$adb" shell dumpsys activity activities | grep -E 'ResumedActivity' | grep -q "$package"; then
  echo "::error::Quest is running but isn't on screen."
  exit 1
fi
if grep -q "AndroidRuntime: Process: $package" "$out/logcat.txt"; then
  echo "::error::Something in Quest crashed, though it is running now."
  grep -A40 'FATAL EXCEPTION' "$out/logcat.txt"
  exit 1
fi
echo "Quest opened, and stayed open when the system font size changed."
