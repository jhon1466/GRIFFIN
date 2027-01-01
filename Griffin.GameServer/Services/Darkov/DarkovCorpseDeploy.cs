namespace Griffin.GameServer.Services.Darkov
{
    /// <summary>
    /// Lost-item recovery (遗失物回收, GlobalDarkovData f151..f158).
    /// after dying on a stage, a <c>CS_DarkovMarch</c> without a spawn POI (<c>f6 == 0</c>) deploys the player at the lost items
    /// (<c>SC_DarkovMarch.f1.f11</c> = death position) with buff <c>f155</c> (100027 传送无敌BUFF, 60 s from the room creation frame).
    /// Every day (reset at <c>f157</c> "09:00" CN time) the first <c>f152</c> (3) deploys are free; afterwards each costs <c>f154</c> ({3041004 遗失物回收信标 x1}).
    /// </summary>
    public static class DarkovCorpseDeploy
    {
        private static readonly TimeSpan ServerOffset = TimeSpan.FromHours(8);

        private static PbMsg? Global => RawTables.Rows("GlobalDarkovData") is { Count: > 0 } rows ? rows[0] : null;

        /// <summary>Free deploys per day (<c>GlobalDarkovData.f152</c>, 3).</summary>
        public static uint FreePerDay => Global?.U(152) is > 0 and var v ? (uint)v : 3u;

        /// <summary>Cost of a deploy once the free ones are spent (<c>GlobalDarkovData.f154</c>, 1x 3041004 遗失物回收信标).</summary>
        public static (uint Cfg, uint Count) Cost
        {
            get
            {
                PbMsg? cost = Global?.Msg(154);
                uint cfg = (uint)(cost?.U(1) ?? 0);
                uint count = (uint)(cost?.U(2) ?? 0);
                return (cfg != 0 ? cfg : 3041004u, count != 0 ? count : 1u);
            }
        }

        /// <summary>Buff given on arrival (<c>GlobalDarkovData.f155</c>, 100027 传送无敌BUFF).</summary>
        public static uint ArrivalBuff => Global?.U(155) is > 0 and var v ? (uint)v : 100027u;

        /// <summary>Duration of <see cref="ArrivalBuff"/> in ms (<c>DarkovBuffConfigData.f6</c>, 60000).</summary>
        public static ulong ArrivalBuffMs =>
            RawTables.ById("DarkovBuffConfigData").GetValueOrDefault(ArrivalBuff)?.U(6) is > 0 and var ms ? ms : 60000UL;

        /// <summary>Daily reset time (<c>GlobalDarkovData.f157</c>, "09:00").</summary>
        public static TimeSpan ResetTime =>
            TimeSpan.TryParse(Global?.Str(157), out TimeSpan t) && t >= TimeSpan.Zero && t < TimeSpan.FromDays(1) ? t : TimeSpan.FromHours(9);

        /// <summary>Days since the epoch in CN time, shifted so a new day starts at <see cref="ResetTime"/>.</summary>
        public static long DayKey(DateTimeOffset now) => (now.ToOffset(ServerOffset).DateTime - ResetTime).Ticks / TimeSpan.TicksPerDay;

        /// <summary>True when the account has lost items waiting on <paramref name="stage"/>.</summary>
        public static bool HasLostItems(DarkovProfile profile, uint stage) =>
            stage != 0 && profile.LastDeathStage == stage && profile.LastDeathPos is { Length: >= 3 } && profile.LastDeathLoot.Any(x => x is not null && x.Count > 0);

        public static bool IsRecoveryRequest(DarkovProfile profile, uint stage, uint poi) =>
            poi == 0 && stage != 9002 && DarkovPresets.PresetForStage(stage) == 0 && HasLostItems(profile, stage);

        /// <summary>Free deploys still available today.</summary>
        public static uint FreeLeft(DarkovProfile profile, DateTimeOffset now)
        {
            uint used = profile.CorpseDeployDay == DayKey(now) ? profile.CorpseDeployUsed : 0u;
            return used >= FreePerDay ? 0u : FreePerDay - used;
        }

        /// <summary>
        /// Pays for one deploy to the lost items of <paramref name="stage"/>: a free daily use first, otherwise <see cref="Cost"/> from the wallet.
        /// Returns false (nothing changed) when there are no lost items or neither a free use nor enough beacons is left.
        /// </summary>
        public static bool TryUse(DarkovProfile profile, uint stage, DateTimeOffset now, out bool paidWithItem)
        {
            paidWithItem = false;
            if (!HasLostItems(profile, stage))
                return false;
            long day = DayKey(now);
            if (profile.CorpseDeployDay != day)
            {
                profile.CorpseDeployDay = day;
                profile.CorpseDeployUsed = 0;
            }
            if (profile.CorpseDeployUsed < FreePerDay)
            {
                profile.CorpseDeployUsed++;
                return true;
            }
            (uint cfg, uint count) = Cost;
            uint have = profile.Ammo.GetValueOrDefault(cfg);
            if (have < count)
                return false;
            profile.Ammo[cfg] = have - count;
            paidWithItem = true;
            return true;
        }
    }
}
