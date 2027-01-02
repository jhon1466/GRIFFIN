using System.Text.RegularExpressions;

namespace Griffin.GameServer.Services.Darkov;

public sealed record DarkovQuestNode(
    uint Id,
    string Name,
    uint QuestType,
    int Chapter,
    string ChapterTitle,
    int DisplayOrder,
    int TopoDepth,
    uint MinWorldLevel,
    int StepCount,
    uint[] Prerequisites,
    uint[] Dependents,
    uint[] Ancestors,
    uint[] Descendants,
    uint[] QuestItems,
    uint[] QuestIobjs,
    uint UnlocksHero,
    bool HasLobbyAutoConditions);

public sealed record DarkovQuestCatalog(
    IReadOnlyList<DarkovQuestNode> OrderedNodes,
    IReadOnlyDictionary<uint, DarkovQuestNode> ById,
    IReadOnlySet<uint> Loop2StoryQuestIds,
    IReadOnlySet<uint> ManagedUniverse);

public sealed record DarkovQuestViewItem(
    uint Id,
    string Name,
    uint QuestType,
    int Chapter,
    string ChapterTitle,
    int DisplayOrder,
    uint MinWorldLevel,
    uint[] Prerequisites,
    uint[] Dependents,
    uint UnlocksHero,
    bool HasLobbyAutoConditions,
    string Status,
    int DoneSteps,
    int TotalSteps);

public sealed record DarkovQuestChapterSummary(
    int Chapter,
    string Title,
    int Total,
    int Claimed,
    int Active);

public sealed record DarkovQuestSnapshot(
    int TotalCount,
    int ClaimedCount,
    int ActiveCount,
    uint[] CurrentActiveIds,
    int PreservedWeeklyCount,
    uint WorldLevel,
    uint[] Heroes,
    IReadOnlyList<DarkovQuestChapterSummary> Chapters,
    IReadOnlyList<DarkovQuestViewItem> Quests);

public sealed record DarkovQuestRef(
    uint Id,
    string Name,
    int Chapter,
    uint QuestType);

public sealed record DarkovQuestCleanedItem(
    string Container,
    int Slot,
    uint ItemId,
    uint Count);

public sealed record DarkovQuestResetGate(
    uint Stage,
    uint IobjCfg,
    uint PreviousState);

public sealed record DarkovQuestJumpOptions(
    uint TargetQuestId,
    string Mode = "active",
    bool DryRun = false,
    bool CleanQuestItems = true,
    bool ResetQuestGates = true,
    bool SyncWorldLevel = true,
    bool RemoveUnreachedHeroes = false);

public sealed record DarkovQuestJumpResult(
    bool DryRun,
    uint TargetQuestId,
    string TargetName,
    string Mode,
    IReadOnlyList<DarkovQuestRef> WillClaim,
    IReadOnlyList<DarkovQuestRef> WillReset,
    IReadOnlyList<DarkovQuestRef> WillActivate,
    IReadOnlyList<DarkovQuestCleanedItem> CleanedQuestItems,
    IReadOnlyList<DarkovQuestResetGate> ResetGates,
    uint WorldLevelBefore,
    uint WorldLevelAfter,
    IReadOnlyList<uint> HeroesAdded,
    IReadOnlyList<uint> HeroesRemoved,
    IReadOnlyList<uint> AutoCompletedSteps,
    int PreservedWeeklyCount,
    IReadOnlyList<uint> Loop2ResetIds);

/// <summary>
/// Table-driven DAG analyzer and jump/rollback engine for the Darkov Loop-1 story, side, and Exclusive Weapon quest chains
/// (<c>EsQuestMainData</c> where <c>f5 in (1, 2, 3)</c>). Weekly (<c>f5 == 4</c>), training (<c>f5 == 5</c>), and challenge
/// (<c>f5 == 6</c>) quests are never modified.
/// </summary>
public static partial class DarkovQuestChain
{
    public const int ExclusiveWeaponChapter = 7;

