#!/usr/bin/env bash
exec >>"$JOB_DIR/out.log" 2>&1
# Run a matching mount shard wrapper with MOUNT_FLAGGED set to its prior flagged.json.
# Only flagged poses are replayed and captured; every client retains its hard timeout.
: "${MOUNT_FLAGGED:?Set MOUNT_FLAGGED to the detector job flagged.json}"
source "$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)/job-sweep.sh"
