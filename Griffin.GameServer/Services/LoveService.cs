using Google.Protobuf;
using Griffin.Common.Proto;
using Griffin.Common.Table;
using Griffin.Database.Entities;

namespace Griffin.GameServer.Services
{
    /// <summary>One affection event of a character (<c>LoveEventData</c>): a demand to give (type 1) or a together-battle stage (type 2).</summary>
    public sealed record LoveEvent(uint Id, uint Suffix, uint Type, IReadOnlyList<(uint Item, uint Count)> Demands, uint Stage);

    /// <summary>
    /// The affection (好感 / 契合度) ladder. In the client the experience bar of a level only fills: when it is full the level does NOT rise by
    /// itself, the panel switches to "event mode" (<c>Love.f3</c> = the event suffix of <c>LoveLevelData</c> column 3, 101..104 = demand, 201..203 =
    /// together-battle) and the level rises when the event is completed (the demand is paid with <c>CS_LoveSendEventGift</c>, the battle is won).
    /// ASSUMPTION A-55: the pending event is derived (level 1..7 with the experience of the level complete), nothing extra is stored; the demand is the
    /// <c>LoveEventData</c> column 6 list; "upgrade directly" completes the pending event for free; level 8 (suffix 9999, the vow) keeps the old flow.
    /// </summary>
    public interface ILoveService : IGameService
    {
        uint Cap { get; }

        long Threshold(uint level);

        /// <summary>Adds experience: it fills the bar of the current level and stops there (the event decides the next level).</summary>
        void AddExperience(GunEntity gun, long experience);

        /// <summary>The event the character waits for (level 1..7 with a full bar), null when none.</summary>
        LoveEvent? Pending(GunEntity gun);

        /// <summary>Raises the level by one (the pending event is done) and pays the reward of the new level.</summary>
        void Advance(uint uid, GunEntity gun, List<IMessage> messages);

        /// <summary>
        /// Pays, once, everything the levels up to the doll's current level give: <c>LoveLevelData</c> column 7, the vow-start extras (level 5) and
        /// the doll's own rewards (<c>LoveSpecData</c>: frame, accessory skin, title, weapon skin, avatar). Every path that raises the level calls it
        /// and login calls it too; what was paid is remembered in the doll, so nothing is paid twice and nothing is skipped (A-280).
        /// The caller saves the doll.
        /// </summary>
        void PayLevelRewards(uint uid, GunEntity gun, uint fromLevel, List<IMessage> messages);
    }

    public sealed class LoveService : ILoveService
    {
        private const uint VowEvent = 9999;
        private readonly ITableService tableService;
        private readonly IRewardService rewardService;
        private readonly ILoveBackfillService loveBackfill;

        /// <summary>The tables of the last service built: <see cref="PendingSuffix"/> serves the gun protos built outside a handler.</summary>
        private static ITableService? tables;

        /// <summary>Keys of <c>GunEntity.GunTalentConsume</c> (reserved range, never sent to the client): bit n = level n / spec n already paid.</summary>
        public const uint LevelPaidKey = 0xFFFF0043;
        public const uint SpecPaidKey = 0xFFFF0042;

        /// <summary>Bit 0 of <see cref="LevelPaidKey"/>: the mask was initialised (levels reached before it existed count as paid).</summary>
        private const uint MaskReady = 1;

        private const uint VowLevel = 9;

        public LoveService(ITableService tableService, IRewardService rewardService, ILoveBackfillService loveBackfill)
        {
            this.tableService = tableService;
            this.rewardService = rewardService;
            this.loveBackfill = loveBackfill;
            tables = tableService;
        }

        /// <summary>
        /// The pending event (Love field 3) of a character for every gun the client receives (login, CS_Guns, gun updates): without it the client
        /// shows a full bar with no event button after leaving the dormitory or losing the together-battle, and the affection is stuck (A-227).
        /// </summary>
        public static uint PendingSuffix(GunEntity gun) =>
            tables is null ? 0 : new LoveService(tables, null!, null!).Pending(gun)?.Suffix ?? 0;

        public uint Cap => tableService.GetTable<LoveLevelData>().Where(l => TableFields.U(l, 2) > 0).Select(l => TableFields.U(l, 1)).DefaultIfEmpty(8u).Max();

        public long Threshold(uint level) =>
            tableService.GetTable<LoveLevelData>().FirstOrDefault(l => TableFields.U(l, 1) == level) is { } row ? TableFields.U(row, 2) : long.MaxValue;

        public void AddExperience(GunEntity gun, long experience)
        {
            uint level = gun.LoveLevel == 0 ? 1 : gun.LoveLevel;
            gun.LoveLevel = level;
            gun.LoveExp = Math.Min(gun.LoveExp + experience, Threshold(Math.Min(level, Cap)));
        }

        public LoveEvent? Pending(GunEntity gun)
        {
            uint level = gun.LoveLevel == 0 ? 1 : gun.LoveLevel;
            if (level >= Cap || gun.LoveExp < Threshold(level))
                return null;

            IMessage? levelRow = tableService.GetTable<LoveLevelData>().FirstOrDefault(l => TableFields.U(l, 1) == level);
            uint suffix = levelRow is null ? 0 : TableFields.U(levelRow, 3);
            if (suffix == 0 || suffix == VowEvent)
                return null;

            IMessage? row = tableService.GetTable<LoveEventData>().FirstOrDefault(e => TableFields.U(e, 2) == gun.GunId && TableFields.U(e, 3) == suffix);
            return row is null ? null : new LoveEvent(TableFields.U(row, 1), suffix, TableFields.U(row, 4), TableFields.Map(row, 6).ToList(), TableFields.U(row, 7));
        }

