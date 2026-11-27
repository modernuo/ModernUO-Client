#!/usr/bin/env bash
exec >>"$JOB_DIR/out.log" 2>&1
source "$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)/common.sh"
: "${MOUNT_START:=0}" "${MOUNT_COUNT:=2}"
for renderer in gpu legacy; do
  for switch in 0 1; do
    out="$JOB_DIR/$renderer-$switch"; mkdir -p "$out/shots"
    extra=(); [[ -z "${MOUNT_FLAGGED:-}" ]] || extra=(--flagged "$MOUNT_FLAGGED" --only-flagged)
    python -I "$H/prepare.py" --table "$TABLE" --out "$out" --start "$MOUNT_START" --count "$MOUNT_COUNT" --renderer "$renderer" --switch "$switch" "${extra[@]}"
    enabled=false; [[ $switch != 1 ]] || enabled=true
    python -I "$PIN" python -I "$DRIVER" --exe "$NEW/muoc.exe" --renderer "$renderer" --pack "$RUN_PACK" --user "$MUOC_TEST_USER" --script "$out/scene.txt" --out "$out/client.log" --status "$out/status.json" --timeout 280 --ecscheck 0 --setting "effect_mobile_order=$enabled" --env MUOC_ORDER_CHECK=1 --env "MUOC_BENCH_SHOTS=$(cygpath -w "$out/shots")"
    grep -q 'driver> log MOUNT_SWEEP_CLEANUP_DONE' "$out/client.log"
  done
done
python -I "$H/analyze.py" "$JOB_DIR"
