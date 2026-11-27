set -euo pipefail
H="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
: "${STATE_ROOT:?Set STATE_ROOT to the durable benchmark state directory}"
: "${MOUNT_SCRATCH_ROOT:?Set MOUNT_SCRATCH_ROOT to this task scratch directory}"
: "${PACK_ROOT:?Set PACK_ROOT to the immutable packs directory containing CURRENT}"
: "${MUOC_TEST_USER:?Set MUOC_TEST_USER to the account assigned to the bench runner}"
: "${JOB_DIR:?Only run this script through the job runner}"
WORKTREE_ROOT="${WORKTREE_ROOT:-$(cd "$H/../.." && pwd)}"
NEW="${MOUNT_NEW_BIN:-$MOUNT_SCRATCH_ROOT/publish}"
BASE="${MOUNT_BASE_BIN:-$MOUNT_SCRATCH_ROOT/base-publish}"
TABLE="$WORKTREE_ROOT/src/Uo.Pack/MountTable.cs"
PIN="$STATE_ROOT/tools/benchpin.py"
DRIVER="$STATE_ROOT/measure/legacy-instanced/run_arm_li.py"
FS="$STATE_ROOT/measure/cot-gradient/fsbench.py"
export DOTNET_GCHeapHardLimit=0x200000000 MUOC_TEST_USER
export RUN_PACK="$PACK_ROOT/$(tr -d '\r\n' < "$PACK_ROOT/CURRENT")"
[[ -z "${MUOC_LANE:-}" ]] || { echo 'requires resource bench'; exit 1; }
[[ -z "${BENCH_ACCOUNT:-}" || "$MUOC_TEST_USER" == "$BENCH_ACCOUNT" ]] || exit 1
source "$STATE_ROOT/measure/lanes/lane-lib.sh"
trap lane_release_all EXIT
lock_roots=("$STATE_ROOT/locks")
[[ -z "${LEGACY_LOCK_ROOT:-}" ]] || lock_roots+=("$LEGACY_LOCK_ROOT")
for d in "${lock_roots[@]}"; do
  [[ ! -e "$d/$MUOC_TEST_USER.owner-hold" && ! -e "$d/$MUOC_TEST_USER.lock" ]] || exit 1
done
lane_lock largescene 60
lane_lock benchfx 60
lane_lock "$MUOC_TEST_USER" 60
for d in "${lock_roots[@]}"; do
  [[ ! -e "$d/$MUOC_TEST_USER.owner-hold" ]] || exit 1
done
[[ -s "$NEW/build-info.txt" && -x "$NEW/muoc.exe" ]]
cp "$NEW/build-info.txt" "$JOB_DIR/new-build-info.txt"
sha256sum "$TABLE" > "$JOB_DIR/mount-table-sha256.txt"
cp "$TABLE" "$JOB_DIR/MountTable.cs"
cd "$NEW"
