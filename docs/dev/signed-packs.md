# Signed packs (optional)

**Signing is optional.** With the defaults nothing is signed and nothing is checked. An unsigned pack is a normal pack. There is no central key and the project has no key of its own. A shard that wants signed packs makes its own key. The file format is in [pack-format.md](pack-format.md), "Signature".

## Converter options

| Option | Meaning |
|---|---|
| `--create-pack-key <key.pem>` | Write a new P-256 private key and print its fingerprint. Stands alone, apart from the password options |
| `--sign-key <key.pem>` | Sign the pack that this command writes. At most twice, for two different keys. Needs `--out` |
| `--sign-key-password-file <file>` | Read the key's password from this file. Line ends at its end are dropped |
| `--no-key-password` | The key has no password. Required for such a key, and for making one |
| `--sign-only --out <pack> --sign-key <key.pem>` | Sign an existing pack. Takes no other command or stage |
| `--verify-files --out <pack>` | Compare all files with the manifest and show the signature. Needs no UO install. Writes nothing |
| `--expect-key <fingerprint>` | With `--verify-files` or `--verify-only`: fail unless this key signed the pack |

```
dotnet run -c Release --project <repo>/tools/Uo.Converter -- --create-pack-key <key.pem>
dotnet run -c Release --project <repo>/tools/Uo.Converter -- --uo <uo-install> --out <pack> --sign-key <key.pem>
dotnet run -c Release --project <repo>/tools/Uo.Converter -- --sign-only --out <pack> --sign-key <key.pem>
dotnet run -c Release --project <repo>/tools/Uo.Converter -- --verify-files --out <pack> --expect-key <fingerprint>
```

The password comes from `--sign-key-password-file`, else from the environment variable `UO_PACK_KEY_PASSWORD`, else from a question on the console. It is never an argument. Without a console and without the other two the command fails instead of waiting. Two keys given by file or variable share one password.

Exit codes:

| Command | 0 | 1 | 2 |
|---|---|---|---|
| `--create-pack-key` | key written | refused | |
| `--sign-only` | signed | refused, or the manifest cannot be read | files differ from the manifest, the manifest is not usable, or the folder holds a copy of a key or password file |
| `--verify-files` | files match; the signature, if any, is intact (and by the expected key) | refused, or the manifest cannot be read | files differ, the manifest is not usable, the signature is damaged or wrong, or the expected key did not sign |
| `--verify-only` | verify passed | refused, or an error | verify failed, the signature is damaged or wrong, or the expected key did not sign |
| a conversion with `--sign-key` | converted and signed | refused, or stopped by an error | verify failed, or the pack could not be signed |

**Without `--expect-key` a pack signed by anyone passes, and so does an unsigned one.** The check then only says that a signature, if there is one, fits the manifest. Give `--expect-key` to check who signed.

Signing rules:

- A signature goes only on a manifest that matches every file of the folder. Signing hashes the whole pack once more.
- The command refuses a key or password file inside the output pack, and a folder that holds a copy of one.
- With `--only` for `render-clips`, `render-poses`, `render-profiles` or `render-placement-patches` and a key, the folder is compared first. If it differs, nothing is changed (exit code 2).
- A command that writes a pack without `--sign-key` removes an old signature before its first change. It says `the pack is now unsigned`.
- Report commands refuse the signing options. `--verify-only` refuses `--sign-key`.
- A published pack in a protected packs root is immutable, so `--sign-only` refuses it. Sign before you publish. `--verify-files` may read it.

## Keys