        public void Advance(uint uid, GunEntity gun, List<IMessage> messages)
        {
            uint level = gun.LoveLevel == 0 ? 1 : gun.LoveLevel;
            gun.LoveLevel = Math.Min(level + 1, Cap);
            PayLevelRewards(uid, gun, level, messages);
        }

        public void PayLevelRewards(uint uid, GunEntity gun, uint fromLevel, List<IMessage> messages)
        {
            uint current = gun.LoveLevel == 0 ? 1 : gun.LoveLevel;
            uint paid = gun.GunTalentConsume.GetValueOrDefault(LevelPaidKey);
            if ((paid & MaskReady) == 0)
            {
                // First time for this doll: the older code already paid column 7 of the levels it had reached (fromLevel), and the ring of
                // level 9 only when RingPaidKey says so. Those are not paid again.
                paid = MaskReady;
                for (uint level = 2; level <= Math.Min(fromLevel, VowLevel); level++)
                    // a doll already at 9 with the vow made got its ring from the old vow flow, which did not set RingPaidKey
                    if (level != VowLevel || gun.GunTalentConsume.GetValueOrDefault(Handlers.LoveHandler.RingPaidKey) != 0
                        || gun.GunTalentConsume.GetValueOrDefault(Handlers.LoveHandler.VowTimeKey) != 0)
                        paid |= 1u << (int)level;
            }

            uint vowStart = VowStartLevel();
            for (uint level = 2; level <= Math.Min(current, VowLevel); level++)
            {
                uint bit = 1u << (int)level;
                if ((paid & bit) != 0)
                    continue;
                paid |= bit;

                if (tableService.GetTable<LoveLevelData>().FirstOrDefault(l => TableFields.U(l, 1) == level) is { } row)
                    foreach ((uint item, uint count) in TableFields.Map(row, 7))
                        rewardService.Grant(uid, item, (int)count, messages);
                if (level == VowLevel)
                    gun.GunTalentConsume[Handlers.LoveHandler.RingPaidKey] = 1;

                // the level that opens the vow also lists LoveConfigData column 9 (300002 铭契投影) and the doll's affinity key (both idempotent)
                if (level == vowStart && loveBackfill is not null)
                {
                    foreach ((uint item, uint count) in loveBackfill.Claim(uid, gun.GunId))
                        rewardService.Grant(uid, item, (int)count, messages);
                    foreach (Handlers.PublicTalentHandler.ExtraItem key in loveBackfill.GrantAffinityKeys(uid, [gun.GunId]))
                        messages.Add(new SC_NewPublicTalentSkillItem { PublicSkillItem = Handlers.PublicTalentHandler.ToProto(key.Id, key.StcId, 0) });
                }
            }

            gun.GunTalentConsume[LevelPaidKey] = paid;
            PaySpecRewards(uid, gun, current, messages);
        }

        private uint VowStartLevel() =>
            tableService.GetTable<LoveConfigData>().Select(row => TableFields.U(row, 5)).FirstOrDefault(level => level > 0) is var configured and > 0 ? configured : 5;

        /// <summary>
        /// The doll's own rewards (<c>LoveSpecData</c>: column 2 doll, 3 = reward index, 4 = items). <c>LoveLevelData</c> column 9 names the index a
        /// level unlocks (5 -> 1 affinity key, 6 -> 2 portrait frame, 7 -> 3 accessory skin, 8 -> 4 title and weapon skin); the last index (avatar)
        /// has no level and comes with the vow (level 9). ASSUMPTION A-280 (from the affinity panel "默契回馈" and the frame text "契合度达到6级解锁").
        /// Never paid before: login pays every index already reached. The affinity key and the LoveConfigData column 9 items have their own path.
        /// </summary>
        private void PaySpecRewards(uint uid, GunEntity gun, uint current, List<IMessage> messages)
        {
            List<IMessage> specs = tableService.GetTable<LoveSpecData>().Cast<IMessage>().Where(row => TableFields.U(row, 2) == gun.GunId).ToList();
            if (specs.Count == 0)
                return;

            HashSet<uint> reached = tableService.GetTable<LoveLevelData>().Cast<IMessage>()
                .Where(row => TableFields.U(row, 1) <= current && TableFields.U(row, 9) > 0).Select(row => TableFields.U(row, 9)).ToHashSet();
            HashSet<uint> byLevel = tableService.GetTable<LoveLevelData>().Cast<IMessage>().Select(row => TableFields.U(row, 9)).Where(spec => spec > 0).ToHashSet();
            if (current >= VowLevel)
                foreach (IMessage row in specs)
                    if (!byLevel.Contains(TableFields.U(row, 3)))
                        reached.Add(TableFields.U(row, 3));

            HashSet<uint> skip = [LoveBackfillService.AffinityKeyBase + gun.GunId];
            if (tableService.GetTable<LoveConfigData>().FirstOrDefault() is { } config)
                skip.UnionWith(TableFields.Map(config, 9).Select(p => p.Key));

            uint paid = gun.GunTalentConsume.GetValueOrDefault(SpecPaidKey);
            uint before = paid;
            foreach (IMessage row in specs.OrderBy(row => TableFields.U(row, 3)))
            {
                uint spec = TableFields.U(row, 3);
                if (spec is 0 or > 31 || !reached.Contains(spec) || (paid & (1u << (int)spec)) != 0)
                    continue;
                paid |= 1u << (int)spec;
                foreach ((uint item, uint count) in TableFields.Map(row, 4))
                    if (!skip.Contains(item))
                        rewardService.Grant(uid, item, (int)Math.Max(1, count), messages);
            }

            if (paid != before)
                gun.GunTalentConsume[SpecPaidKey] = paid;
        }
    }
}
