using System.Text.Json;
using Griffin.Common.Table;
using Griffin.GameServer.Services.Darkov;

if (args.Length != 1 || !File.Exists(Path.Combine(args[0], "Tables", "EsQuestMainData.bytes")))
{
    Console.Error.WriteLine("Usage: dotnet run --project tests/DarkovQuestChainSmoke -c Release -- <Resources>");
    return 2;
}

int passed = 0, failed = 0;

void Check(string name, bool cond, string? detail = null)
{
    if (cond)
    {
        Console.WriteLine($"[PASS] {name}");
        passed++;
    }
    else
    {
        Console.WriteLine($"[FAIL] {name}{(detail is null ? "" : " :: " + detail)}");
        failed++;
    }
}

TableService.ResourceDir = Path.GetFullPath(args[0]);

// Load Chinese lang table directly via RawTables (same framing!)
var cnLang = new Dictionary<long, string>();
foreach (PbMsg r in RawTables.Rows("LangPackageTableCnData"))
{
    long id = (long)r.U(1);
    string s = r.Str(2);
    if (id != 0 && !cnLang.ContainsKey(id)) cnLang[id] = s;
}

Console.WriteLine($"Loaded cnLang={cnLang.Count}, EsQuestMainData={RawTables.Rows("EsQuestMainData").Count}");

// === T1: DAG integrity & display ordering ===
var catalog = DarkovQuestChain.BuildCatalog(cnLang);
Check("T1.1 Loop-1 story/side/EW count == 114", catalog.OrderedNodes.Count == 114, $"got {catalog.OrderedNodes.Count}");
Check("T1.2 Zero cycles (no node is its own ancestor)", catalog.OrderedNodes.All(n => !n.Ancestors.Contains(n.Id)));
Check("T1.3 Q1217 requires Q1221 (先锋测试)", catalog.ById[1217].Prerequisites.Contains(1221u) && catalog.ById[1217].Ancestors.Contains(1215u) && catalog.ById[1217].Ancestors.Contains(1216u));

int Idx(uint qid) => catalog.OrderedNodes.Select((n, i) => (n.Id, i)).First(x => x.Id == qid).i;
Check("T1.4 Display order 2-16 < 1221 < 2-17", Idx(1216) < Idx(1221) && Idx(1221) < Idx(1217));
Check("T1.5 Q1322 (4-5) placed in Chapter 4", catalog.ById[1322].Chapter == 4, $"ch={catalog.ById[1322].Chapter}, name={catalog.ById[1322].Name}");
Check("T1.6 Display order 5-1 (1502) < 5-2 (1501)", Idx(1502) < Idx(1501));
Check("T1.7 Display order 6-1 (1602) < 6-2 (1605) < 6-3 (1601)", Idx(1602) < Idx(1605) && Idx(1605) < Idx(1601));
Check("T1.8 Loop-2 quests tracked for cleanup", catalog.Loop2StoryQuestIds.Contains(21107u) && catalog.Loop2StoryQuestIds.Contains(21211u));

// Helper to seed a profile with a quest completed
static DarkovProfile SeedUpTo(uint qid, IReadOnlyDictionary<long, string> lang)
{
    var p = new DarkovProfile();
    p.Normalize();
    DarkovQuestChain.PlanAndApply(p, new DarkovQuestJumpOptions(qid, "completed"), lang, out _);
    return p;
}

// Find any weekly quest (f5 == 4)
uint weeklyId = (uint)RawTables.Rows("EsQuestMainData").First(r => r.U(5) == 4 && r.U(1) != 0).U(1);

