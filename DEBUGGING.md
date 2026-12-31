# GRIFFIN Debugging, Protocol & Architecture Guide

This document summarizes the core architectural invariants, wire-protocol contracts, and diagnostic workflows for contributors and AI coding agents working on GRIFFIN.

---

## 1. Repository Map

| Project | Responsibility |
|---|---|
| `Griffin` | ASP.NET Core + TCP host entrypoint (`Program.cs`), Serilog config (`appsettings.json`), GM Admin HTTP API (`Griffin.Admin`). |
| `Griffin.Common` | TCP framing (`PacketFramer`), `Connection`, `BasePacket`, `PacketDispatcher`, `IRawPacketHandler`, `PacketUtils`, `ProtocolDebug`. |
| `Griffin.Common.Proto` | Generated protobuf C# messages (`protos/*.proto`, `MsgId` enum). Newer modes (Darkov, GuildWar V2 districts, BattlePass Common) often outpace checked-in `.proto` files and use raw wire encoding. |
| `Griffin.Common.Table` | Client `.bytes` table loader (`ITableService` / `TableService`) and live hot-reload generation counter (`TableService.Generation`). |
| `Griffin.Database` | EF Core + PostgreSQL entities & repositories (`AccountEntity`, `AccountStates`, `ServerStates`). |
| `Griffin.GameServer` | Typed `PacketHandler`s, `IRawPacketHandler`s, gameplay services (`Darkov`, `RougeService`, `Rouge2Service`, `GuildWarExploreService`, `BattleUnitBuilder`, etc.). |
| `Griffin.SDKServer` | HTTP SDK endpoints (login, server list, announcement/banner, version endpoints). |
| `Griffin.Command` | In-game GM chat & console commands (`/help`, `/lang`, `/level`, `/give`, `/timewarp`, etc.). |

---

## 2. Seven Non-Negotiable Engineering Invariants

1. **Never guess protobuf field numbers or wire formats.**
   Verify every field number, `oneof` case, and container enum before editing, in this priority order:
   1. Official server packet captures (`.pcap` / `.pcapng`)
   2. Client `NetworkProtocol.dll` metadata (even when class/field names are obfuscated, **`oneof` case enums and container/op enums retain readable official names**)
   3. Client `.bytes` static tables (`RawTables.Rows` / `RawTables.ById` / `ITableService`)

2. **Per-account concurrency: always lock with `AccountLock.For(uid)`.**
   Never create ad-hoc static lock dictionaries or global gates. Any read-modify-write against `IAccountStateService` (`Get<T>` -> mutate -> `Set<T>`) or EF Core account state must run inside `lock (AccountLock.For(uid))`.

3. **Static table hot-reload: track `TableService.Generation`.**
   `TableService` reloads `.bytes` tables live without restarting the process. Every module-level secondary cache built from `ITableService` or `RawTables` must compare against `TableService.Generation` and rebuild automatically when it increments.

4. **Multi-packet response framing & sequence safety.**
   - When one client request produces multiple raw/typed replies (e.g., `SC_DropCollect` + `SC_DarkovItemUpdate` + `SC_Darkov*Reply`), emit them together in **one** `connection.SendRawPacketsWith(rawPackets, typedMessages)` call. Separate sequenced frames with duplicate `seq` cause the client to drop follow-up updates.
   - Unsolicited background pushes (e.g., `DeferredConditions`) must use `connection.SendBackgroundPush(...)` (`sequenceId = 0`, does not increment `SentMessageCount`) so in-flight main requests are never hijacked.
   - Single TCP frames have a 16-bit (`65,535` B) payload ceiling; large payloads (`SC_Items`, `SC_GunWeaponMods`, etc.) must be chunked below ~48 KB per frame.

5. **Darkov room ordering: every `SC_DarkovRoomUpdate (26015)` MUST precede `SC_DarkovOp (26013)` ack.**
   The client treats `SC_DarkovOp` as closing the frame and discards predicted UI changes if the ack arrives before the state update.

