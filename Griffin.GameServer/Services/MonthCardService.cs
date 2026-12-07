using Griffin.Common.Proto;
using Griffin.Common.Table;
using Griffin.GameServer.Handlers;

namespace Griffin.GameServer.Services;

public interface IMonthCardService : IGameService
{
    void Activate(
        uint uid,
        MonthCardData card,
        long nowSeconds,
        out List<(uint ItemId, uint Count)> immediateRewards,
        out MonthCards protoCard);

    List<(uint ItemId, uint Count)> ApplyOnLogin(
        uint uid,
        User user,
        Resource resource,
        long nowSeconds);
}

public sealed class MonthCardService(
    IAccountStateService accountState,
    ITableService tableService) : IMonthCardService
{
    private const string StateKey = "monthcard.v1";

    public sealed class MonthCardRecord
    {
        public long InvalidTime { get; set; }
        public string LastDailyDay { get; set; } = string.Empty;
    }

    private static string TodayKey() => GameDay.Now().ToString("yyyy-MM-dd");

    private static long NextResetSeconds()
    {
        DateTimeOffset now = GameDay.Now();
        var next = new DateTimeOffset(now.Year, now.Month, now.Day, 5, 0, 0, now.Offset);
        if (next <= now)
            next = next.AddDays(1);
        return next.ToUnixTimeSeconds();
    }

    public void Activate(
        uint uid,
        MonthCardData card,
        long nowSeconds,
        out List<(uint ItemId, uint Count)> immediateRewards,
        out MonthCards protoCard)
    {
        immediateRewards = [];

        lock (AccountLock.For(uid))
        {
            Dictionary<uint, MonthCardRecord> map = accountState.Get<Dictionary<uint, MonthCardRecord>>(uid, StateKey) ?? [];
            if (!map.TryGetValue(card.Id, out MonthCardRecord? rec))
                map[card.Id] = rec = new MonthCardRecord();

            long durationSec = (card.Duration > 0 ? card.Duration : 30L) * 86400L;
            long baseTime = Math.Max(rec.InvalidTime, nowSeconds);
            long invalidTime = baseTime + durationSec;

            if (card.Maxduration > 0)
            {
                long maxInvalid = nowSeconds + card.Maxduration * 86400L;
                if (invalidTime > maxInvalid)
                    invalidTime = maxInvalid;
            }

            rec.InvalidTime = invalidTime;

            foreach ((uint itemId, uint count) in card.RewardOnce)
            {
                if (itemId > 0 && count > 0)
                    immediateRewards.Add((itemId, count));
            }

            string today = TodayKey();
            if (rec.LastDailyDay != today)
            {
                rec.LastDailyDay = today;
                foreach ((uint itemId, uint count) in card.RewardDaily)
                {
                    if (itemId > 0 && count > 0)
                        immediateRewards.Add((itemId, count));
                }
            }

            accountState.Set(uid, StateKey, map);

            protoCard = new MonthCards
            {
                InvalidTime = rec.InvalidTime,
                NextTime = NextResetSeconds(),
                OJJBJJIKKLE = true,
            };
        }
    }

    public List<(uint ItemId, uint Count)> ApplyOnLogin(
        uint uid,
        User user,
        Resource resource,
        long nowSeconds)
    {
        List<(uint ItemId, uint Count)> dailyRewards = [];

        lock (AccountLock.For(uid))
        {
            Dictionary<uint, MonthCardRecord> map = accountState.Get<Dictionary<uint, MonthCardRecord>>(uid, StateKey) ?? [];
            if (map.Count == 0)
                return dailyRewards;

            Dictionary<uint, MonthCardData> table = tableService.GetTable<MonthCardData>().ToDictionary(m => m.Id);
            string today = TodayKey();
            long nextReset = NextResetSeconds();
            bool dirty = false;

            foreach ((uint cardId, MonthCardRecord rec) in map)
            {
                if (rec.InvalidTime <= nowSeconds)
                    continue;

                user.MonthCard[cardId] = new MonthCards
                {
                    InvalidTime = rec.InvalidTime,
                    NextTime = nextReset,
                    OJJBJJIKKLE = true,
                };
                resource.MonthCard[cardId] = new MonthCard
                {
                    InvalidTime = rec.InvalidTime,
                    NextTime = nextReset,
                };

                if (rec.LastDailyDay != today && table.TryGetValue(cardId, out MonthCardData? cardData))
                {
                    rec.LastDailyDay = today;
                    dirty = true;
                    foreach ((uint itemId, uint count) in cardData.RewardDaily)
                    {
                        if (itemId > 0 && count > 0)
                            dailyRewards.Add((itemId, count));
                    }
                }
            }

            if (dirty)
                accountState.Set(uid, StateKey, map);
        }

        return dailyRewards;
    }
}