    private static readonly (uint QuestId, uint HeroId)[] HeroUnlocks =
    [
        (1108u, 1017u), // 1-2 寻人启事 -> 闪电 (Groza)
        (1211u, 1056u), // 2-11 拯救大兵 -> 莱娅 (Leva)
        (1307u, 1015u), // 3-14 终点站 -> 维普蕾 (Vepley)
        (1404u, 1034u), // 4-6 一个人的堡垒 -> 玛绮朵 (Macchiato)
    ];

    private static readonly Dictionary<int, string> ChapterTitles = new()
    {
        [1] = "第 1 章",
        [2] = "第 2 章",
        [3] = "第 3 章",
        [4] = "第 4 章",
        [5] = "第 5 章",
        [6] = "第 6 章",
        [ExclusiveWeaponChapter] = "专武 · 银铁血狐",
    };

    [GeneratedRegex(@"^(\d+)-(\d+)")]
    private static partial Regex ChapterPrefixRegex();

    public static string ChapterTitleOf(int chapter) =>
        ChapterTitles.TryGetValue(chapter, out string? title) ? title : $"章节 {chapter}";

    public static DarkovQuestCatalog BuildCatalog(IReadOnlyDictionary<long, string>? cnLang = null)
    {
        var allRows = RawTables.Rows("EsQuestMainData");
        var storyRows = new Dictionary<uint, PbMsg>();
        var loop2Ids = new HashSet<uint>();

        foreach (PbMsg row in allRows)
        {
            uint id = (uint)row.U(1);
            if (id == 0) continue;
            ulong qtype = row.U(5);
            if (qtype is not (1 or 2 or 3)) continue;
            if (row.U(22) == 0)
                storyRows[id] = row;
            else
                loop2Ids.Add(id);
        }

        // Order Exclusive Weapon tasks (1001..1008) by EsExclusiveWeaponTaskData.f1
        var ewOrder = new Dictionary<uint, int>();
        foreach (PbMsg ewRow in RawTables.Rows("EsExclusiveWeaponTaskData"))
        {
            uint qid = (uint)ewRow.U(11);
            int taskId = (int)ewRow.U(1);
            if (qid != 0 && taskId != 0 && !ewOrder.ContainsKey(qid))
                ewOrder[qid] = taskId;
        }

        // Direct prerequisite & dependent adjacency lists restricted to Loop-1 story DAG
        var prereqs = new Dictionary<uint, List<uint>>();
        var dependents = new Dictionary<uint, List<uint>>();
        foreach (uint id in storyRows.Keys)
        {
            prereqs[id] = [];
            dependents[id] = [];
        }
        foreach ((uint id, PbMsg row) in storyRows)
        {
            foreach (ulong rawPre in row.Nums(6))
            {
                uint pid = (uint)rawPre;
                if (pid != id && storyRows.ContainsKey(pid) && !prereqs[id].Contains(pid))
                {
                    prereqs[id].Add(pid);
                    dependents[pid].Add(id);
                }
            }
        }

        // Compute transitive closures and topological depth (guard visited against any hypothetical cycle)
        var topoDepthMemo = new Dictionary<uint, int>();
        int GetDepth(uint id, HashSet<uint> stack)
        {
            if (topoDepthMemo.TryGetValue(id, out int cached))
                return cached;
            if (!stack.Add(id))
                return 0;
            int maxParent = -1;
            foreach (uint p in prereqs[id])
                maxParent = Math.Max(maxParent, GetDepth(p, stack));
            stack.Remove(id);
            int depth = maxParent + 1;
            topoDepthMemo[id] = depth;
            return depth;
        }

        uint[] CollectClosure(uint start, Dictionary<uint, List<uint>> adj)
        {
            var visited = new HashSet<uint>();
            var stack = new Stack<uint>(adj[start]);
            while (stack.Count > 0)
            {
                uint cur = stack.Pop();
                if (!visited.Add(cur)) continue;
                foreach (uint next in adj[cur])
                    if (!visited.Contains(next))
                        stack.Push(next);
            }
            return visited.ToArray();
        }

        // Build raw nodes with parsed display chapter & order
        var rawNodes = new List<DarkovQuestNode>(storyRows.Count);
        foreach ((uint id, PbMsg row) in storyRows)
        {
            string name = ResolveQuestName(row, id, cnLang);
            uint qtype = (uint)row.U(5);
            uint minWl = (uint)row.U(16);

            var (chapter, subOrder) = ComputeChapterAndOrder(id, name, qtype, ewOrder);
            int topoDepth = GetDepth(id, []);

            // Scan quest steps for quest items (302255xxx), interactable objects (ctype=3), and lobby-auto conditions (19/102/104)
            var order = DarkovQuestRules.NewQuest(row).Order;
            var questItems = new HashSet<uint>();
            var questIobjs = new HashSet<uint>();
            bool hasLobbyAuto = false;
            foreach (uint step in order)
            {
                PbMsg? cond = DarkovQuests.ConditionFor(step);
                if (cond is null) continue;
                uint ctype = (uint)cond.U(2);
                if (ctype is 2 or 5)
                {
                    foreach (ulong itemRaw in cond.Nums(3))
                    {
                        uint cfg = (uint)itemRaw;
                        if (cfg / 1000u == 302255u)
                            questItems.Add(cfg);
                    }
                }
                else if (ctype == 3)
                {
                    uint iobjCfg = (uint)cond.U(3);
                    if (iobjCfg != 0)
                        questIobjs.Add(iobjCfg);
                }
                else if (ctype is 19 or 102 or 104)
                {
                    hasLobbyAuto = true;
                }
            }

            uint unlocksHero = 0;
            foreach ((uint qid, uint hid) in HeroUnlocks)
            {
                if (qid == id) { unlocksHero = hid; break; }
            }
            if (unlocksHero == 0 && id == 1221u)
                unlocksHero = 1056u;

            int displayOrder = chapter * 10000 + subOrder;
            rawNodes.Add(new DarkovQuestNode(
                Id: id,
                Name: name,
                QuestType: qtype,
                Chapter: chapter,
                ChapterTitle: ChapterTitleOf(chapter),
                DisplayOrder: displayOrder,
                TopoDepth: topoDepth,
                MinWorldLevel: minWl,
                StepCount: order.Count,
                Prerequisites: prereqs[id].OrderBy(x => x).ToArray(),
                Dependents: dependents[id].OrderBy(x => x).ToArray(),
                Ancestors: CollectClosure(id, prereqs),
                Descendants: CollectClosure(id, dependents),
                QuestItems: questItems.OrderBy(x => x).ToArray(),
                QuestIobjs: questIobjs.OrderBy(x => x).ToArray(),
                UnlocksHero: unlocksHero,
                HasLobbyAutoConditions: hasLobbyAuto));
        }

        // Order strictly by chapter & parsed display order (never naive QID), tie-break by topo depth then id
        var ordered = rawNodes
            .OrderBy(n => n.Chapter)
            .ThenBy(n => n.DisplayOrder)
            .ThenBy(n => n.TopoDepth)
            .ThenBy(n => n.Id)
            .ToList();

        // Sort Ancestors and Descendants in topological then display order for clean UI & deterministic mutation
        var posById = ordered.Select((n, idx) => (n.Id, idx)).ToDictionary(p => p.Id, p => p.idx);
        ordered = ordered.Select(n => n with
        {
            Ancestors = n.Ancestors.OrderBy(a => rawNodes.First(x => x.Id == a).TopoDepth).ThenBy(a => posById[a]).ToArray(),
            Descendants = n.Descendants.OrderBy(d => posById[d]).ToArray(),
        }).ToList();

        var byId = ordered.ToDictionary(n => n.Id);
        var universe = new HashSet<uint>(byId.Keys);
        universe.UnionWith(loop2Ids);
        return new DarkovQuestCatalog(ordered, byId, loop2Ids, universe);
    }

