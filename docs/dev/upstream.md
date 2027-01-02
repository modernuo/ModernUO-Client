# ClassicUO changes

This client began as a fork of [ClassicUO](https://github.com/ClassicUO/ClassicUO), but its history does not contain ClassicUO's commits, so Git cannot tell what is new there. This page is the marker.

**Checked up to:** `392ff0013` (2026-12-23)

Every ClassicUO commit up to that one is in this client, was left out on purpose, or is listed as open below.

## Look for new changes

```
git fetch https://github.com/ClassicUO/ClassicUO.git main
git log --no-merges --oneline 392ff0013..FETCH_HEAD
```

For each commit: port it, leave it out, or list it as open. Then move the hash and date above, in the commands too, in the same docs commit.

- Port by meaning, not by cherry-pick: packets, world state, assets and drawing work differently here. Bring its tests along.
- Name the source in the commit message: `From ClassicUO <hashes>, by <author>.` `git log --grep "From ClassicUO"` then lists the ports.
- Facts about graphics go into the pack, not into code ([pack-format.md](pack-format.md)).

## Open

| Commits | What | State |
|---|---|---|
| `bfd69d853` `80dcbe1f1` | Season art of New Legacy, switched on by the server (character list flag `0x10000`) | In work. The walking part is in |
| `072efcdcf` `9d1f0e0be` `e9c26664d` `c8e31b501` `f00b219b4` | Window size with DPI scaling, language on Unix, file names ignoring case, folder for the default seasons | Being compared with our code |

## Left out on purpose

| Commits | What | Why |
|---|---|---|
| `7104c5d9b` `63c3a2e9f` `ba7c3123e` | `longtext`: a server lets a gump text field send more than 239 characters | Not in the original client (checked 4.0.11c to 7.0.119.0), which stops at 239 whatever the gump says. Servers refuse longer entries |
| `5b3086287` | Load changed loose art without a restart | Client files do not change while the client runs |
| `7335535a1` | Animations that exist only in `verdata.mul` | The converter does not read `verdata.mul` |
| `7e816b695` | Order of statics at the same height | ClassicUO took it back (`b5b77ea14`) |
| `dc10f399b` `35ddaed65` | Size and centring of tiled buttons | Replaced by `c2cfeaa72`, which we match |
| `3fff5002b` (part) | Text measuring without returns and spaces | Ours counts them on purpose |