// === T2: Rollback 2-20 -> 2-10 (active / before / completed) ===
{
    var p = SeedUpTo(1302, cnLang); // has 1-x, 2-1..2-20, 1221, 3-1, 3-2
    // Also add parallel EW 1222 and Loop-2 21107 and a weekly quest + quest item + normal stash gear
    p.Quests[1222] = new DQuest { Claimed = true };
    p.Quests[21107] = new DQuest { Claimed = true };
    p.Quests[weeklyId] = new DQuest { Order = [1], Steps = { [1] = 0 }, Claimed = false };
    p.Bag[0] = new DItem { Uid = p.NewUid(), Cfg = 302255010, Count = 1 }; // 2-10 quest item
    p.Stash[0] = new DItem { Uid = p.NewUid(), Cfg = 3052026, Count = 1, DurCur = 100, DurMax = 100 }; // normal vest

    // T6 DryRun immutability check before real apply
    string beforeJson = JsonSerializer.Serialize(p);
    var dry = DarkovQuestChain.PlanAndApply(p, new DarkovQuestJumpOptions(1210, "active", DryRun: true), cnLang, out _);
    string afterDryJson = JsonSerializer.Serialize(p);
    Check("T6.1 DryRun leaves profile byte-for-byte unchanged", beforeJson == afterDryJson);

    var act = DarkovQuestChain.PlanAndApply(p, new DarkovQuestJumpOptions(1210, "active"), cnLang, out var slots);
    Check("T6.2 DryRun WillClaim matches real apply", dry.WillClaim.Select(x => x.Id).SequenceEqual(act.WillClaim.Select(x => x.Id)));
    Check("T6.3 DryRun WillReset matches real apply", dry.WillReset.Select(x => x.Id).SequenceEqual(act.WillReset.Select(x => x.Id)));

    var claimedStory = p.Quests.Where(kv => kv.Value.Claimed && catalog.ById.ContainsKey(kv.Key)).Select(kv => kv.Key).ToHashSet();
    Check("T2.1 Rollback 2-20->2-10 keeps exact 17 ancestors claimed", claimedStory.Count == 17 && claimedStory.SetEquals(catalog.ById[1210].Ancestors), $"got {claimedStory.Count}");
    Check("T2.2 Q1210 active at step 0", p.Quests.TryGetValue(1210, out var q1210) && !q1210.Claimed && q1210.Steps.Values.All(v => v == 0));
    uint[] mustBeGone = [1211, 1212, 1213, 1214, 1215, 1216, 1217, 1218, 1219, 1220, 1221, 1222, 1301, 1302, 21107];
    Check("T2.3 ALL of 2-11..2-20, 1221, 1222, 3-1, 3-2, 21107 removed", mustBeGone.All(id => !p.Quests.ContainsKey(id)),
        "left=" + string.Join(",", mustBeGone.Where(p.Quests.ContainsKey)));
    Check("T2.4 Weekly quest (f5==4) preserved", p.Quests.ContainsKey(weeklyId));
    Check("T2.5 Normal stash gear preserved", p.Stash[0]?.Cfg == 3052026);
    Check("T2.6 Quest item 302255010 cleaned from Bag", p.Bag[0] is null && slots.Count == 1 && act.CleanedQuestItems.Any(i => i.ItemId == 302255010));
    Check("T2.7 Loop-2 reset recorded", act.Loop2ResetIds.Contains(21107u));

    // mode = before
    DarkovQuestChain.PlanAndApply(p, new DarkovQuestJumpOptions(1210, "before"), cnLang, out _);
    var snapBefore = DarkovQuestChain.Inspect(p, cnLang);
    Check("T2.8 mode=before makes Q1210 absent & available", !p.Quests.ContainsKey(1210) && snapBefore.Quests.First(q => q.Id == 1210).Status == "available");

    // mode = completed
    DarkovQuestChain.PlanAndApply(p, new DarkovQuestJumpOptions(1210, "completed"), cnLang, out _);
    var snapDone = DarkovQuestChain.Inspect(p, cnLang);
    Check("T2.9 mode=completed claims Q1210 and makes 2-11 available", p.Quests[1210].Claimed && snapDone.Quests.First(q => q.Id == 1211).Status == "available" && !p.Quests.ContainsKey(1212));
}

// === T3: Diamond / EW prerequisite rollback (4-10 -> 2-17) ===
{
    var p = SeedUpTo(1405, cnLang); // 4-10
    p.Quests[1222] = new DQuest { Claimed = true };
    DarkovQuestChain.PlanAndApply(p, new DarkovQuestJumpOptions(1217, "active"), cnLang, out _);
    Check("T3.1 Q1221, Q1215, Q1216 claimed as ancestors of 2-17", p.Quests[1221].Claimed && p.Quests[1215].Claimed && p.Quests[1216].Claimed);
    Check("T3.2 Q1217 active, 2-18..2-20, 1222, 3-1, 4-10 reset",
        !p.Quests[1217].Claimed && new uint[] { 1218, 1219, 1220, 1222, 1301, 1405 }.All(id => !p.Quests.ContainsKey(id)));
}

// === T4: Rollback 2-20 -> 1-2 gate & hero options ===
{
    var p = SeedUpTo(1220, cnLang);
    p.Stages[1001] = new DExplore { PersistentIobjStates = { [10015012] = 308, [10015009] = 209 } };
    p.SafeBox[0] = new DItem { Uid = p.NewUid(), Cfg = 302255002, Count = 1 };
    p.Formation = [1017, 1056, 0];
    p.Hero = 1017;

    var resKeep = DarkovQuestChain.PlanAndApply(p, new DarkovQuestJumpOptions(1108, "active", RemoveUnreachedHeroes: false), cnLang, out _);
    Check("T4.1 Gate 10015012 reset, unrelated bridge 10015009 preserved",
        !p.Stages[1001].PersistentIobjStates.ContainsKey(10015012) && p.Stages[1001].PersistentIobjStates[10015009] == 209);
    Check("T4.2 Quest item 302255002 cleaned from SafeBox", p.SafeBox[0] is null && resKeep.CleanedQuestItems.Any(c => c.ItemId == 302255002 && c.Container == "safebox"));
    Check("T4.3 Default keeps heroes 1017 & 1056", p.Heroes.Any(h => h.HeroId == 1017) && p.Heroes.Any(h => h.HeroId == 1056));

    // Now test removeUnreachedHeroes = true
    p.Stages[1001].PersistentIobjStates[10015012] = 308;
    var resRm = DarkovQuestChain.PlanAndApply(p, new DarkovQuestJumpOptions(1108, "active", RemoveUnreachedHeroes: true), cnLang, out _);
    Check("T4.4 removeUnreachedHeroes=true removes 1017 & 1056, keeps 1009, sanitizes Formation",
        !p.Heroes.Any(h => h.HeroId == 1017) && !p.Heroes.Any(h => h.HeroId == 1056)
        && p.Heroes.Any(h => h.HeroId == 1009) && p.Formation[0] == 1009 && p.Hero == 1009
        && resRm.HeroesRemoved.Contains(1017u) && resRm.HeroesRemoved.Contains(1056u));
}