    private static string ResolveQuestName(PbMsg row, uint id, IReadOnlyDictionary<long, string>? cnLang)
    {
        if (cnLang is not null && row.Msg(2) is { } nameRef)
        {
            long key = (long)nameRef.U(1);
            if (key != 0 && cnLang.TryGetValue(key, out string? text) && !string.IsNullOrWhiteSpace(text))
                return text.Trim();
        }
        return $"Q{id}";
    }

    private static (int Chapter, int SubOrder) ComputeChapterAndOrder(
        uint id, string name, uint qtype, IReadOnlyDictionary<uint, int> ewOrder)
    {
        // Q1221 (先锋测试) is a mandatory prerequisite of Q1217 (2-17 深入敌后): place it inside Chapter 2 between 2-16 and 2-17.
        if (id == 1221u)
            return (2, 165);

        Match m = ChapterPrefixRegex().Match(name);
        if (m.Success && int.TryParse(m.Groups[1].Value, out int ch) && int.TryParse(m.Groups[2].Value, out int sub))
            return (ch, sub * 10);

        if (qtype == 3)
        {
            int ord = ewOrder.TryGetValue(id, out int taskId) ? taskId * 10 : (int)(id % 1000) * 10;
            return (ExclusiveWeaponChapter, ord);
        }

        int fallbackCh = (int)(id / 100u % 10u);
        if (fallbackCh < 1) fallbackCh = 1;
        return (fallbackCh, (int)(id % 100u) * 10 + 500);
    }

