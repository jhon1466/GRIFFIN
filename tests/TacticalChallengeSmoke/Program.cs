using System.Text.Json;
using System.Reflection;
using Griffin.ProtocolSmoke;
using Google.Protobuf;
using Griffin.Common.Table;
using Griffin.Common.Proto;
using Griffin.GameServer.Services;
using Microsoft.Extensions.Logging.Abstractions;
using W = Griffin.GameServer.Services.SimCombatWeekService;

// Run against a local Resources directory. No account or running server is required.
if (args.Length != 1 || !File.Exists(Path.Combine(args[0], "Tables", "WeeklyQuestData.bytes")))
{
    Console.Error.WriteLine("Usage: dotnet run --project tests/TacticalChallengeSmoke -- <Resources>");
    return 2;
}
TableService.ResourceDir = Path.GetFullPath(args[0]);
var tables = new TableService(NullLogger<TableService>.Instance);
var stages = tables.GetTable<StageData>().ToDictionary(t => t.Id);
var db = new State();
IRewardService rewards = DispatchProxy.Create<IRewardService, Fake>();
var week = new W(tables, db, null!, null!, rewards);
var medals = new LobbyChallengeService(db, tables, rewards, DispatchProxy.Create<IAvgDuoService, Fake>());
int n = 0;
void Check(bool ok, string msg) { if (!ok) throw new Exception("FAIL " + msg); n++; }
var current = typeof(W).GetMethod("CurrentWeek", BindingFlags.NonPublic | BindingFlags.Static)!;
long w = (long)current.Invoke(null, null)!;
StageProgress Sample(uint st, int turns, uint monster = 68643, bool enemy = false)
{
    var p = new StageProgress { StageInfo = new LBHCHENNOPD { StcStageId = st, KGMEBGGOOAM = 1, HJNNMPEMCEN = (uint)turns } };
    if (turns > 0) p.StageInfo.MCKCAFOPEBN.Add(new FALFCGMHINH { KGMEBGGOOAM = 1, MCKCAFOPEBN = turns });
    if (enemy) p.StageInfo.MCKCAFOPEBN.Add(new FALFCGMHINH { KGMEBGGOOAM = 2, MCKCAFOPEBN = 1 });
    p.Objects[10] = new CLANDMKKHEB { Id = 10, StcId = monster, Type = (CLANDMKKHEB.Types.BAMBLNAOINM)3, KGMEBGGOOAM = 2, FINGOFJFMMN = 44183 };
    p.Objects[11] = new CLANDMKKHEB { Id = 11, StcId = 1080, Type = (CLANDMKKHEB.Types.BAMBLNAOINM)2, KGMEBGGOOAM = 1, FINGOFJFMMN = 5000, LNGNOFLIBMJ = 5000 };
    return p;
}
W.PhaseFacts Facts(StageProgress p) => W.PhaseFacts.FromProgress(StageProgress.Parser.ParseFrom(p.ToByteArray()));
W.BossState Boss(params (uint key, W.PhaseFacts facts)[] rows) =>
    new W.BossState { Started = true, Done = rows.Select(x => x.key).ToList(), Attempt = rows.ToDictionary(x => x.key.ToString(), x => x.facts) };
