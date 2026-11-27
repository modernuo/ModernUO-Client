#!/usr/bin/env bash
exec >>"$JOB_DIR/out.log" 2>&1
export MOUNT_START=48 MOUNT_COUNT=2
source "$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)/job-sweep.sh"
