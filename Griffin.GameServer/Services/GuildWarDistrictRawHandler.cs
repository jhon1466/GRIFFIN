using Google.Protobuf;
using Griffin.Common.Networking;
using Griffin.Common.Packets;
using Griffin.Common.Proto;
using Griffin.GameServer.Services.Darkov;

namespace Griffin.GameServer.Services
{
    /// <summary>
    /// The districts of the guild war (client 4.0.5171, unknown to the protos), from the official capture of 2026-12-19 (R-107):
    /// 22149 {1 season} → 22150 {1 season, 2 {5 map area → claimed targets (bit mask)}} (the capture: {30002: 3} after claiming 1 and 2);
    /// 22153 {1 season, 2 area, 3 [targets]} → 22154 {1 map area → mask} and the rewards. A target i of an area is reached with the exploration
    /// points of <c>GuildwarAreaData</c> 20[i-1] (1400/2600/4000/5400 on 30002) and gives <c>GuildwarAreaData</c> 25+i.
    /// ASSUMPTION A-201: the points are the player's own exploration points in that area over the season.
    /// </summary>
    public sealed class GuildWarDistrictRawHandler(IAccountStateService accountState, IGuildWarExploreService explore, IRewardService rewards) : IRawPacketHandler
    {
        private const ushort Get = 22149, TargetReward = 22153;
        private const string Key = "guildwar.district.targets.v1";

        public bool TryHandle(Connection connection, ushort rawMsgId, byte[] payload)
        {
            if (rawMsgId is not (Get or TargetReward) || connection.Account is null)
                return false;
            uint uid = connection.Account.Uid;
            PbMsg req = PbMsg.Parse(payload);
            uint season = (uint)req.U(1);
            lock (AccountLock.For(uid))
            {
                Dictionary<uint, uint> claimed = accountState.Get<Dictionary<uint, uint>>(uid, Key) ?? [];
                if (rawMsgId == Get)
                {
                    PbW reply = new PbW().V(1, season);
                    if (claimed.Count > 0)
                    {
                        PbW district = new();
                        foreach ((uint area, uint areaMask) in claimed)
                            district.M(5, new PbW().V(1, area).V(2, areaMask));
                        reply.M(2, district);
                    }
                    connection.SendRawPacket(Get + 1, reply.ToArray());
                    return true;
                }

                uint areaId = (uint)req.U(2);
                PbMsg? row = RawTables.Rows("GuildwarAreaData").FirstOrDefault(r => r.U(1) == areaId);
                List<ulong> scores = row?.Nums(20) ?? [];
                uint points = explore.AreaPoints(uid, areaId);
                uint mask = claimed.GetValueOrDefault(areaId);
                var push = new List<IMessage>();
                using (RewardDrops drops = RewardDrops.Begin())
                {
                    foreach (uint target in req.Nums(3).Select(x => (uint)x).Distinct())
                    {
                        uint bit = 1u << (int)(target - 1);
                        if (target == 0 || target > scores.Count || (mask & bit) != 0 || points < scores[(int)target - 1])
                            continue;
                        mask |= bit;
                        foreach (PbMsg reward in row!.Msgs(25 + (int)target))
                            if (reward.U(1) != 0 && reward.U(2) != 0)
                                rewards.Grant(uid, (uint)reward.U(1), (int)reward.U(2), push);
                    }
                    drops.Finish(push);
                }
                claimed[areaId] = mask;
                accountState.Set(uid, Key, claimed);
                connection.SendRawPacket(TargetReward + 1, new PbW().M(1, new PbW().V(1, areaId).V(2, mask)).ToArray());
                foreach (IMessage message in push)
                    connection.Send(message);
            }
            return true;
        }
    }
}