bool Met(uint boss, W.BossState b, uint target, params uint[] done) => week.ExplainBoss(boss, b, done).Single(x => x.Id == target).Met;
// Synthetic legacy data lacks the new facts. Login must show partial credit without awarding new goals.
W.BossState Legacy(params uint[] keys) => new()
{
    Started = true,
    Cleared = true,
    Clears = 1,
    Done = keys.ToList(),
    Attempt = keys.ToDictionary(k => k.ToString(), _ => new W.PhaseFacts { Guns = 2 })
};
var old = new W.WeekState
{
    Version = 3,
    Week = w,
    QuestsDone = [20141, 20144, 20161, 20162, 20163, 20165],
    Bosses = { ["14"] = Legacy(241, 242, 243), ["16"] = Legacy(261, 262) }
};
var before = JsonSerializer.Serialize(old);
Check(!Met(16, old.Bosses["16"], 20164), "no historical turn guesses");
Check(!Met(14, old.Bosses["14"], 20142), "no historical wreck guesses");
var recent = JsonSerializer.Deserialize<W.WeekState>(before)!;
var old16 = recent.Bosses["16"];
var b14 = recent.Bosses["14"];
foreach (var f in old16.Attempt.Values) f.PlayerTurns = 1;
Check(Met(16, old16, 20164), "one player turn in both phases using stored evidence with turns provided");
Check(!Met(14, b14, 20142), "unmodified first blue phase");
b14.Attempt["241"].WreckHits = 0;
Check(Met(14, b14, 20142), "blue phase 1 zero");
Check(!Met(14, b14, 20145), "not all blue phases");
Check(JsonSerializer.Serialize(old) == before, "read-only snapshot");
db.Set(42, "simweek.state", old);
var count = week.QuestCounters(42);
Check(count.JGOJBNHMJJH[20146] == 2 && count.JGOJBNHMJJH[20166] == 4, "2/5,4/5 at login");
Check(db.Get<W.WeekState>(42, "simweek.state")!.QuestsDone.SequenceEqual(old.QuestsDone), "login no backfill");
var entry = typeof(W).GetMethod("EntryOf", BindingFlags.NonPublic | BindingFlags.Instance)!;
var start = (DLNCFFHEHIJ)entry.Invoke(week, [14u, old.Bosses["14"], old])!;
Check(start.OFNIFIAHBGG.Count == 6 && start.OFNIFIAHBGG.Single(q => q.OIFIKKAAKJB == 20146).PFPJLAFOCKC == 2, "start partial");
// Use the existing chunked protocol fixtures directly.
var reports = new (uint Stage, int Turns, string Data)[]
{
    (72923, 1, WeeklyReports.Stage72923),
    (72931, 1, WeeklyReports.Stage72931),
    (72922, 1, WeeklyReports.Stage72922),
    (72941, 2, WeeklyReports.Stage72941)
};
int refCount = 0;
foreach (var (id, turns, data) in reports)
{
    var p = CS_StageResult.Types.DGCMCOFLOJF.Parser.ParseFrom(Convert.FromBase64String(data)).StageProgress;
    var f = Facts(p);
    Check(f.PlayerTurns == turns, "fixture player turns " + id);
    if (id == 72923)
    {
        Check(f.NodulesDefeated == 2, "summons 6972401 and 6972301 killed");
        var good = Boss((231, new W.PhaseFacts { NodulesDefeated = 2 }), (232, new W.PhaseFacts { NodulesDefeated = 3 }), (233, f));
        Check(Met(13, good, 23005), "at least two nodules in each phase");
        Check(!Met(13, good, 23004), "two dead bosses are not simultaneous kills");
        good.Attempt["232"].NodulesDefeated = 1;
        Check(!Met(13, good, 23005), "one missing nodule");
    }
    if (id == 72922) Check(f.NodulesDefeated == 1, "single summoned root");
    if (id == 72931)
    {
        Check(f.WreckHits == 0, "blue fixture first turn");
        p.NonRepeatAchievements.Clear();
        Check(Met(14, Boss((241, Facts(p))), 20142), "fresh first turn without damage tag");
    }
    refCount++;
}
Check(refCount == 4, "four fixtures");

// Regression cases for the old medal-based predicates.
var noProof = Sample(72951, 0); noProof.NonRepeatAchievements.Add(new uint[] { 1030, 1031, 1032, 3015 });
Check(!Met(16, Boss((261, Facts(noProof))), 246031), "debuff tags never imply turns");
var act = Sample(72951, 1);
act.GunActions.Add(new PNHDEBCJIKP { MCKCAFOPEBN = new FALFCGMHINH { KGMEBGGOOAM = 1, MCKCAFOPEBN = 11 } });
Check(Facts(act).PlayerTurns == 11, "latest action stamp");
var strict = Sample(72951, 11); strict.NonRepeatAchievements.Add(1031);
Check(!Met(16, Boss((261, Facts(strict))), 246031), "late with debuff tag");
Check(!Met(16, Boss((262, Facts(Sample(72952, 1)))), 20164, 246031, 246032), "no union across attempts");
Check(!Met(16, Boss((261, Facts(Sample(72952, 1)))), 246031), "wrong stage");
Check(!Met(16, Boss((261, new W.PhaseFacts())), 246041), "missing report not lossless");
var win = Sample(72951, 1); win.Objects[11].LNGNOFLIBMJ = 0;
Check(!Met(16, Boss((261, Facts(win))), 246041), "destroyed doll");
var unknown = Sample(72931, 1, 68643, true); unknown.NonRepeatAchievements.Add(3010);
Check(!Met(14, Boss((241, Facts(unknown))), 20142), "physical kill has no link to wreck count");
Check(!Met(14, Boss((241, Facts(Sample(72931, 0)))), 20142), "no clock means no proof");
var wind = Sample(72931, 1); wind.SimweekSkillTriggerCount[6863401] = 1;
Check(Facts(wind).WreckHits == null, "a cast is not a hit count");
foreach (var test in new[] { (241u, 20142u, 8u), (242u, 20143u, 5u), (243u, 20144u, 0u) })
    foreach (uint hits in new[] { 0u, test.Item3, test.Item3 + 1 })
        Check(Met(14, Boss((test.Item1, new W.PhaseFacts { WreckHits = hits })), test.Item2) == (hits <= test.Item3), "wreck boundary");
