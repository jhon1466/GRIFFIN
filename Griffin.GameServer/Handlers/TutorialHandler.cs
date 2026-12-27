using Griffin.Common.Networking;
using Griffin.Common.Proto;
using Griffin.Common.Table;
using Griffin.GameServer.Services;
using Griffin.GameServer.Services.Darkov;

namespace Griffin.GameServer.Handlers
{
    public sealed class TutorialHandler(ITableService tableService, IAccountStateService accountState, IRewardService rewardService) : TutorialHandlerBase
    {
        private const string DarkovTutorialKey = "darkov.tutorials";

        private sealed class DarkovTutorialState
        {
            public HashSet<uint> FinishedGroups { get; set; } = [];
            public HashSet<uint> SentPages { get; set; } = [];
        }

        private DarkovTutorialState LoadDarkovTutorials(uint uid) =>
            accountState.Get<DarkovTutorialState>(uid, DarkovTutorialKey) ?? new DarkovTutorialState();

        private void SaveDarkovTutorials(uint uid, DarkovTutorialState state) =>
            accountState.Set(uid, DarkovTutorialKey, state);

        private static bool IsDarkovLobbyGuideGroup(uint group) => group is >= 89100 and <= 89199;

        public override void HandleTutorialFinish(CS_TutorialFinish request, Connection connection)
        {
            if (connection.Account is not null)
            {
                var darkovGroups = request.GroupIds.Where(IsDarkovLobbyGuideGroup).ToList();
                if (darkovGroups.Count > 0)
                {
                    DarkovTutorialState state = LoadDarkovTutorials(connection.Account.Uid);
                    foreach (uint g in darkovGroups)
                        state.FinishedGroups.Add(g);
                    SaveDarkovTutorials(connection.Account.Uid, state);
                }
            }
            foreach (uint group in request.GroupIds)
                connection.Send(new SC_TutorialFinish { GroupId = group, TutorialType = request.TutorialType });
        }

        public override void HandleTutorialSend(CS_TutorialSend request, Connection connection)
        {
            uint pageId = request.PageId;
            var reply = new PbW();
            if (connection.Account is not null && RawTables.ById("SystemTutorialPageData").TryGetValue(pageId, out PbMsg? page))
            {
                uint uid = connection.Account.Uid;
                DarkovTutorialState state = LoadDarkovTutorials(uid);
                var rewards = page.Msgs(24).Where(m => m.U(1) != 0 && m.U(2) != 0).Select(m => ((uint)m.U(1), (uint)m.U(2))).ToList();
                if (rewards.Count > 0 && state.SentPages.Add(pageId))
                {
                    SaveDarkovTutorials(uid, state);
                    DarkovProfile profile = DarkovProfiles.Load(accountState, uid);
                    var changedSlots = new List<PbW>();
                    var changedMoney = new List<uint>();
                    var granted = new List<Google.Protobuf.IMessage>();
                    foreach ((uint cfg, uint count) in rewards)
                    {
                        if (cfg is 3041001 or 3041002 or 3041006)
                        {
                            profile.Ammo[cfg] = profile.Ammo.GetValueOrDefault(cfg) + count;
                            changedMoney.Add(cfg);
                        }
                        else if (RawTables.ById("EsItemData").ContainsKey(cfg))
                        {
                            DarkovHub.GiveBagThenStash(profile, cfg, count, changedSlots);
                        }
                        else if (!rewardService.Grant(uid, cfg, (int)count, granted).Granted) // the other tutorials pay normal items of the account
                            continue;
                        reply.M(1, new PbW().V(1, cfg).V(2, count)); // only what was really given is shown
                    }
                    if (changedSlots.Count > 0 || changedMoney.Count > 0)
                        DarkovProfiles.Save(accountState, uid, profile);
                    foreach (Google.Protobuf.IMessage message in granted)
                        connection.Send(message);
                    connection.SendRawPacketsWith([(11405, reply.ToArray())]);
                    if (changedSlots.Count > 0 || changedMoney.Count > 0)
                        connection.SendRawPacketsWith([(DarkovHub.ItemUpdate, DarkovHub.Update(changedSlots, profile, changedMoney))]);
                    return;
                }
            }
            // no reward, or already collected: an empty answer
            connection.SendRawPacketsWith([(11405, reply.ToArray())]);
        }