**Make a key.** `--create-pack-key` asks for a password (twice at a console) and writes an encrypted PEM file (PKCS#8, AES-256-CBC, PBKDF2 with SHA-256, 600,000 rounds). On Linux and macOS only the owner can read the file. On Windows it gets the folder's rights, so pick a folder that only you can read. The command never overwrites a file. It refuses a path inside a pack, inside a git checkout or under a protected packs root. It prints the fingerprint, which is what goes into `pack_keys`. It is public.

**Keep it.** One key per shard, with the person who publishes. Never put the key or its password in a pack, a repository or anything that players download.

**Back it up.** Keep a copy of the key file on a medium that is not online, and the password apart from it. A lost key or password cannot be recovered. You then make a new key and every client needs the new fingerprint.

**Change it.** `pack_keys` is a list and a pack can carry two signatures.

1. Make the new key.
2. Sign each pack with both: `--sign-key <old.pem> --sign-key <new.pem>`, in the same command. Signing replaces the whole file, so a later command with one key leaves one signature.
3. Ship settings that list both fingerprints.
4. When your players have those settings, sign with the new key only and drop the old fingerprint.

If a key is stolen, drop its fingerprint from the settings you ship and sign with a new key at once. There is no other way to revoke a key: a client that still lists it still accepts it.

## Client settings

All are in `settings.json`. The client has no command line or environment override for them.

| Key | Default | Values |
|---|---|---|
| `pack_signature` | `"off"` | `"off"`: `manifest.sig` is not opened. `"warn"`: the client starts, and says on the login screen and in the log what is wrong. `"require"`: the client does not start without a good signature by a key in `pack_keys`, and says why. Case is ignored. An unknown word counts as `warn`. Read once at startup |
| `pack_keys` | `[]` | The trusted fingerprints, `p256:` and 64 hex digits. Used when `pack_signature` is not `"off"`. With `require` and an empty list, every pack is refused. The client adds nothing to the list by itself |
| `pack_report` | `false` | `true`: answer a shard that asks which pack the client uses (see "Shard messages") |
| `loose_files` | `true` | `false`: read no loose files from outside the pack (see below). Independent of the other three. Read once at startup |

**The file check.** When `pack_signature` is not `"off"` or `pack_report` is on, the client also compares the pack's files with the manifest. It does this after the start, on one low-priority thread. With both off there is no thread and no file is opened.

- A difference is shown on the login screen and, in the game, as a system message each time you enter the game. With `require` a message box opens too, if the login screen is up when the result arrives. **The client does not stop or disconnect, in any mode.** `require` refuses only at start, and only for the signature.
- With `pack_report` alone the player is told nothing about the result.
- `anim/`, `gumps/`, `text/` and `audio/` files are hashed only when their size or date is not the one in the note of the last complete check. A change that keeps both is not found. All other files are hashed at every check.
- The note is written after a check with no difference. It lies in the per-user folder `pack-checks` beside `art-layouts` (`%LOCALAPPDATA%\ModernUO\pack-checks`, `$XDG_CACHE_HOME/ModernUO/pack-checks`, `~/Library/Caches/ModernUO/pack-checks`; `<dir>-pack-checks` beside `MUOC_SHARED_CACHE_DIR` when set). Deleting it only means that the next check hashes everything.
- The check runs once after the start. It does not watch the folder. A shard's question lists the folder again (see "Shard messages").
- At the end of a check the folder is listed once more. If a file is new, gone, or has another size or date, the result is dropped and the check runs again. If the folder has changed again by then, the pack counts as different and the message says that it was changed during the check. The player and a shard that asked get the same result.
- When a check runs again, the login screen's earlier message about the files is withdrawn until the new result is there.
- While `pack_signature` is not `"off"` or `pack_report` is on, `art_layout_cache` does nothing, because the client must use the art that is checked.
- On Windows a patcher cannot replace a pack file with a move over it while the client has the file open, which includes this check. `File.Replace` works on a file that only this check has open. Other parts of the client keep pack files open during play and do not allow it, `gumps/gumps.bin` for example. Do not update the pack of a running client: publish a new folder and start new clients with it.

**A pack that is not complete.** With any setting, a pack file that is missing, cannot be read or is damaged when the client first loads its files opens a message box with the file's name and the advice to repair the pack. The client then ends. A damaged `text/cliloc.bin` or `text/speech.bin`, and a missing or damaged sound or music file, are only logged; the client goes on without them. An entry of `loose/prof.txt` that is not complete (no `end`, or a keyword without its value) is skipped and logged.

**`loose_files: false`.** The client does not read `files_override`, `Clilocs.txt`, `Sounds/*.wav` or the text and def tables in the UO folder, nor the world map's own files beside the client (`Data/Client` `*.map`, `*.csv`, `*.xml`, `*.zones.json` and `MapIcons`). The pack's `loose/` folder is still read. One trace line in the log starts with `loose_files is off:` and names what was ignored. A pack converted before `loose/` existed then has none of those tables, so convert it again.

## For shard operators

Signing is optional. Use it if you want players to know that a pack is yours and complete, or want to know which pack a client says it runs.

A closed client is these settings, shipped by your launcher or download:

```json
"pack_signature": "require",
"pack_keys": [ "<your fingerprint>" ],
"loose_files": false
```

Add `"pack_report": true` if your server asks.

**What it gives:**

- The client refuses to start with an unsigned pack, a pack signed by another key, or a manifest that was changed after signing.
- Changed, missing and extra files are found and shown to the player, and reported to a server that asks.
- Loose files and overrides are not read.

**What it does not give:**

- The client is open source. A changed client can skip every check and say anything. **A report proves nothing.** Use it to flag and ask, not to ban. The reverse also holds: an unknown hash can be an honest player with an old or self-converted pack.
- A player can edit `settings.json`. The refusal message even says to set `warn`. These settings hold for a player who leaves them alone.
- A player with changed files can still play. See "The file check".
- An old pack that you signed stays valid. Compare the reported hash with the packs you have released.
- `Data/Client/*.txt` beside the client (vegetation, trees, chairs, containers and other lists) is still read, with `loose_files` off too, and is not checked. Editing `vegetation.txt` can change what "Hide vegetation" removes. You can forbid that option (see "Shard messages").
- In `anim/`, `gumps/`, `text/` and `audio/`, a change that keeps a file's size and date passes the check.
- Nothing looks at the client's memory, the graphics driver or overlays.

**Publishing.** Convert, sign, then run `--verify-files --expect-key <your fingerprint>`. Publish `manifest.sig` with the pack. Your patcher must fetch it too, although the manifest does not list it. Do not let a launcher put its own files into the pack folder: an extra file counts as a difference.

## Shard messages

For server authors. **ModernUO does not send these messages yet.** Both are sub-commands of packet `0xF0`. Lengths and numbers are big-endian.

**Which pack do you use (`0xF0 0x50`).** Server to client, 5 bytes:

| Offset | Bytes | Value |
|---|---|---|
| 0 | 1 | `F0` |
| 1 | 2 | length, `00 05` |
| 3 | 1 | `50` |
| 4 | 1 | version, `01` |

Client to server, 38 bytes:

| Offset | Bytes | Value |
|---|---|---|
| 0 | 1 | `F0` |
| 1 | 2 | length, `00 26` |
| 3 | 1 | `50` |
| 4 | 1 | version, `01` |
| 5 | 1 | state of the file check: 0 not checked, 1 running, 2 match, 3 differ |
| 6 | 32 | SHA-256 of the `manifest.json` that the client loaded at start |

- The client answers only with `pack_report` on. Otherwise it sends nothing. A question of another length or version is ignored.
- One question per connection is answered. Later ones are ignored.
- State 1 is followed by one more answer when the check ends, if the connection is still open. That answer can be 0 (the check failed), 2 or 3.
- Before it says match or differ, the client lists the folder again. If a file is new, gone, or has another size or date, the check runs again (answer 1, then the result). A folder that changes again meanwhile is answered with 3.
- The player is told at the question, with one log line and one system message. The answer to a question during the login is sent at once, and the system message comes when the player enters the game. It is dropped if the connection ends before that.
- The answer does not say whether the pack is signed or what `pack_signature` is.

**Allow or forbid options (`0xF0 0x51`).** Server to client, 9 bytes, no answer:

| Offset | Bytes | Value |
|---|---|---|
| 0 | 1 | `F0` |
| 1 | 2 | length, `00 09` |
| 3 | 1 | `51` |
| 4 | 1 | version, `01` |
| 5 | 4 | forbidden bits: bit 0 (value 1) "Hide vegetation", bit 1 (value 2) "Trees to stumps" |

- Unknown bits are ignored. A message of another length or version changes nothing.
- A later message replaces the earlier one. A new connection starts with nothing forbidden. A server that sends nothing forbids nothing.
- While an option is forbidden, it has no effect, its box in the options is greyed out and its macro only says that it is not allowed. The player's profile keeps the choice.
- It needs no setting and works with any pack. As with the report, a changed client can ignore it.
