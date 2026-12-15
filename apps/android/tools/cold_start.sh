#!/usr/bin/env bash
# Cold start of the sideload APK (or the APK given second) on the connected device: `am start -W` TotalTime in ms, one per line.
# The first launch after install also unpacks the Verovio data; the others are plain cold starts.
set -euo pipefail
out="${1:-build/perf}"
apk="${2:-app/build/outputs/apk/sideload/app-sideload.apk}"
mkdir -p "$out"
pkg=io.github.lingshf.pianocoach
adb install -r "$apk" > /dev/null
adb shell pm clear "$pkg" > /dev/null
: > "$out/coldstart.txt"
for _ in 1 2 3 4 5 6; do
  adb shell am force-stop "$pkg"
  sleep 2
  adb shell am start -W -n "$pkg/.MainActivity" | tr -d '\r' | awk -F': ' '/TotalTime/ {print $2}' >> "$out/coldstart.txt"
  sleep 3
done
adb shell am force-stop "$pkg"
cat "$out/coldstart.txt"