// === T5: Forward jump (1-1 -> 3-1 and 1-1 -> 5-1) ===
{
    var p = new DarkovProfile { WorldLevel = 1 };
    p.Normalize();
    var r3 = DarkovQuestChain.PlanAndApply(p, new DarkovQuestJumpOptions(1301, "active"), cnLang, out _);
    Check("T5.1 Forward 1-1->3-1 claims 29 ancestors, recruits 1017+1056, raises WL to 3",
        p.Quests.Count(kv => kv.Value.Claimed && catalog.ById.ContainsKey(kv.Key)) == 29
        && p.Heroes.Any(h => h.HeroId == 1017) && p.Heroes.Any(h => h.HeroId == 1056)
        && p.WorldLevel == 3 && r3.WorldLevelBefore == 1 && r3.WorldLevelAfter == 3);

    var r5 = DarkovQuestChain.PlanAndApply(p, new DarkovQuestJumpOptions(1502, "active"), cnLang, out _);
    Check("T5.2 Forward ->5-1 claims 70 ancestors, recruits 1017+1056+1015+1034, WL>=3",
        p.Quests.Count(kv => kv.Value.Claimed && catalog.ById.ContainsKey(kv.Key)) == 70
        && new uint[] { 1017, 1056, 1015, 1034 }.All(hid => p.Heroes.Any(h => h.HeroId == hid))
        && p.WorldLevel >= 3);
}

// === T7: Reset all ===
{
    var p = SeedUpTo(1301, cnLang);
    p.Quests[weeklyId] = new DQuest { Order = [1], Steps = { [1] = 0 }, Claimed = false };
    p.Stages[1001] = new DExplore { PersistentIobjStates = { [10015012] = 308 } };
    DarkovQuestChain.PlanAndApply(p, new DarkovQuestJumpOptions(0, "reset_all"), cnLang, out _);
    Check("T7.1 reset_all clears all story/side/EW quests", !p.Quests.Keys.Any(catalog.ManagedUniverse.Contains));
    Check("T7.2 reset_all preserves weekly quest", p.Quests.ContainsKey(weeklyId));
    Check("T7.3 reset_all resets 10015012 gate", !p.Stages[1001].PersistentIobjStates.ContainsKey(10015012));
}

// === T8: Groza (1017) regression checks ===
{
    var p = new DarkovProfile();
    p.Quests[1108] = new DQuest { Claimed = true };
    p.Normalize();
    Check("T8.1 Normalize() backfills Groza 1017 when Q1108 is claimed", p.Heroes.Any(h => h.HeroId == 1017));

    // Room test: Q1108 active, 110802 pending, stale PersistentIobjStates[10015012]=308 -> self-heals gate away from 308!
    var p2 = new DarkovProfile();
    p2.Normalize();
    p2.Quests[1107] = new DQuest { Claimed = true };
    DarkovQuests.EnsureAccepted(p2, 1108);
    p2.Stages[1001] = new DExplore { PersistentIobjStates = { [10015012] = 308 } };
    var room = new DarkovRoom(12345, 1001, p2, 10010001);
    var gate = room.Units.Values.FirstOrDefault(u => !u.Enemy && u.Cfg == 10015012);
    Check("T8.2 AttachScene resets stale gate 10015012 when 110806 incomplete", gate is not null && gate.State != 308, $"state={gate?.State}");

    // Room test: carrying 302255002 when batch 110802 is active auto-advances 110802 on Loaded()
    var p3 = new DarkovProfile();
    p3.Normalize();
    p3.Quests[1107] = new DQuest { Claimed = true };
    DarkovQuests.EnsureAccepted(p3, 1108);
    p3.Quests[1108].Steps[110801] = 1;
    p3.Quests[1108].Steps[110805] = 1;
    p3.Bag[0] = new DItem { Uid = p3.NewUid(), Cfg = 302255002, Count = 1 };
    var room3 = new DarkovRoom(12346, 1001, p3, 10010001);
    room3.Start();
    room3.Loaded(1000);
    Check("T8.3 Carrying 302255002 auto-completes active step 110802 in Loaded()", room3.Profile.Quests[1108].Steps.GetValueOrDefault(110802u) >= 1);
}

Console.WriteLine($"\nSUMMARY: {passed} PASSED, {failed} FAILED");
return failed == 0 ? 0 : 1;
