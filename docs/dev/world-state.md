# World state: records and WorldWriter

This page explains where the state of items, mobiles and effects lives, how a packet changes it, what runs on it each frame, and how to add to it.

There is no ECS library in the client. The state lives in our own record store. `Ecs` in project, folder, type and variable names (`ClassicUO.Ecs`, `Game/Ecs`, `WorldEcs`) is left over from an earlier library.

The short version:

- Every item and mobile the world holds has one **record**, found by serial. A record has **components** (values) and **tags** (yes or no).
- `Item` and `Mobile` objects still exist. Most of their state properties only read the record.
- Packet handlers do not set world fields. They call an operation of `WorldWriter`.
- All of this runs on the game loop thread. Nothing is synchronised.

## What is stored where

### The record store (`src/ClassicUO.Ecs`)

| File | What it has |
|---|---|
| `Components.cs` | The component and tag types |
| `Records.cs` | `Records` (read, write, create, delete) and `RecordQueries` (walks over many records): the only way in from outside the project |
| `Record.cs` | `Record` (the handle), `EcsRow` (one lookup for several reads), `RecordSet` (the children of a parent) |
| `RecordStore*.cs` | The storage. Its members are internal |
| `WorldMirror.cs` | The serial index, creation and removal of item and mobile records, child order, worn layers, contents cache |
| `MobileClockSystem.cs`, `RangeSweepSystem.cs`, `MirrorSpriteExtract.cs` | Read-only scans |

A `Record` is a slot number with a generation. After its record is deleted, the handle reads as null for good, even when the slot is used again (`Records.IsNull`).

The store keeps a component where it is read best. `RecordStore.Columns.cs` has the layout:

- **In the slot** (48 bytes per record): `Serial`, `Graphic`, `Hue`, `Position`, `Flags`, `Facing`, `ItemData` (amount, layer, child order). `ItemDrawRow` is a view of the same bytes, not a copy.
- **In parent indexes:** `EquippedOn` and `ContainedIn`. They name the parent by serial, because a child can arrive before its parent.
- **In mobile blocks:** `AnimationState`, `AnimationTimer`, `MobileInputs`, `MobileClock`, `Steps`, `EquipmentSlots`, `MobileRenderState`, `MobileTraits`, `MobileNotoriety`.
- **In sparse sets,** for what few records have: `EntityName`, `Vitals`, `ItemPrice`, `ItemTraits`, `SpellbookContent`, `ItemOffset`, `BoatSteps`, `ActiveItemEntry`, `EffectState`.

Many optional components are added at the first value that is not the default. A missing one means the default (no name, 0 hits, price 0).

Effects and entries of the active item list are records too, but they have no serial and are not in the serial index.

### The client side (`src/ClassicUO.Client/Game/Ecs`)

| Type | Role |
|---|---|
| `WorldEcs` (`World.Ecs`) | Owns the `WorldMirror` (`Mirror`) and the systems. Its `Commit*` methods write records for `WorldWriter` |
| `WorldWriter` (`World.Writer`) | The operations that change world state |
| `WorldState` (`World.State`) | Reads of children: `Contents`, `Children`, `FindChild`, `WornItem`, `WornView`. `SnapshotContents` is for a walk that changes what it walks |
| `EcsScalars` | The record reads behind the properties of `Item` and `Mobile` |

The objects of the character creation and race change previews have records in a separate mirror, `WorldEcs.Previews`. No system or world lookup sees them.

### Class A fields

Class A fields are the world-state fields of `GameObject`, `Entity`, `Item` and `Mobile`. There are two kinds. `ClassAMemberTests` has the full list of both.

**Record-only.** The property has a getter that reads the record, no setter and no backing field: `Graphic`, `Hue`, `Flags`, `Direction`, `Amount`, `Container`, `Layer`, `Name`, `Hits`, `Mana`, `Price`, `Race` and more. An object without a record (destroyed, replaced, or never committed) reads the defaults.

**With a setter,** written only by `WorldWriter`:

- `X`, `Y`, `Z`: a copy of `Position`, kept because the draw and update walks read it for every object;
- `Serial`;
- on `Mobile`: `NotorietyFlag`, `IsDead`, `IsRunning`, `LastStepSoundTime`, `StepSoundOffset`;
- on `Item`: `AnimIndex`, `ExecuteAnimation`, `LastAnimationChangeTime`, `LastStepTime`, `IsMulti`.

Do not add a setter or a cache field to a record-only member.

Where a value is on both sides, the operation computes it once and writes both from that result. It never copies one side to the other.

## From packet to record

