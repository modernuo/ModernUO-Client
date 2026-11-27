#!/usr/bin/env bash
exec >>"$JOB_DIR/out.log" 2>&1
source "$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)/common.sh"
[[ -s "$BASE/build-info.txt" && -x "$BASE/muoc.exe" ]]
cp "$BASE/build-info.txt" "$JOB_DIR/base-build-info.txt"
# Interleave base/branch, switch off/on; inherited checker variables are stripped by fsbench.
for renderer in "${MOUNT_RENDERER:-gpu}"; do
  [[ "$renderer" == gpu || "$renderer" == legacy ]]
  plan="$(python -I "$H/prepare_alloc.py" "$renderer")"
  for switch in false true; do
    slot=0
    for arm in base new new base; do
      slot=$((slot+1)); bin="$BASE"; [[ $arm != new ]] || bin="$NEW"
      tag="$renderer-$switch-$slot-$arm"
      python -I "$PIN" python -I "$FS" --exe "$bin/muoc.exe" --mode "$renderer" --user "$MUOC_TEST_USER" --tag "$tag" --out "$JOB_DIR/fs.jsonl" --plan "$plan" --windows 2 --timeout 130 --keeplog "$JOB_DIR/$tag.log" --setting "effect_mobile_order=$switch" --env DOTNET_TieredCompilation=0 --env MUOC_BENCH_NOSHOT=1
      grep -q 'plan done' "$JOB_DIR/$tag.log"
    done
  done
done
python -I "$H/analyze_alloc.py" "$JOB_DIR/fs.jsonl"
