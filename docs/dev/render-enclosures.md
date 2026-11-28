# Explicit rendering groups

T10 integrates continuity and foliage through T09 source-bound placement membership.
Enclosure profiles, admission and neutral preparation are available; production
enclosure scheduling awaits replay T3/T4. `render_group_metadata` defaults
off; enclosure geometry additionally requires `render_metadata` (also default
off). Unknown groups use the existing logic. No graphic, coordinate proximity,
seasonal replacement, or visual similarity creates a membership.

An enclosure is a reviewed shared profile, authored in `profiles.json`:

```json
{
  "name": "display-case",
  "status": "reviewed",
  "enclosure": {
    "template": 7,
    "contentSocket": 1,
    "frontSocket": 2,
    "rearSocket": 3,
    "content": [0, 0, 512, 512, 0, 20],
    "front": [0, 480, 512, 512, 0, 20],
    "rear": [0, 0, 512, 32, 0, 20]
  }
}
```

`template` is the explicit T09 template ID. Each socket is an opaque unsigned
32-bit T09 member socket; the three values must differ. Zero is legal. A member
must have the `enclosure` role and the matching socket to act as content, front,
or rear. A content socket may have no placed member: the local region can still
relate server-created ground items. These meanings belong only to the declared template/profile pair.
Profile IDs assigned by sorted names do not encode socket meanings. Multiple
profiles cannot bind the same template/socket pair. Geometry profiles cannot
also carry slices, footprints, seated landmarks, or weapon classes.

Each six-integer region is `[left, top, right, bottom, minZ, maxZ]`. X/Y use
signed 1/256-tile map coordinates, +X/+Y in map axes, relative to the template's
physical origin. Z uses UO Z units relative to that origin. All intervals are
half-open and nonempty; X/Y are bounded by ±1,048,576 and Z by ±1024. Front and
rear regions project to map X−Y column intervals, independently of sprite trim.
There is no implicit mirror or rotation of a placement template.

An admitted explicit static content member must share the face's group instance and
template, lie in the local content volume at its current physical anchor, and
overlap that face's projected columns and Z interval. Membership alone supplies
no depth. Server-created ground items query only the authored volumes reached
by their physical anchors; this computes a relation without assigning them
membership or shipping their serials. Unknown static walls/floors are not
reclassified as contents. Missing front art emits no enclosure relation. Inconsistent
front/rear constraints are explicitly marked as conflicting. The relation does not change opacity,
blend state, tie rank, or strip splitting, and does not order unrelated walls or
floors. It never supplies collision, targeting, mounted state, pacing, or
outgoing packet data.

Foliage groups fade resident members of the same explicit group, including
nonlinear offsets and seasonally replaced art. Valid unloaded members remain in
the directory; they do not cause a chunk load. Revoked source blocks make the
group fall back. The nine legacy tree-union ranges remain the absent-group
fallback. The CoT reference keeps its independently collected prequeue
admission list and opacity histories.

Continuity sockets name a subconnection within a template instance. Equal
sockets connect only explicit `continuity` members. Each piece keeps its own
physical anchor, face coverage, and depth. Adjacency does not join two counters.

Pack build/verify validates profile bindings against the admitted group catalog.
Install groups before materializing enclosure profiles. A group edit cannot leave
an installed enclosure profile dangling; remove/rebind that profile first. Both
front and rear sockets need explicit Enclosure members in the template. A facet
with invalid bindings falls back for all enclosure relations while unrelated
roles retain their behavior.

The runtime spatial directory permits at most 64 reached chunks per volume,
64 candidate volumes per chunk, and 1,048,576 volume references per facet.
Unsupported reach refuses the enclosure consumer atomically with a diagnostic.
Unloaded faces do not load chunks. Block residency, binding and revocation changes
advance an index version for the future immutable frame adapter. Each piece keeps
its own depth; known continuity extensions retain the existing three-tile reach
and cap geometry. Group foliage statics use the existing individual-view
replacement path so baked statics cannot bypass their fade policy.

Enclosure preparation currently emits one immutable relation per reached authored
group into a caller-provided span (64 entries cover the admitted maximum). A short
output span returns -1 and the caller must discard its partial result. Explicit
contents of overlapping cases retain their separate instance identities. Unbound
candidates can receive multiple relations; they are not collapsed into a shared
unconditional key.

**Replay-dependent work remains:** the T3/T4 immutable frame/submission adapter
must consume these relations while preserving unrelated wall/floor ordering,
opacity, ties and pass policy in both actual submission paths. A whole-item global
depth clamp is insufficient: a front face and a floor can require incompatible
scalar bounds. No live depth adapter or cache-key rewrite ships here. Current live
enclosure ordering therefore retains the original behavior. The backend probes
exercise compatible synthetic records, not this deferred frame integration.

The contained `MUOC_RENDER_GROUP_ORDER_CHECK=1` checker compares enclosure
relations with independent scalar arithmetic in developer builds. Its current
hooks cover neutral preparation; live enclosure checker coverage awaits that
frame adapter. Offline
geometry/submission tests and quiet diagnostics do not establish device pixels
or a performance budget. Replay T3/T4 and later T14 device acceptance remain
separate gates; no switch is graduated by this work.