var zero = Boss((241, Facts(Sample(72931, 1))), (242, Facts(Sample(72932, 1, 68644))), (243, Facts(Sample(72933, 1, 68645))));
Check(Met(14, zero, 20145), "all zero");
zero.Attempt["241"].WreckHits = 1;
Check(!Met(14, zero, 20145) && Met(14, zero, 20142), "phase limit and all zero distinct");

// Check every weekly rule and both sides of each inclusive turn limit.
var allQuest = tables.GetTable<WeeklyQuestData>();
var bosses = week.Bosses();
var scope = new List<W.ObjectiveLine>();
foreach (uint id in bosses)
{
    var lines = week.ExplainBoss(id, new W.BossState(), Array.Empty<uint>());
    Check(!lines.Any(l => l.Met), "empty report boss " + id);
    scope.AddRange(lines);
    foreach (var line in lines) Check(week.DescribeRule(id, line.Id).Path.Length > 0, "rule");
}
Check(bosses.Count == 15, "15 bosses");
Check(scope.Select(q => q.Id).Distinct().Count() == 220, "220 coverage");
var turnsRows = scope.Where(l => l.Class == 329).ToArray();
foreach (var row in turnsRows)
{
    uint max = TableFields.U(allQuest.Single(q => TableFields.U(q, 1) == row.Id), 9);
    foreach (var value in new uint?[] { null, 0, 1, max, max + 1, 15 })
        Check(Met(row.Boss, Boss((row.Key, new W.PhaseFacts { PlayerTurns = value })), row.Id) == (value is > 0 && value <= max), "limit " + row.Id);
}
Console.WriteLine($"Week: {bosses.Count} bosses, {scope.Count} rules, {turnsRows.Length} timed rules, {refCount} real reports, checks {n}");

// Check the stage allowlist, existing objectives and inferred objectives.
var star = typeof(W).Assembly.GetType("Griffin.GameServer.Services.TacticalReport")!.GetMethod("Stars")!;
HashSet<uint> Stars(StageData stage, StageProgress? p) => (HashSet<uint>)star.Invoke(null, [tables, stage, p])!;
var stage = stages[28787];
var rep = Sample(stage.Id, 1);
Check(Stars(stage, rep).IsSupersetOf(new uint[] { 10101, 10207, 10702 }) && !Stars(stage, rep).Contains(11003), "drill stars");
Check(!Stars(stage, Sample(stage.Id, 8)).Contains(10207), "late stars");
Check(Stars(stage, Sample(stage.Id, 7)).Contains(10207), "exact stars");
Check(Stars(stage, null).Count == 0 && Stars(stage, Sample(72931, 1)).Count == 0, "empty and unrelated");
rep.Challenges.Add(new uint[] { 11003, 11003, 999999 }); Check(Stars(stage, rep).Count == 4, "preserve explicit only valid ids");
int covered = 0, inferred = 0;
foreach (var st in stages.Values.Where(s => s.ChallengeList.Count > 0))
{
    var progress = Sample(st.Id, 1);
    var got = Stars(st, progress);
    Check(got.All(st.ChallengeList.Contains), "allowed only");
    inferred += got.Count;
    progress.Challenges.Add(st.ChallengeList);
    Check(Stars(st, progress).SetEquals(st.ChallengeList), "all explicit retained");
    covered++;
}
Console.WriteLine($"Stars: {covered} stages, {inferred} inferable objectives on a one-round test, checks {n}");