    public static DarkovQuestSnapshot Inspect(DarkovProfile profile, IReadOnlyDictionary<long, string>? cnLang = null)
    {
        var catalog = BuildCatalog(cnLang);
        int claimedCount = 0;
        int activeCount = 0;
        var activeIds = new List<uint>();
        var items = new List<DarkovQuestViewItem>(catalog.OrderedNodes.Count);
        var chapterTotals = new Dictionary<int, (int Total, int Claimed, int Active)>();

        foreach (DarkovQuestNode node in catalog.OrderedNodes)
        {
            string status;
            int doneSteps = 0;
            if (profile.Quests.TryGetValue(node.Id, out DQuest? q))
            {
                if (q.Claimed)
                {
                    status = "claimed";
                    doneSteps = node.StepCount;
                    claimedCount++;
                }
                else
                {
                    status = "active";
                    doneSteps = q.Order.Count(tid => DarkovQuests.IsStepDone(tid, q.Steps.GetValueOrDefault(tid)));
                    activeCount++;
                    activeIds.Add(node.Id);
                }
            }
            else
            {
                bool ready = node.Prerequisites.All(pid => profile.Quests.TryGetValue(pid, out DQuest? pq) && pq.Claimed);
                status = ready ? "available" : "locked";
            }

            var ct = chapterTotals.GetValueOrDefault(node.Chapter);
            chapterTotals[node.Chapter] = (
                ct.Total + 1,
                ct.Claimed + (status == "claimed" ? 1 : 0),
                ct.Active + (status == "active" ? 1 : 0));

            items.Add(new DarkovQuestViewItem(
                Id: node.Id,
                Name: node.Name,
                QuestType: node.QuestType,
                Chapter: node.Chapter,
                ChapterTitle: node.ChapterTitle,
                DisplayOrder: node.DisplayOrder,
                MinWorldLevel: node.MinWorldLevel,
                Prerequisites: node.Prerequisites,
                Dependents: node.Dependents,
                UnlocksHero: node.UnlocksHero,
                HasLobbyAutoConditions: node.HasLobbyAutoConditions,
                Status: status,
                DoneSteps: doneSteps,
                TotalSteps: node.StepCount));
        }

        int preservedWeekly = profile.Quests.Keys.Count(DarkovQuestRules.Weekly);
        var chapters = chapterTotals.OrderBy(kv => kv.Key)
            .Select(kv => new DarkovQuestChapterSummary(kv.Key, ChapterTitleOf(kv.Key), kv.Value.Total, kv.Value.Claimed, kv.Value.Active))
            .ToList();

        return new DarkovQuestSnapshot(
            TotalCount: catalog.OrderedNodes.Count,
            ClaimedCount: claimedCount,
            ActiveCount: activeCount,
            CurrentActiveIds: activeIds.ToArray(),
            PreservedWeeklyCount: preservedWeekly,
            WorldLevel: Math.Max(1u, profile.WorldLevel),
            Heroes: profile.Heroes.Select(h => h.HeroId).OrderBy(x => x).ToArray(),
            Chapters: chapters,
            Quests: items);
    }

