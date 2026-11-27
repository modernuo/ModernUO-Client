#!/usr/bin/env bash
exec >>"$JOB_DIR/out.log" 2>&1
export MOUNT_RENDERER=legacy
source "$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)/job-alloc.sh"