// Settle both phases and exercise claims on the same in-memory account.
var msgs = new List<IMessage>();
var weeklyState = new W.WeekState { Week = w, Version = 3, Bosses = { ["16"] = new W.BossState { Started = true } } };
db.Set(43, "simweek.state", weeklyState);
var p1 = Sample(72951, 1, 6552);
p1.SimweekSkillTriggerCount[6552401] = 0; p1.SimweekSkillTriggerCount[6552402] = 0;
week.EndBossBattle(43, 16, true, Facts(p1), msgs);
Check(!week.QuestCounters(43).Rewards.ContainsKey(20164), "no premature grant");
var p2 = Sample(72952, 1, 6553);
week.EndBossBattle(43, 16, true, Facts(p2), msgs);
Check(week.QuestCounters(43).JGOJBNHMJJH[20166] == 5 && week.QuestCounters(43).Rewards.ContainsKey(20164), "full weekly settle");
var grantWeek = week.ClaimQuests(43, [20164, 20164], msgs);
Check(grantWeek.Count == 1 && week.ClaimQuests(43, [20164], msgs).Count == 0, "weekly paid once");
Check(week.QuestCounters(43).Rewards[20164], "claimed sync");
Check(week.QuestCounters(42).JGOJBNHMJJH[20166] == 4, "accounts separate");
var sampled = Sample(72931, 1); sampled.NonRepeatAchievements.Add(new uint[] { 3010, 3010, 3011, 1030, 99999999 });
medals.BattleWon(49, stages[72931], sampled, 0, false, msgs);
var counters = medals.Counters(49);
Check(counters.Rewards.ContainsKey(33010) && !counters.Rewards.ContainsKey(33011) && counters.Rewards.ContainsKey(31030), "client events with stage constraint");
Check(!medals.Counters(50).Rewards.ContainsKey(33010), "independent");
Check(medals.Claim(49, [33010], msgs).Count == 1 && medals.Claim(49, [33010], msgs).Count == 0, "permanent paid once");
Check(medals.Counters(49).Rewards[33010], "permanent after claim");
for (int i = 0; i < 2; i++) medals.BattleWon(45, stage, rep, 0, false, msgs);
Check(medals.Counters(45).JGOJBNHMJJH[1281] == 4, "unique drill objectives");
for (uint i = 1; i <= 3; i++) medals.BattleWon(45, stages[72931], Sample(72931, 12), i, false, msgs);
Check(medals.Counters(45).Rewards.ContainsKey(1301), "three different bosses");

// Resolve every event-backed medal, including the stage-specific ones.
var mapped = tables.GetTable<AchievementChallengeDetailData>().Where(d => d.Reward == 3502).ToDictionary(d => d.Id);
var lookup = tables.GetTable<AchievementChallengeClientData>().ToDictionary(c => c.Id);
int eligible = 0, bound = 0;
var grouped = new Dictionary<uint, StageProgress>();
var goals = new HashSet<uint>();
foreach (var a in tables.GetTable<AchievementChallengeData>())
{
    if (!mapped.TryGetValue(TableFields.U(a, 2), out var d)) continue;
    var c = lookup[(uint)d.ConditionArg0];
    uint actual = 28787;
    for (int col = 5; col <= 13; col += 2)
    {
        if (TableFields.U(c, col) != 28) continue;
        var ids = TableFields.S(c, col + 1).Split(',').Select(uint.Parse).ToArray();
        actual = ids.First(stages.ContainsKey);
        bound++;
    }
    if (!grouped.ContainsKey(actual)) grouped[actual] = Sample(actual, 1);
    grouped[actual].NonRepeatAchievements.Add(c.Id);
    goals.Add(a.Id);
    eligible++;
}
foreach (var (stageId, r) in grouped) medals.BattleWon(55, stages[stageId], r, 0, false, msgs);
var recorded = medals.Counters(55);
foreach (uint id in goals) Check(recorded.Rewards.ContainsKey(id), "medal " + id);
Check(eligible == 229, "3502 full mapping");
Console.WriteLine($"Permanent combat challenge events {eligible} including {bound} stage-restricted");