1. `GameController` drains the socket before it updates the scene. `PacketHandlers.ParsePackets` calls the handler of each packet.
2. The handler (`Network/PacketHandlers/*.cs`) reads the packet, finds the object and calls one `WorldWriter` operation or a few. Gump updates, sounds and messages stay in the handler.
3. The operation:
   1. **Checks** that no other operation is open and that the world holds this object (`Admitted`, `Accepted`), before any change.
   2. **Computes** every new value from the packet and the old state. All reads of the old state happen here.
   3. **Writes** the record (`WorldEcs.Commit*`), then the few fields kept on the object, from the same values.
   4. **Updates derived state:** for example `CommitMobileInputs`, `RefreshHitsPercentage`, `Item.RefreshGraphicState`.

An operation matches the meaning of a packet (`PlaceInContainer`, `Equip`, `SetHits`), not a field.

**Operations do not nest.** A nested call, or an object this world does not hold, is a bug in the caller. With `CuoDevTools` it throws. A release build logs an error once per kind. It rejects a nested operation; the placement and removal operations have a fallback for the other cases.

**Placement can be separate.** `UpsertWorldItem` and `UpsertMobile` write the object and return a `Placement`. The handler runs its callbacks and then calls `PlaceWorldItem` or `PlaceMobile`, which puts the object on its tile.

**The fold.** `Open(subject, fold)` starts an operation. Older code paths call `WorldEcs.Sync` or `PushInputs`, which write an object's record from its properties. Passing the object as `fold` skips those calls for it while the operation runs, because the operation commits the object itself. Pass `null` when the operation relies on those calls or does not cause any.

### Derived values on a mobile

- `MobileInputs`: what action selection and hue need (body, facing, dead, war mode, notoriety, steps). `MobileInputRules` computes it. An operation that changes one of its sources calls `CommitMobileInputs`.
- `MobileClock`: when the mobile next has work. Writes of the timer and the step queue keep it up to date.
- `EquipmentSlots`: the drawn equipment in paint order. A change adds the tag `EquipmentDirty`; the slots are rebuilt at the next update or draw that needs them. Its `Worn` part (the first item per layer) is kept by `WorldMirror` at once.

## Refs, rows and handles

`Records.Get<T>` returns a `ref` into the store. `Records.Row` returns an `EcsRow`, one lookup for several reads. Both are valid only until the next **structural change** of the store:

- a record is created or deleted;
- a component or a tag is added or removed.

Overwriting a component that exists is not a structural change.

Rules:

- Read the ref or row again after every call that may make a structural change. Treat a `WorldWriter` operation as one.
- If you need values across such a call, copy them first.
- Remove a tag before you take refs. `MobileAnimationSystem.TakeDirty` shows the pattern.
- Do not change the store inside a query. It throws. Collect serials, then act, as `MobileClockSystem` and `RangeSweepSystem` do.
- A `RecordSet` is stale once a child of that parent is added, moved or removed. A `Contents` span is valid until the parent's contents change.
- Never write `EquippedOn.Parent` or `ContainedIn.Parent` through a ref. The parent index would not follow.
- A handle can be kept if you test it. `WorldMirror.Epoch` changes when an item or mobile record is deleted, so a handle found at the same epoch still belongs to its serial.

