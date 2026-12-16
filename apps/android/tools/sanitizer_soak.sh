#!/usr/bin/env bash
# Runs one instrumented test RUNS times, each in a fresh app process, and counts failures, native crashes
# and AddressSanitizer reports (A1). Needs the app and test APKs installed and one device attached.
#   [EXPECT_ASAN=true|false] tools/sanitizer_soak.sh RUNS OUT_DIR [Class|Class#method]
# A run passes when the runner reports OK for every test it ran (one method or a whole class).
# With EXPECT_ASAN set, the soak fails unless the app process maps the ASan runtime (true) or does not (false).
set -u
runs=${1:-20}
out=${2:-build/soak}
test=${3:-io.github.lingshf.pianocoach.EmulatorJourneyTest#everyLibraryNoteLinksToItsEngravedNote}
expect_asan=${EXPECT_ASAN:-}
pkg=io.github.lingshf.pianocoach
mkdir -p "$out"
pass=0
fail=0
crash=0
asan=0
loaded=unknown
for i in $(seq 1 "$runs"); do
    adb logcat -c
    adb shell am force-stop "$pkg"
    adb shell am instrument -w -e class "$test" "$pkg.test/androidx.test.runner.AndroidJUnitRunner" >"$out/run-$i.txt" 2>&1 &
    runner=$!
    if [ "$i" = 1 ]; then
        # Evidence the sanitizer is really loaded (or not) in the app process. Its maps are only readable as
        # the app, so they are read through run-as; wrap.sh preloads the runtime before the app starts.
        app=""
        for _ in $(seq 1 60); do
            app=$(adb shell pidof "$pkg" | tr -d '\r')
            [ -n "$app" ] && break
            sleep 1
        done
        app=${app%% *}
        if [ -n "$app" ]; then
            loaded=$(adb shell run-as "$pkg" cat "/proc/$app/maps" | grep -c libclang_rt.asan)
        else
            app=none
        fi
        echo "asan runtime mappings in pid $app: $loaded" | tee "$out/asan-loaded.txt"
    fi
    wait "$runner"
    adb logcat -d >"$out/logcat-$i.txt"
    result=pass
    bad=0
    if grep -qE "^OK \\([0-9]+ tests?\\)" "$out/run-$i.txt"; then pass=$((pass + 1)); else fail=$((fail + 1)); result=FAIL; bad=1; fi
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
runtime=ok
if [ "$expect_asan" = true ]; then
    case "$loaded" in '' | *[!0-9]* | 0) runtime=bad ;; esac
elif [ "$expect_asan" = false ]; then
    [ "$loaded" = 0 ] || runtime=bad
fi
if [ "$runtime" = bad ]; then
    echo "The ASan runtime mappings ($loaded) do not match EXPECT_ASAN=$expect_asan: the soak is not evidence." | tee -a "$out/summary.txt"
fi
[ "$fail" = 0 ] && [ "$crash" = 0 ] && [ "$asan" = 0 ] && [ "$runtime" = ok ]
