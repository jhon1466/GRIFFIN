# Darkov quest chain & Groza recruitment checks

Run from the repository root with a matching local game server resource directory.

```sh
dotnet run --project tests/DarkovQuestChainSmoke -c Release -- "<Resources>"
```

The argument is the directory containing the `Tables` folder. This test uses synthetic in-memory Darkov profiles and real local tables (`EsQuestMainData`, `EsQuestTargetData`, `LangPackageTableCnData`). No client, database, or network access is needed.

The 34 assertions cover:
- Loop-1 story, side, and Exclusive Weapon DAG integrity (114 quests, zero cycles, chapter/topological ordering, Loop-2 tracking).
- Rollbacks (`2-20 → 2-10`, `4-10 → 2-17` through `1221`, `2-20 → 1-2`) across `active`, `before`, and `completed` modes, verifying weekly quests (`f5 == 4`), normal stash gear, quest items (`302255xxx`), persistent gates (`10015012` vs unrelated `10015009`), and opt-in story doll removal.
- Forward jumps (`1-1 → 3-1`, `→ 5-1`) with automatic prerequisite completion, hero unlocks, and WorldLevel raising.
- `DryRun` immutability and parity with real apply.
- `reset_all` clearing story/side/EW quests while preserving weekly quests.
- Groza (`1017`) regressions: `Normalize()` backfill when `Q1108` is claimed, `AttachScene()` resetting stale gate `10015012`, and `Loaded()` auto-completing `110802` when carrying `302255002`.