        public override void HandleTutorialInfo(CS_TutorialInfo request, Connection connection)
        {
            DarkovTutorialState? darkovState = connection.Account is null ? null : LoadDarkovTutorials(connection.Account.Uid);
            // every tutorial group of the client's own tables is reported as finished (the first-battle guide groups 1010101,
            // 1010111, 1010121... included): the private server has no tutorial progression to track
            var info = new SC_TutorialInfo
            {
                TutorialInfo = new Tutorial
                {
                    Sends =
                    {
                        { 150301u, true },
                        { 150402u, true },
                        { 170104u, true },
                        { 190104u, true },
                        { 500202u, true },
                    },
                    Finished =
                    {
                        { 102u, true },
                        { 201u, true },
                        { 202u, true },
                        { 203u, true },
                        { 301u, true },
                        { 302u, true },
                        { 303u, true },
                        { 501u, true },
                        { 502u, true },
                        { 503u, true },
                        { 504u, true },
                        { 505u, true },
                        { 506u, true },
                        { 599u, true },
                        { 901u, true },
                        { 902u, true },
                        { 903u, true },
                        { 1301u, true },
                        { 1501u, true },
                        { 1502u, true },
                        { 1503u, true },
                        { 1504u, true },
                        { 1511u, true },
                        { 1512u, true },
                        { 1513u, true },
                        { 1514u, true },
                        { 1515u, true },
                        { 1516u, true },
                        { 1517u, true },
                        { 1518u, true },
                        { 1519u, true },
                        { 1520u, true },
                        { 1601u, true },
                        { 1602u, true },
                        { 1701u, true },
                        { 1702u, true },
                        { 1703u, true },
                        { 1711u, true },
                        { 1712u, true },
                        { 1713u, true },
                        { 1714u, true },
                        { 1715u, true },
                        { 1716u, true },
                        { 1717u, true },
                        { 1718u, true },
                        { 1719u, true },
                        { 1720u, true },
                        { 1801u, true },
                        { 1802u, true },
                        { 1803u, true },
                        { 1901u, true },
                        { 1902u, true },
                        { 1903u, true },
                        { 1911u, true },
                        { 1912u, true },
                        { 1913u, true },
                        { 1914u, true },
                        { 1915u, true },
                        { 1916u, true },
                        { 1917u, true },
                        { 1918u, true },
                        { 1919u, true },
                        { 1920u, true },
                        { 2001u, true },
                        { 2002u, true },
                        { 5001u, true },
                        { 5002u, true },
                        { 5003u, true },
                        { 5004u, true },
                        { 5101u, true },
                    },
                },
            };
            foreach (uint group in tableService.GetTable<TutorialGroupData>().Select(row => row.Id))
                info.TutorialInfo.Finished[group] = true;
            // the system tutorials (SystemTutorialGroupData, e.g. 4301 of the weapon parts panel) are guided overlays that wait for a click on a highlighted button:
            // left unfinished they block the panel ("the game freezes when a part is upgraded", client log 21:40).
            // Darkov Suomi lobby guide groups (89100..89199) are tracked per account so the player gets Suomi's full post-prologue progression guides & rewards.
            foreach (uint group in tableService.GetTable<SystemTutorialGroupData>().Select(row => TableFields.U(row, 1)))
            {
                if (IsDarkovLobbyGuideGroup(group))
                {
                    if (darkovState is not null && darkovState.FinishedGroups.Contains(group))
                        info.TutorialInfo.Finished[group] = true;
                }
                else
                    info.TutorialInfo.Finished[group] = true;
            }
            if (darkovState is not null)
                foreach (uint sentPage in darkovState.SentPages)
                    info.TutorialInfo.Sends[sentPage] = true;
            connection.Send(2, info);
        }
    }
}