6. **Never silently drop an actionable client request.**
   If validation or balance checks fail on a state-changing request, call `connection.Refuse(msgId, HNINDAOJCKP.<Error>)` (or return the mode's explicit error code). Returning without a reply leaves the client stuck on a loading spinner.

7. **Proto3 zero-omission & item UID integrity.**
   - Proto3 omits all-default submessages (for example, an empty `Bag[0]` slot has `type=0, slot=0, item=null` and serializes as 0 bytes). Always tolerate an absent `from` or `to` side in exchange steps.
   - When splitting stacks in `CS_DarkovItemExchange (10373)`, the client sends `Uid = 0` on the newly split stack. Always allocate `profile.NewUid()` for every real container (`type != 2`). Only `PlayerHotbar (type == 2)` uses `Uid = 0` item references.

---

## 3. Diagnostic Logging & Zero-Overhead Debugging Switches

Default logging prints a single compact line per packet so login/sync bursts stay well below the client's ~1 s WeakNet spinner threshold:

- **`logs/griffin-YYYYMMDD.log`** — main `Information+` log.
- **`logs/errors-YYYYMMDD.log`** — dedicated `Warning+` log. **Check this file first** when investigating any bug; unhandled ops, missing `oneof` branches, refused requests, slow handlers, and exceptions all land here automatically.
- **Targeted packet hex tracing (recommended over full hex):**
  ```powershell
  $env:GRIFFIN_DEBUG_MSGIDS = "10373,10377,26012,26015"
  ```
  Dumps full raw hex and decoded protobuf text **only** for the listed raw MsgIds at `Information` level, with zero impact on all other traffic.
- **Module-scoped state tracing:**
  ```powershell
  $env:GRIFFIN_DEBUG_MODULES = "Darkov"   # comma-separated: Darkov,Rouge2,GuildWar or *
  ```
  Logs structured state transitions (e.g., Darkov exchange steps, non-movement room ops, hub reply summaries).
- **Full raw packet hex dump (heavy, use briefly):**
  ```powershell
  $env:GRIFFIN_LOG_HEX = "1"
  ```

---

## 4. The 5-Step Root-Cause Debugging Loop

1. **Check `logs/errors-YYYYMMDD.log` first** for unhandled `CS_DarkovOp` fields, missing `Rouge2` `oneof`/effect cases, unknown `GuildWarExplore` ops, `DarkovHub` refusals, or exceptions.
2. **Isolate the exact `rawMsgId`** from `logs/griffin-YYYYMMDD.log` (`Received sequenced packet raw msg id <ID>, ... payload length <Len>`).
3. **Enable targeted tracing** (`GRIFFIN_DEBUG_MSGIDS` + `GRIFFIN_DEBUG_MODULES`) and reproduce once to capture the exact wire hex.
4. **Verify wire schema before coding** against official captures, client `NetworkProtocol.dll` enums, and `.bytes` static tables (`uint32 headerLen`, then repeated field `1` rows at offset `4 + headerLen`).
5. **Apply a minimal invariant-preserving fix**, verify `dotnet build Griffin/Griffin.csproj -c Release --no-restore` passes with **0 errors**, and confirm clean live logs + persisted `AccountStates` JSON.

---

## 5. Symptom -> Root Cause Triage Table

| In-Game Symptom | Most Likely Root Cause | Where to Look |
|---|---|---|
| Clicking a button in Darkov raid does nothing (`CS_DarkovOp 26012` gets only a 7 B `SC_DarkovOp 26013` ack) | Missing `case <field>:` in `DarkovRoom.Apply()` | `logs/errors-*.log` (`unhandled op field`), `DarkovRoom.cs` |
| Dragging an item in Darkov lobby makes it vanish from source and not appear in destination | `DarkovHub.BagStore.Exchange` mutated state without calling `changed.Add(Slot(...))` for the target container (e.g., `type == 8` BulletBag), or `to.f6` was omitted | `DarkovHub.BagStore.cs`, `SC_DarkovItemUpdate (10377)` |
| Moving an item to/from `Bag[0]` fails silently | Proto3 omitted the all-zero `NDONJHOKFGP` submessage (`type=0, slot=0, item=null`); parser required both `f1` and `f2` to be non-null | `DarkovHub.BagStore.cs` (`Exchange`) |
| Split stack cannot be used/dropped later in raid | Client sends `Uid = 0` on newly split stack; server stored `Uid = 0` instead of calling `profile.NewUid()` | `DarkovHub.BagStore.cs`, `DarkovModel.cs` (`Normalize`) |
| Lobby action succeeds in DB, but UI stays stale until relogin | Missing follow-up update push, or pushes sent in separate sequenced frames instead of one `SendRawPacketsWith(...)` call | `DarkovRawHandler.cs`, `Connection.cs` |
| UI spins forever after clicking a button | Handler returned early on failure without calling `connection.Refuse(...)`, or `SC_DarkovOp` ack arrived before `SC_DarkovRoomUpdate` | `PacketDispatcher.cs`, `ConnectionErrors.cs`, `DarkovRoom.cs` |
| `OverflowException` or disconnect on login / mod batch | Single `MainMessage` exceeded the 16-bit (`65,535` B) length header | Chunk batches to <= ~48 KB (`ItemHandler.cs`, `GunWeaponHandler.cs`) |
| Data randomly rolls back under fast clicks or GM edits | Missing `AccountLock.For(uid)` around `Get`/`Set`, or EF entity dirtied after raw SQL `ON CONFLICT` update | `AccountStateService.cs`, `AccountStateRepository.cs` |
| Wrong stats/events after live table update | Secondary static cache did not invalidate on `TableService.Generation` change | `RawTables.cs`, `DarkovTables.cs`, `GuildWarTables.cs`, `BattleUnitBuilder.cs` |

---

## 6. Packet Dispatch Pipeline (`PacketDispatcher.cs`)

Each incoming `BasePacket` executes inside a single DI scope in strict order:

1. **`IRawPacketHandler`s first** (`DarkovRawHandler`, `GuildWarDistrictRawHandler`, `DarkovSeasonRawHandler`, etc.). Returning `true` short-circuits typed dispatch and flushes `connection.SendKept()`.
2. **Typed `PacketHandler` lookup** (`[PacketHandler(MsgId.*)]`), wrapped in `AccountScope` + `RequestScope` (`AutoRewardWindow`). Handlers over 50 ms log a `Slow handler` entry.
3. **Auto-reply fallback (`TryAutoReply`)**: only read-only queries (`!IsActionRequest`) may receive a fabricated empty `SC_*` counterpart; state-changing actions return `UserSystemLocked (-10018)` or explicit `Refuse(...)`.

---

## 7. Darkov (危区探遗) Wire Protocol Reference

### 7.1 Dual-Channel Lifecycle
- **Main (Lobby) connection** (`connection.Account != null`): handles `26000/26001` (`GetDarkovInfo`), `10373..10388` (inventory/quests/cap sync), `26016..26113` (store/craft/repair/talents/settings/tech/weekly), and `26002/26003` (`March` — creates `DarkovRoom`).
- **Room connection** (`connection.Account == null`): client opens a second TCP socket without `CS_Login` for `26006` (`Start`), `26008` (`Loaded`), `26010` (`HeartBeat`), `26012` (`Op`), `26004` (`Exit`), `26114` (`RoomEnd`), bound via `DarkovRooms.ByConnection` and cleaned up on `Connection.Disconnected`.
- **Settlement (`Commit`)**: runs under `AccountLock.For(room.Uid)`, persists `darkov.profile`, and pushes `SC_DarkovFinished (26014)` + refreshed `26001` lobby snapshot onto the **main** connection.

### 7.2 Container Enum (`CMFPCCNCMDF`) — `10373`, `10375`, `10377`, `10388`, `Op 5`

| Value | Official Name | Server Backing Store | Notes |
|---:|---|---|---|
| `0` | `PlayerBag` | `profile.Bag` | Capacity = `EffectiveBagSlots()`; locked indices in `profile.BagLockedSlots`. |
| `1` | `PlayerLockBag` | `profile.SafeBox` | Capacity = `SafeBoxSlots` (base 1 + `33800003` BattlePass keys); preserved on death. |
| `2` | `PlayerHotbar` | `profile.QuickSlots[0..5]` | Stores `uint cfg` shortcuts only (`Uid == 0`); lobby `10373` may omit `to.f6`. |
| `3` | `PlayerStorage` | `profile.Stash` | Capacity = `EffectiveStashSlots()`; locked indices in `profile.StashLockedSlots`. |
| `4` | `InteractBag` | `DUnit.Container` | In-match loot box / corpse / drop container (`ownerId = unit.Id`). |
| `5` | `EquipBag` | `profile.Equip[0..3]` | Backpack changes alter `EffectiveBagSlots()` -> push `10388` (lobby) or `Comp(2).f1` (in-match). |
| `6` | `ModBag` | `DHero.Attachments[0..3]` | Per-hero weapon mods (`ownerId = heroId`); durability uses `DItem` field `10` (`IsModDur = true`). |
| `7` | `ExclusiveWeaponBag` | — | Handled via `26050 GunSetWeapon`. |
| `8` | `BulletBag` | `DHero.Magazine` | Per-hero magazine (`ownerId = heroId`); **must** emit `Slot(8, slot, after, heroId)` in `SC_DarkovItemUpdate (10377)`. |
| `9` | `WeaponBag` | `DHero` weapon durability | Used by `26026 Repair`. |
| `10` | `SeasonRepository` | — | Season transfer repository. |
| `11` | `PlayerAttachmentStorage` | `profile.AttachmentStorage` | 200-slot co-computing unit (`319xxxx` 协算单元) warehouse (`26001.f2.f3`); weapon mods (`306xxxxxx`) belong in Bag (`0`) / Stash (`3`). |

### 7.3 In-Match `CS_DarkovOp (26012)` Oneof Enum (`DFNIMJHPOCE`)

| Field | Name | Handling |
|---:|---|---|
| `2` | `SetLeader` | `SwitchHero` -> `Comp(13)` |
| `3` | `UseItem` | Also arrives via `f10.1.3.13` (`Event` -> `UseItem`) |
| `4` | `Interact` | `StateRequest` -> `Comp(9)` / `Comp(22)` / `Comp(50)` |
| `5` | `ExchangeItem` | `TakeItem` -> `Comp(3)` / `Comp(4)` / `Comp(15)` / `Comp(2).f3` |
| `6` | `DropItem` | `DropItem` -> `Comp(9)` + `Comp(3)`/`Comp(4)` |
| `7` | `ReceiveQuest` | `StartTrainingQuest` |
| `9` | `UpdateQuest` | `TriggerQuestTarget` |
| `10` | `TpsSyncFrame` | Movement, stamina, shots, hits, skill casts, buffs |
| `11` | `SetBagLock` | `SetBagLockInRoom` (`{1: slots[], 2: bool locked}`) -> `Comp(3).f1` |
| `12` | `SortBag` | `SortBagInRoom` (empty msg `{}`) -> **`Comp(2).f1` (`PlayerUpdate.Bag`)** |
| `13` | `FillBullet` | `Reload` -> `Comp(3)` + `Comp(16)` + `Comp(12)` |
| `14` | `FinishPoiEvent` | `FinishPoiChallenge` -> `Comp(43)` + `Comp(25)` + `Comp(34)` |
| `15` | `MultiExchangeItem` | Batch of `ExchangeItem` steps |
| `16` | `ChangeFillBullet` | `SelectAmmo` |
| `22` | `FinishStage` | Scripted tutorial exit |
| `23` | `Aim` | Client visual state only (no-op) |
| `24` / `25` | `StartTimeFreeze` / `StopTimeFreeze` | Pause timer -> `Comp(51)` |

### 7.4 Official Bag Sort Order & Safe Stack-Split Invariant
Verified across all official `SC_DarkovSortBag (10376)` captures:
- Primary key: `ItemData.f9` (Rarity/Rank) **DESC**
- Tie-breakers: `ItemData.f6` (ItemType) **DESC** -> `Cfg` **DESC** -> `Count` **DESC** -> `DurCur` **DESC** -> `Uid` **ASC**.
- Locked slots (`BagLockedSlots` / `StashLockedSlots`) stay pinned at their exact indices.
- Splitting over-limit stacks only consumes available unlocked free slots (`extraSlots`), guaranteeing no item is ever silently truncated when sorting a full bag.

---

## 8. Other High-Complexity Modes — Key Notes

- **Rouge2 (`Rouge2Service.cs`)**: `CS_RougeGameOption` switches on `EANNMDMFKHDCase`; `ApplyBuff` expands `Rouge2BuffData` into `Rouge2EffectData` rows (`ApplyEffect`). Any unknown option or effect type logs a `Warning` to `logs/errors-*.log` with IDs and hex.
- **GuildWar V2 (`GuildWarExploreService.cs`, `GuildWarTables.cs`, `GuildWarDistrictRawHandler.cs`)**: Uses `GuildWarTables` (invalidated via `TableService.Generation`) and `AccountLock.For(uid)`. Undocumented op tag `14` (special-tile interact) is decoded from raw bytes in `Op()`'s `default:` branch; any other unknown op logs a `Warning` with field numbers and hex.
- **AccountState Persistence (`AccountStateService.cs`, `AccountStateRepository.cs`)**: Always write to Postgres **before** updating the 15 s static cache, cache `MissingSentinel` for absent keys, and reset EF tracked entity state to `Unchanged` after raw SQL `ON CONFLICT DO UPDATE`.
