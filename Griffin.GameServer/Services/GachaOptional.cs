using Griffin.Common.Table;

namespace Griffin.GameServer.Services
{
    /// <summary>
    /// The "0/260" of the standard banner (常规采购): after 260 pulls of the standard doll banners the player picks one elite doll of
    /// <c>GachaOptionalData</c> (column 1 = doll id). The client reads the pull count from <c>SC_Record</c> / <c>SC_GachaAcquirement</c>
    /// field 7 (it overwrites its copy with every pull reply, so every reply must carry it) and the "already picked" flag from
    /// <c>SC_Record.exp[5]</c> (official capture of 2026-12-19: field 7 = 291 on an account with 291 standard pulls).
    /// </summary>
    public static class GachaOptional
    {
        public const int PullsNeeded = 260;
        public const string ClaimedKey = "gacha.optional.claimed";

        /// <summary>Pulls made on the standard doll banners (<c>GachaData</c> type 1).</summary>
        public static uint StandardPulls(IAccountStateService accountState, ITableService tables, uint uid)
        {
            int total = 0;
            foreach (GachaData banner in tables.GetTable<GachaData>())
            {
                if (banner.Type != 1)
                    continue;
                total += accountState.Get<GachaPity>(uid, $"gacha.pity.{banner.Id}")?.Total ?? 0;
            }
            return (uint)total;
        }

        public static bool Claimed(IAccountStateService accountState, uint uid) => accountState.Get<bool>(uid, ClaimedKey);

        public static bool IsSelectable(ITableService tables, uint dollId) =>
            tables.GetTable<GachaOptionalData>().Any(r => TableFields.U(r, 1) == dollId);
    }
}
