#!/usr/bin/env bash
exec >>"$JOB_DIR/out.log" 2>&1
# PARKED: coordinator submits only after explicit owner quiet-machine authorization.
[[ "${MOUNT_QUIET_AUTHORIZED:-}" == 1 ]] || { echo 'PARKED: quiet-machine owner authorization required'; exit 2; }
source "$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)/job-alloc.sh"
