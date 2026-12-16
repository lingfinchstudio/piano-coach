#!/usr/bin/env bash
# Runs one instrumented test RUNS times, each in a fresh app process, and counts failures, native crashes
# and AddressSanitizer reports (A1). Needs the app and test APKs installed and one device attached.
#   tools/sanitizer_soak.sh RUNS OUT_DIR [Class#method]
set -u
runs=${1:-20}
out=${2:-build/soak}
test=${3:-io.github.lingshf.pianocoach.EmulatorJourneyTest#everyLibraryNoteLinksToItsEngravedNote}
pkg=io.github.lingshf.pianocoach
mkdir -p "$out"
pass=0
fail=0
crash=0
asan=0
for i in $(seq 1 "$runs"); do
    adb logcat -c
    adb shell am force-stop "$pkg"
    adb shell am instrument -w -e class "$test" "$pkg.test/androidx.test.runner.AndroidJUnitRunner" >"$out/run-$i.txt" 2>&1 &
    runner=$!
    if [ "$i" = 1 ]; then
        # Evidence the sanitizer is really loaded (or not) in the app process.
        sleep 15
        app=$(adb shell pidof "$pkg" | tr -d '\r')
        if [ -n "$app" ]; then
            echo "asan runtime mappings in pid $app: $(adb shell "grep -c libclang_rt.asan /proc/$app/maps" | tr -d '\r')" | tee "$out/asan-loaded.txt"
        fi
    fi
    wait "$runner"
    adb logcat -d >"$out/logcat-$i.txt"
    result=pass
    bad=0
    if grep -q "^OK (1 test)" "$out/run-$i.txt"; then pass=$((pass + 1)); else fail=$((fail + 1)); result=FAIL; bad=1; fi
    if grep -q "AddressSanitizer" "$out/logcat-$i.txt" && grep -qE "ERROR: AddressSanitizer|==[0-9]+==ERROR" "$out/logcat-$i.txt"; then
        asan=$((asan + 1))
        result="$result, ASan report"
        bad=1
    fi
    if grep -qE "Fatal signal [0-9]+|>>> $pkg <<<" "$out/logcat-$i.txt"; then
        crash=$((crash + 1))
        result="$result, native crash"
        bad=1
    fi
    if [ "$bad" = 0 ]; then rm -f "$out/logcat-$i.txt"; fi
    echo "run $i: $result"
done
summary="$runs runs: $pass passed, $fail failed, $crash native crashes, $asan ASan reports"
echo "$summary" | tee "$out/summary.txt"
[ "$fail" = 0 ] && [ "$crash" = 0 ] && [ "$asan" = 0 ]