    public static bool TryValidateOptions(
        DarkovQuestJumpOptions options,
        DarkovQuestCatalog catalog,
        out string normalizedMode,
        out string? error)
    {
        normalizedMode = (options.Mode ?? "active").Trim().ToLowerInvariant();
        if (normalizedMode is not ("active" or "before" or "completed" or "reset_all"))
        {
            error = "Invalid mode. Allowed: active, before, completed, reset_all.";
            return false;
        }
        if (normalizedMode == "reset_all")
        {
            error = null;
            return true;
        }
        if (options.TargetQuestId == 0 || !catalog.ById.ContainsKey(options.TargetQuestId))
        {
            error = $"Target quest {options.TargetQuestId} does not exist in Loop-1 story/side/EW quest DAG.";
            return false;
        }
        error = null;
        return true;
    }

    public static DarkovQuestJumpResult PlanAndApply(
        DarkovProfile liveProfile,
        DarkovQuestJumpOptions options,
        IReadOnlyDictionary<long, string>? cnLang,
        out List<PbW> changedSlots)
    {
        var catalog = BuildCatalog(cnLang);
        if (!TryValidateOptions(options, catalog, out string mode, out string? error))
            throw new ArgumentException(error);

        changedSlots = [];
        DarkovProfile profile = options.DryRun ? DarkovProfiles.Clone(liveProfile) : liveProfile;
        var qTable = RawTables.ById("EsQuestMainData");
        var displayPos = catalog.OrderedNodes.Select((n, idx) => (n.Id, idx)).ToDictionary(p => p.Id, p => p.idx);

        DarkovQuestRef ToRef(uint qid)
        {
            if (catalog.ById.TryGetValue(qid, out DarkovQuestNode? n))
                return new DarkovQuestRef(n.Id, n.Name, n.Chapter, n.QuestType);
            return new DarkovQuestRef(qid, $"二周目 #{qid}", 0, 1);
        }

        // 1. Compute exact keepClaimed set from strict DAG transitive closure
        var keepClaimed = new HashSet<uint>();
        DarkovQuestNode? targetNode = null;
        if (mode != "reset_all")
        {
            targetNode = catalog.ById[options.TargetQuestId];
            foreach (uint anc in targetNode.Ancestors)
                keepClaimed.Add(anc);
            if (mode == "completed")
                keepClaimed.Add(targetNode.Id);
        }

        // Snapshot existing state inside managed universe (f5 in {1, 2, 3})
        var previouslyClaimed = new HashSet<uint>();
        var previouslyPresent = new HashSet<uint>();
        foreach ((uint qid, DQuest dq) in profile.Quests)
        {
            if (!catalog.ManagedUniverse.Contains(qid)) continue;
            previouslyPresent.Add(qid);
            if (dq.Claimed) previouslyClaimed.Add(qid);
        }

        var willReset = new List<DarkovQuestRef>();
        var loop2ResetIds = new List<uint>();

        // 2. Remove every managed quest NOT in keepClaimed (zero leftover completed/active downstream or parallel quests)
        foreach (uint qid in previouslyPresent.OrderBy(id => displayPos.GetValueOrDefault(id, int.MaxValue)).ThenBy(id => id))
        {
            if (keepClaimed.Contains(qid)) continue;
            profile.Quests.Remove(qid);
            willReset.Add(ToRef(qid));
            if (catalog.Loop2StoryQuestIds.Contains(qid))
                loop2ResetIds.Add(qid);
        }

        // 3. Ensure every quest in keepClaimed is cleanly Claimed with all steps at goal
        var willClaim = new List<DarkovQuestRef>();
        foreach (uint qid in keepClaimed.OrderBy(id => catalog.ById[id].TopoDepth).ThenBy(id => displayPos[id]))
        {
            if (!previouslyClaimed.Contains(qid))
                willClaim.Add(ToRef(qid));
            if (!qTable.TryGetValue(qid, out PbMsg? row)) continue;
            var dq = DarkovQuestRules.NewQuest(row);
            foreach (uint step in dq.Order)
                dq.Steps[step] = DarkovQuests.GoalOf(step);
            dq.Claimed = true;
            profile.Quests[qid] = dq;
            if (!previouslyClaimed.Contains(qid))
                SyncExclusiveWeaponMetadata(qid, profile);
        }

        // 4. Activate target fresh at step 0 if mode == "active"
        var willActivate = new List<DarkovQuestRef>();
        if (mode == "active" && targetNode is not null && qTable.TryGetValue(targetNode.Id, out PbMsg? targetRow))
        {
            profile.Quests[targetNode.Id] = DarkovQuestRules.NewQuest(targetRow);
            willActivate.Add(ToRef(targetNode.Id));
        }

        // 5. Clean stale 302255xxx quest items for reset quests (and freshly restarted target when active)
        var cleanedItems = new List<DarkovQuestCleanedItem>();
        if (options.CleanQuestItems)
        {
            var protectedItems = new HashSet<uint>();
            foreach (uint qid in keepClaimed)
                foreach (uint itemCfg in catalog.ById[qid].QuestItems)
                    protectedItems.Add(itemCfg);

            var itemsToClean = new HashSet<uint>();
            foreach (DarkovQuestNode node in catalog.OrderedNodes)
            {
                if (keepClaimed.Contains(node.Id)) continue;
                foreach (uint itemCfg in node.QuestItems)
                    if (!protectedItems.Contains(itemCfg))
                        itemsToClean.Add(itemCfg);
            }

            if (itemsToClean.Count > 0)
            {
                (string Name, uint Type, List<DItem?> List)[] grids =
                [
                    ("bag", 0u, profile.Bag),
                    ("safebox", 1u, profile.SafeBox),
                    ("stash", 3u, profile.Stash),
                ];
                foreach ((string gridName, uint ctype, List<DItem?> list) in grids)
                {
                    for (int i = 0; i < list.Count; i++)
                    {
                        if (list[i] is not { } item || !itemsToClean.Contains(item.Cfg)) continue;
                        cleanedItems.Add(new DarkovQuestCleanedItem(gridName, i, item.Cfg, item.Count));
                        list[i] = null;
                        if (!options.DryRun)
                            changedSlots.Add(DarkovHub.Slot(ctype, i, null));
                    }
                }
            }
        }

        // 6. Reset persistent quest gates/iobjs belonging to reset quests (explicitly including 10015012 before 1-2)
        var resetGates = new List<DarkovQuestResetGate>();
        if (options.ResetQuestGates)
        {
            var protectedIobjs = new HashSet<uint>();
            foreach (uint qid in keepClaimed)
                foreach (uint cfg in catalog.ById[qid].QuestIobjs)
                    protectedIobjs.Add(cfg);

            var iobjsToReset = new HashSet<uint>();
            foreach (DarkovQuestNode node in catalog.OrderedNodes)
            {
                if (keepClaimed.Contains(node.Id)) continue;
                foreach (uint cfg in node.QuestIobjs)
                    if (!protectedIobjs.Contains(cfg))
                        iobjsToReset.Add(cfg);
            }
            if (!keepClaimed.Contains(1108u))
                iobjsToReset.Add(10015012u);

            if (iobjsToReset.Count > 0)
            {
                foreach ((uint stageId, DExplore explore) in profile.Stages.OrderBy(kv => kv.Key))
                {
                    foreach (uint cfg in explore.PersistentIobjStates.Keys.Where(k => iobjsToReset.Contains(k)).OrderBy(k => k).ToList())
                    {
                        resetGates.Add(new DarkovQuestResetGate(stageId, cfg, explore.PersistentIobjStates[cfg]));
                        explore.PersistentIobjStates.Remove(cfg);
                    }
                }
            }
        }

        // 7. World level minimum sync (never auto-lowers WorldLevel)
        uint wlBefore = Math.Max(1u, profile.WorldLevel);
        uint wlAfter = wlBefore;
        if (options.SyncWorldLevel)
        {
            uint requiredWl = 1u;
            foreach (uint qid in keepClaimed)
                requiredWl = Math.Max(requiredWl, catalog.ById[qid].MinWorldLevel);
            if (mode == "active" && targetNode is not null)
                requiredWl = Math.Max(requiredWl, targetNode.MinWorldLevel);
            if (wlBefore < requiredWl)
            {
                profile.WorldLevel = Math.Clamp(requiredWl, 1u, 6u);
                wlAfter = profile.WorldLevel;
            }
        }

        // 8. Optional rollback of story-recruited heroes when explicitly requested
        var heroesBefore = profile.Heroes.Select(h => h.HeroId).ToHashSet();
        var heroesRemoved = new List<uint>();
        if (options.RemoveUnreachedHeroes)
        {
            foreach ((uint qid, uint hid) in HeroUnlocks)
            {
                if (hid == 1009u || keepClaimed.Contains(qid)) continue;
                int removed = profile.Heroes.RemoveAll(h => h.HeroId == hid);
                if (removed > 0)
                    heroesRemoved.Add(hid);
            }
            if (!profile.Heroes.Any(h => h.HeroId == 1009u))
                profile.EnsureHero(1009u);
            var owned = profile.Heroes.Select(h => h.HeroId).ToHashSet();
            for (int fi = 0; fi < profile.Formation.Length; fi++)
                if (profile.Formation[fi] != 0 && !owned.Contains(profile.Formation[fi]))
                    profile.Formation[fi] = 0;
            if (profile.Formation.All(id => id == 0))
                profile.Formation[0] = 1009u;
            if (!owned.Contains(profile.Hero))
                profile.Hero = profile.Formation.FirstOrDefault(id => id != 0, 1009u);
        }

        // 9. Backfill story-unlocked heroes for newly claimed quests & sync lobby-evaluated target steps
        var heroesAdded = DarkovQuests.EnsureQuestRecruitedHeroes(profile);
        var autoCompletedSteps = new List<uint>();
        if (mode == "active" && targetNode is not null && profile.Quests.TryGetValue(targetNode.Id, out DQuest? activeQ))
        {
            var beforeSteps = activeQ.Steps.ToDictionary(kv => kv.Key, kv => kv.Value);
            DarkovQuests.SyncLobbyProgress(profile);
            foreach (uint step in activeQ.Order)
                if (activeQ.Steps.GetValueOrDefault(step) > beforeSteps.GetValueOrDefault(step))
                    autoCompletedSteps.Add(step);
        }

        profile.Normalize();
        foreach (uint hid in profile.Heroes.Select(h => h.HeroId))
            if (!heroesBefore.Contains(hid) && !heroesAdded.Contains(hid))
                heroesAdded.Add(hid);

        int preservedWeekly = profile.Quests.Keys.Count(DarkovQuestRules.Weekly);
        string targetName = targetNode?.Name ?? (mode == "reset_all" ? "全部重置为初始状态" : $"Q{options.TargetQuestId}");

        return new DarkovQuestJumpResult(
            DryRun: options.DryRun,
            TargetQuestId: options.TargetQuestId,
            TargetName: targetName,
            Mode: mode,
            WillClaim: willClaim,
            WillReset: willReset,
            WillActivate: willActivate,
            CleanedQuestItems: cleanedItems,
            ResetGates: resetGates,
            WorldLevelBefore: wlBefore,
            WorldLevelAfter: wlAfter,
            HeroesAdded: heroesAdded,
            HeroesRemoved: heroesRemoved,
            AutoCompletedSteps: autoCompletedSteps,
            PreservedWeeklyCount: preservedWeekly,
            Loop2ResetIds: loop2ResetIds);
    }

    private static void SyncExclusiveWeaponMetadata(uint questId, DarkovProfile profile)
    {
        var ewTbl = RawTables.ById("EsExclusiveWeaponData");
        foreach (PbMsg taskRow in RawTables.Rows("EsExclusiveWeaponTaskData"))
        {
            if (taskRow.U(11) != questId) continue;
            foreach (PbMsg entry in taskRow.Msgs(7))
            {
                uint k = (uint)entry.U(1), v = (uint)entry.U(2);
                if (k == 0 || v == 0) continue;
                if (ewTbl.TryGetValue(k, out PbMsg? ewRow))
                {
                    if (!profile.UnlockedExclusiveWeapons.Contains(k))
                        profile.UnlockedExclusiveWeapons.Add(k);
                    uint ownerHero = (uint)ewRow.U(2);
                    if (ownerHero != 0)
                        profile.EnsureHero(ownerHero);
                }
                else if (ewTbl.ContainsKey(v))
                {
                    if (!profile.UnlockedExclusiveSkills.Contains(k))
                        profile.UnlockedExclusiveSkills.Add(k);
                }
            }
        }
    }
}