// Check weekly score bands, multi-stage wins and independent permanent counters.
var rating = typeof(W).GetMethod("RatingOf", BindingFlags.NonPublic | BindingFlags.Instance)!;
int bands = 0;
foreach (var band in tables.GetTable<WeeklyScoreRankData>())
{
    uint level = TableFields.U(band, 3), tier = TableFields.U(band, 6);
    var limits = TableFields.List(band, 5).ToArray();
    foreach (uint value in limits)
        Check((int)rating.Invoke(week, [level, value])! == tier, "rating boundary " + level + "/" + tier + "/" + value);
    Check(allQuest.Any(q => TableFields.U(q, 8) == 315 && TableFields.U(q, 11) == level && TableFields.U(q, 12) == tier), "rating has quest");
    bands++;
}
Check(bands == 55, "all rating bands");
Console.WriteLine($"Regular weekly rating bands {bands}, both endpoints");
var trial = new W.WeekState { Week = w, Version = 3, Bosses = { ["14"] = new W.BossState { Started = true } } };
db.Set(60, "simweek.state", trial);
week.EndBossBattle(60, 14, false, Facts(Sample(72931, 1)), msgs);
Check(!week.QuestCounters(60).Rewards.ContainsKey(20142), "loss cannot award");
foreach (uint i in new uint[] { 0, 1, 2 })
{
    var phase = Sample(72931 + i, 1, 68643 + i);
    week.EndBossBattle(60, 14, true, Facts(phase), msgs);
    Check(week.QuestCounters(60).Rewards.ContainsKey(20142 + i), "blue phase win");
    Check(week.QuestCounters(60).Rewards.ContainsKey(20145) == (i == 2), "all-zero at three only");
}
Check(week.QuestCounters(60).JGOJBNHMJJH[20146] == 5 && week.QuestCounters(60).Rewards.ContainsKey(20146), "blue 5/5");
var wkCount = week.QuestCounters(60);
Check(wkCount.JGOJBNHMJJH.Count == 265, "active weekly 45 + 220");
Check(medals.Counters(45).Rewards.ContainsKey(32004) && medals.Counters(45).Rewards.ContainsKey(11100), "eight and twelve turn victories");
medals.BattleWon(70, stages[72931], Sample(72932, 12), 0, false, msgs);
Check(!medals.Counters(70).Rewards.ContainsKey(32004), "reject unrelated report");
var pair = stages.Values.Where(st => st.RecommandedPlayerlevel >= 60).Take(30).ToList();
foreach (var item in pair)
{
    var two = Sample(item.Id, 1);
    two.Objects[12] = two.Objects[11].Clone();
    two.Objects[12].Id = 12; two.Objects[12].StcId = 1044;
    medals.BattleWon(71, item, two, 0, false, msgs);
    medals.BattleWon(71, item, two, 0, false, msgs);
}
Check(medals.Counters(71).Rewards.ContainsKey(12000) && !medals.Counters(71).Rewards.ContainsKey(12001), "two-doll stages deduplicated");
foreach (uint id in new uint[] { 20151, 20251, 20351, 20451, 20551, 20651, 20951, 43003, 43008, 43013 })
    medals.BattleWon(72, stages[id], Sample(id, 5), 0, false, msgs);
Check(medals.Counters(72).Rewards.Keys.Count(i => i is >= 1451 and <= 1457 or >= 1471 and <= 1473) == 10, "all ten stage milestones");
Console.WriteLine($"Claims, repeat, medal isolation, state refresh PASS {n}");
return 0;

class State : IAccountStateService
{
    Dictionary<(uint, string), string> items = new();
    public T? Get<T>(uint u, string k) => items.TryGetValue((u, k), out var v) ? JsonSerializer.Deserialize<T>(v) : default;
    public void Set<T>(uint u, string k, T v) => items[(u, k)] = JsonSerializer.Serialize(v);
    public bool Delete(uint u, string k) => items.Remove((u, k));
}
public class Fake : DispatchProxy
{
    protected override object? Invoke(MethodInfo? m, object?[]? args) => m!.Name switch
    {
        "CompletedInteractions" => new HashSet<uint>(),
        "Grant" => new GrantResult(true),
        _ => throw new Exception(m.Name)
    };
}