A release build does not detect a ref kept too long. It reads old values, loses writes, or writes to another record. The remarks on `RecordStore` list the other misuse that is silent. The [stress build](#the-stress-build) finds kept refs.

To get the record of an object, use `Entity.TryRecord` in a property and `Entity.TryScalarEntity` in a system (it leaves previews out). `WorldMirror.TryGetEntity` finds a record by serial.

## What runs each frame

`GameScene.Update` calls `World.Update`, which runs these stages in this order:

| Stage | Work |
|---|---|
| `ChunkLoading` | Loads map chunks around the player |
| `ObjectToRemove` | Removes the item that was picked up |
| `Mobiles` | The mobile clock, then steps and animation of each due mobile, then the range sweep |
| `ActiveItems` | Corpse animation (`ItemAnimationAdvanceSystem`) and items whose name handles open, then the range sweep |
| `EffectsText` | Effects, then overhead text, then old world map entries |
| `EcsBookkeeping` | `WorldEcs.Update`: check summaries and developer tools |

Boats come right after it: `BoatMovingManager.Update` runs `BoatStepSystem`. Drawing follows the update.

**Mobiles.** `MobileClockSystem.CollectDue` scans the clocks and returns the mobiles that have work: queued steps, a frame or an idle action that is due, or name handles that open. `World` sorts them into the order of its mobile table, because tile order, footstep sounds and random draws depend on that order. `MobileAnimationAdvanceSystem` then updates each one:

- without queued steps: the idle action and the next frame;
- with queued steps: name handles, idle action, `StepSystem`, footstep sound, next frame.

`StepSystem` moves the walk offset (`InterpolateStep`) or finishes the step (`CompleteStep`: position, tile, queue).

**The range sweep** runs every 50 ms and removes what is out of range, mobiles in one stage and items in the next.

**Effects.** `EffectManager.Update` walks its list. Frame, lifetime and motion are in each effect's `EffectState`, advanced by `EffectSystem`.

**Boats.** `BoatStepSystem` takes the boats with a queued step in a fixed order, because one boat can carry another. It moves the boat, its parts and its passengers, or finishes the step.

These systems decide from components and write through `WorldWriter`. A system may write its own motion state directly: `EffectSystem` its `EffectState`, `BoatStepSystem` its queue.

## How drawing and picking read the state

The draw walk goes over map tiles, not over the store. Items, mobiles and effects on a tile are in `Game/Map/DynamicTileIndex`, which holds objects. From the object, the draw gets the record:

- **Items:** `ItemSpriteInput.Gather` reads `ItemDrawRow` in one lookup. `ItemSpriteExtract` turns the input into sprites.
- **Mobiles:** `MobileEntityLookup` finds the record. `MobileAnimationSystem.UpdateInPlace` fills `AnimationState` and `MobileRenderState` (action, frame, hue, offset) and rebuilds dirty equipment. `MobileSpriteExtract` turns them into sprites.
- **Effects:** `EffectSpriteExtract`, from `EffectState`.

Both renderers use these extracts. The GPU world makes sprite instances from them (`GpuWorldRenderer`), and Legacy makes batcher calls (`LegacySpriteSink`). A mobile without a record is not drawn. An item that changes how it looks must call `GpuItemGen.Touch`, so that the GPU item cache of its chunk is refreshed. `CommitItem` does this.

Picking runs on the same tile walk, through `CheckMouseSelection` in `Views/ItemView.cs` and `Views/MobileView.cs`. It reads the record through the object's properties. For mobiles, corpses and item art it also uses what the last draw stored in `SpritePickTable`, so that a click matches the picture.

## Example: an operation from packet to property

The price of a shop item (packet 0x74) goes through every layer. Follow it in the code, then copy the shape.

1. **Component** (`Components.cs`): `ItemPrice : IRecordData`, with one `uint Value`.
2. **Record write** (`WorldMirror.SetPrice`): finds the record by serial, overwrites the component, or adds it when the price is not 0. Returns false without a record.
3. **Commit** (`WorldEcs.CommitPrice`): does nothing unless the world holds this very object (`HoldsEntity`).
4. **Operation** (`WorldWriter.SetPrice`):

   ```csharp
   public void SetPrice(Item item, uint price)
   {
       if (item == null || !Admitted(nameof(SetPrice), item.Serial) || !Accepted(item, nameof(SetPrice)))
       {
           return;
       }

       using (Open(item, null))
       {
           _world.Ecs.CommitPrice(item, price);
       }
   }
   ```

5. **Property** (`Item.Price`): reads through `EcsScalars.Price`, with 0 as the default.
6. **Handler** (`PacketHandlers.Trade.cs`, `BuyList`): `world.Writer.SetPrice(it, p.ReadUInt32());`

For a new operation, also decide:

- **Does an existing operation fit?** Many packets share one (`SetHits` serves 0xA1 and 0x2D).
- **Is it more than one value?** Put graphic, hue, position, flags, container or layer in an `ItemState` or `MobileState` and commit once (`CommitItem`, `CommitMobile`). `SetMobileBody` is a good model.
- **Is it an input of a mobile?** End with `CommitMobileInputs`.
- **Is it drawn on items?** Call `GpuItemGen.Touch`.
- **Does it write a field that keeps a setter?** Add the operation to `WriteSiteScanner.FunnelOperations` and to the list in `Only_The_Funnel_Operations_Are_Exempt`, both in `WriteSiteBudgetTests.cs`.
- **Tests:** the operation in `WorldWriterTests` or `WorldWriterMobileTests*`, including a call for an object the world does not hold.

### Adding a component

Prefer a free bit or byte in `ItemTraits` or `MobileTraits` for a small value. A new component needs all of these:

- the type in `Components.cs`;
- its presence bit and storage in `RecordStore.Columns.cs`. A sparse one also needs its bit in `Bit.SPARSE`, its set in `RecordStore.cs`, a line in `ReleaseSparse` and in `Clear` there, and a line in `RecordStore.Stress.cs`;
- its bytes and its field list in `Replay/ReplayComponentCodec.cs`. A new field in an existing component needs this too;
- an entry in `RecordStoreKinds.cs` in the tests, and a scene in `MirrorParityTests` that sets every field;
- for a mobile: `MirrorExtras`, `TryGetExtras` and `CarryMobileExtras` in `WorldMirror`. A dying mobile gets a new serial and a new record, and only what is carried over survives.

## Adding a new read or update path

A new way to read or update state lands next to the old one:

1. **Switch.** Add a key to `Configuration/Settings.cs`, default off. Every setting also needs an entry in `Replay/ReplaySettingClassifications.cs`; a test fails without it.
2. **Checker.** Add a `CUO_<NAME>_CHECK` environment variable. It runs the old path next to the new one on the same input, logs each mismatch with the object and both values, and prints a periodic summary with the switch state and the mismatch count. Checkers and `CUO_*` overrides exist only with `CUO_DEVTOOLS`. Where to put the file and how to hook it in: [diagnostics.md](diagnostics.md).
3. **Tests** for both switch states. Build both `CuoDevTools` variants.
4. **Docs.** Add the switch to the [settings.md](settings.md) and to [testing/switches.md](../testing/switches.md).
5. **Retirement.** After the switch has been on by default for a while, delete the old path, the switch, the checker and their tests together. An old `settings.json` with the key still loads.

## Checks and tests

At run time:

- `CUO_FUNNEL_CHECK=1` (developer builds) reports writes to the fields with a setter, and to a mobile's step queue and timer, made outside an operation.
- `-ecscheck <frames>` compares the objects with their records every that many frames and logs differences.

Tests, in `tests/ClassicUO.UnitTests`:

| Test | Fails when |
|---|---|
| `Ecs/ClassAMemberTests` | A record-only member gets a setter or a backing field, or a member with a setter loses it |
| `Ecs/WriteSiteBudgetTests` | The number of direct writes outside `WorldWriter` changes |
| `Ecs/SeamTests` | Code outside `ClassicUO.Ecs` could reach the store past `Records` and `RecordQueries` |
| `Ecs/RecordStore*Tests` | The store itself is wrong, or a component is missing from the test list |
| `Ecs/MirrorParityTests`, `Replay/ReplayReferenceTests` | The same packets give another state |

`MirrorParityTests` and `ReplayReferenceTests` are compiled only with `CuoDevTools`. The commands below set variables in shell syntax; `<repo>` is the checkout.

### The write-site budget

`WriteSiteBudgetTests` scans the sources of `src/ClassicUO.Client` with regular expressions. It counts direct writes to the class A fields that have a setter, and calls of the mobile's step queue methods, per file and field. It compares the counts with `Ecs/WriteSiteAllowlist.txt`.

The count may only go down. The test fails on a new write, and also when the allowlist is above the real count. Regenerate the allowlist only on purpose, and say why in the PR:

```
CUO_WRITE_BUDGET_REGEN=1 dotnet test <repo>/tests/ClassicUO.UnitTests -c Release --filter WriteSiteBudgetTests
```

`CUO_WRITE_BUDGET_DUMP=<file>` writes every site found, as `file:line:field:receiver:kind`.

### The stress build

`-p:CuoRecordStress=true` builds a variant that finds refs kept too long. Every structural change moves the store's arrays and spoils the old ones, so a kept ref shows at once. A `RecordSet` used after its children changed throws.

```
dotnet test <repo>/tests/ClassicUO.UnitTests -c Release -p:CuoRecordStress=true
```

One failure is expected: `EffectPoolTests.A_Warm_Pool_Allocates_Nothing_Per_Effect`, because the new arrays are allocations.

The variant has its own output folders (`stress`) and works with both `CuoDevTools` values. It is slow; do not measure with it.

### The parity reference files

`MirrorParityTests` and `ReplayReferenceTests` drive a world with server packets. They compare hashes of its state with `Ecs/MirrorParity.txt` and `Replay/ReplayReference.txt`.

When a change of behaviour is intended, write the files again. That run fails on purpose; the next one without the variable must pass:

```
CUO_PARITY_REGEN=1 dotnet test <repo>/tests/ClassicUO.UnitTests -c Release --filter "MirrorParityTests|ReplayReferenceTests"
```

A regeneration accepts whatever the code gives. The commit with the new files must name the intended change.

To find a difference:

1. Run `MirrorParityTests` on the code before the change with `CUO_PARITY_DUMP=<folder>/before`.
2. Run it on the code after the change with `CUO_PARITY_DUMP=<folder>/after`.

Each run writes what every step changed. A run that finds a different dump beside its own fails. It names the first packet after which the states differ, and shows the records and components of both sides.
