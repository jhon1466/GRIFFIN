using Griffin.Common.Networking;
using Griffin.Common.Table;
using Griffin.Common.Proto;
using Griffin.Common.Protocol;
using Griffin.GameServer.Extensions;
using Griffin.GameServer.Services;

namespace Griffin.GameServer.Handlers
{
    public sealed class SimCombatHandler(ISimCombatWeekService week, IAccountStateService accountState, ITableService tableService, IRewardService rewardService) : SimCombatHandlerBase
    {
        /// <summary>The wished effect of a weapon-part stage (ModWish, A-229): saved by stage and by simulation type, answered empty.</summary>
        public override void HandleSimCombatWeaponModAssignedDrop(CS_SimCombatWeaponModAssignedDrop request, Connection connection)
        {
            if (connection.Account is null)
                return;

            uint uid = connection.Account.Uid;
            ModWish.State state = accountState.Get<ModWish.State>(uid, ModWish.Key) ?? new ModWish.State();
            if (request.StageId != 0)
                state.Wishes[request.StageId] = request.HDABMJHKFIE;
            if (request.OMCNCBCGMEB != 0)
                state.Wishes[request.OMCNCBCGMEB] = request.HDABMJHKFIE;
            accountState.Set(uid, ModWish.Key, state);
            connection.Send(new SC_SimCombatWeaponModAssignedDrop());
        }

        /// <summary>Retreat from the attempt of the weekly mode: the squads and the score are dropped, the ticket is not given back (A-131).</summary>
        public override void HandleSimCombatWeekRetreat(CS_SimCombatWeekRetreat request, Connection connection)
        {
            if (connection.Account is null)
                return;

            bool boss = request.Status == SimCombatWeekly.Types.Status.Final;
            if (boss)
                week.AbandonBoss(connection.Account.Uid, request.KNPHEBDLFFP);
            else
                week.Abandon(connection.Account.Uid);
            connection.Send(new SC_SimCombatWeekRetreat
            {
                Status = request.Status,
                MCKEKMMKFFA = request.KNPHEBDLFFP,
                CEAKINDONJD = boss ? week.BossOf(connection.Account.Uid, request.KNPHEBDLFFP).Attempts : week.ViewOf(connection.Account.Uid).Attempts,
            });
        }

        public override void HandleSimCombatWeekQuit(CS_SimCombatWeekQuit request, Connection connection)
        {
            if (connection.Account is null)
                return;

            if (request.Status == SimCombatWeekly.Types.Status.Final)
                week.AbandonBoss(connection.Account.Uid, request.KNPHEBDLFFP);
            else
                week.Abandon(connection.Account.Uid);
            connection.Send(new SC_SimCombatWeekQuit { Status = request.Status, KNPHEBDLFFP = request.KNPHEBDLFFP });
        }

        /// <summary>Sweep of a level or boss that was cleared before (A-134).</summary>
        public override void HandleSimCombatWeekRaid(CS_SimCombatWeekRaid request, Connection connection)
        {
            if (connection.Account is null)
                return;

            var messages = new List<Google.Protobuf.IMessage>();
            if (week.Raid(connection.Account.Uid, request.Status, request.KNPHEBDLFFP, messages) is { } error)
            {
                connection.Refuse(MsgId.MsgCsSimCombatWeekRaid, error);
                return;
            }

            connection.SendAutoEncrypted(messages.ToArray());
        }

        public override void HandleSimCombatInfo(CS_SimCombatInfo request, Connection connection)
        {
            connection.Send(new SC_SimCombatInfo
            {
                Info = new SimCombatInfo { AdvancedMaxLevel = 0 },
            });
        }

        /// <summary>峰值推定 progress of the account (A-284): which levels of each group are passed and which rewards are still to claim.</summary>
        public override void HandleSimCombatMythicInfo(CS_SimCombatMythicInfo request, Connection connection)
        {
            EKOHFHNPMFN info = connection.Account is { } account ? MythicProgress.Info(accountState, account.Uid) : new EKOHFHNPMFN();
            connection.Send(new SC_SimCombatMythicInfo { Info = info });
        }

        /// <summary>The client saw the new passes: they become finished (A-284). Unanswered, the request was refused as "mode not started".</summary>
        public override void HandleSimCombatMythicConfirmNewPass(CS_SimCombatMythicConfirmNewPass request, Connection connection)
        {
            if (connection.Account is { } account)
                MythicProgress.ConfirmNewPass(tableService, accountState, account.Uid, request.NLINMGNPOHP);
            connection.Send(new SC_SimCombatMythicConfirmNewPass());
        }

        /// <summary>Claims the rewards of passed levels (SimCombatMythicLevelData column 7), once each (A-284).</summary>
        public override void HandleSimCombatMythicClaimLevelReward(CS_SimCombatMythicClaimLevelReward request, Connection connection)
        {
            if (connection.Account is not { } account)
                return;
            List<Google.Protobuf.IMessage> messages = [];
            List<(uint Item, int Count)> paid = MythicProgress.ClaimRewards(tableService, accountState, account.Uid, request.NLINMGNPOHP);
            foreach ((uint item, int count) in paid)
                rewardService.Grant(account.Uid, item, count, messages);
            if (paid.Count > 0)
                PurchaseFeedback.Add(messages, paid);
            messages.Add(new SC_SimCombatMythicClaimLevelReward());
            connection.SendAutoEncrypted(messages.ToArray());
        }

        /// <summary>End of a mythic run: the current progress, nothing extra to pay (A-284).</summary>
        public override void HandleSimCombatMythicFinish(CS_SimCombatMythicFinish request, Connection connection)
        {
            SC_SimCombatMythicFinish finish = new();
            if (connection.Account is { } account)
                foreach ((uint group, MythicLeveL levels) in MythicProgress.Info(accountState, account.Uid).StageInfo)
                    finish.StageInfo[group] = levels;
            connection.Send(finish);
        }

        // No mythic hard run is recorded on this server (no battle result of that mode is kept), so the history is empty.
        public override void HandleSimCombatMythicHardHistory(CS_SimCombatMythicHardHistory request, Connection connection) =>
            connection.Send(new SC_SimCombatMythicHardHistory());

        public override void HandleSimCombatMythicHardInfo(CS_SimCombatMythicHardInfo request, Connection connection)
        {
            connection.Send(
            new SC_SimCombatMythicHardInfo
            {
                Current =
                {
                    new CBMLKOLAIJA.Types.HDBBHGABLCP
                    {
                        EPCCANNLACO = 26,
                        JOCEPCJGCDA = { },
                        PlanId = 180026,
                    },
                },
            }
            );
        }

        public override void HandleSimCombatResourceInfo(CS_SimCombatResourceInfo request, Connection connection)
        {
            // the best sync value of every stage of the account, per stage type (A-149)
            var reply = new SC_SimCombatResourceInfo();
            if (connection.Account is not null)
            {
                var all = accountState.Get<Dictionary<string, Dictionary<string, uint>>>(connection.Account.Uid, "simcombat.resource") ?? [];
                foreach ((string type, Dictionary<string, uint> stages) in all)
                {
                    var resource = new SimCombatResource();
                    foreach ((string stage, uint value) in stages)
                        resource.Info[uint.Parse(stage)] = value;
                    reply.SimCombatResource[uint.Parse(type)] = resource;
                }
            }

            connection.Send(reply);
        }
    }
}
