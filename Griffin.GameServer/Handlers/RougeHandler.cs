using Griffin.Common.Networking;
using Griffin.Common.Proto;
using Griffin.Common.Protocol;
using Griffin.GameServer.Extensions;
using Griffin.GameServer.Services;

namespace Griffin.GameServer.Handlers
{
    /// <summary>
    /// 遗珍回收 "Rouge 1" (plans 600002 and 600003) and shared season/finish/talent/grade endpoints for "Rouge 2" (plan 600004).
    /// </summary>
    public sealed class RougeHandler(IRougeService rouge, IRouge2Service rouge2) : RougeHandlerBase
    {
        public override void HandleRougeAllPlans(CS_RougeAllPlans request, Connection connection)
        {
            connection.Send(new SC_RougeAllPlans
            {
                Plans =
                {
                    [600004] = true,
                    [600003] = true,
                    [600002] = true,
                },
            });
        }

        public override void HandleGetRougeInfo(CS_GetRougeInfo request, Connection connection)
        {
            if (connection.Account is null || !rouge.IsPlan(request.PlanId))
                return;

            connection.Send(new SC_GetRougeInfo { Info = rouge.BuildInfo(connection.Account.Uid, request.PlanId) });
        }

        public override void HandleGetRougeMapInfo(CS_GetRougeMapInfo request, Connection connection)
        {
            if (connection.Account is null || !rouge.IsPlan(request.PlanId))
                return;

            connection.Send(new SC_GetRougeMapInfo { Map = rouge.GetMap(connection.Account.Uid, request.PlanId), PlanId = request.PlanId });
        }

        public override void HandleRougePrepare(CS_RougePrepare request, Connection connection)
        {
            if (connection.Account is null)
                return;

            if (rouge.Prepare(connection.Account.Uid, request) is { } error)
            {
                connection.RefuseRouge(MsgId.MsgCsRougePrepare, error);
                return;
            }

            connection.Send(new SC_RougePrepare { Info = rouge.BuildInfo(connection.Account.Uid, request.PlanId) });
        }

        public override void HandleRougeCancelPrepare(CS_RougeCancelPrepare request, Connection connection)
        {
            if (connection.Account is null || !rouge.IsPlan(request.PlanId))
                return;

            rouge.CancelPrepare(connection.Account.Uid, request.PlanId);
            connection.Send(new SC_RougeCancelPrepare { Info = rouge.BuildInfo(connection.Account.Uid, request.PlanId) });
        }

        public override void HandleRougeStart(CS_RougeStart request, Connection connection)
        {
            if (connection.Account is null)
                return;

            var extra = new List<Google.Protobuf.IMessage>();
            if (rouge.Start(connection.Account.Uid, request.PlanId, out PLPBPIBDGNB? map, extra) is { } error)
            {
                connection.RefuseRouge(MsgId.MsgCsRougeStart, error);
                return;
            }

            extra.Insert(0, new SC_RougeStart { Map = map, PlanId = request.PlanId });
            connection.SendAutoEncrypted(extra.ToArray());
        }

        public override void HandleRougePackOp(CS_RougePackOp request, Connection connection)
        {
            if (connection.Account is null)
                return;

            var messages = new List<Google.Protobuf.IMessage>();
            if (rouge.PackOp(connection.Account.Uid, request.PlanId, request.CJJJLMCADGM, request.IHLNPPPJELG, (uint)Math.Max(0, request.BEKLEGCIKCI), messages) is { } error)
            {
                connection.RefuseRouge(MsgId.MsgCsRougePackOp, error);
                return;
            }

            connection.SendAutoEncrypted(messages.ToArray());
        }

        public override void HandleRougeChooseChip(CS_RougeChooseChip request, Connection connection)
        {
            if (connection.Account is null)
                return;

            var messages = new List<Google.Protobuf.IMessage>();
            if (rouge.PackOp(connection.Account.Uid, request.PlanId, CS_RougePackOp.Types.AAOPFMBDJHO.OpTypePick, CS_RougePackOp.Types.JAJGPMKINOD.OpTargetChip, request.ODMEICDCEDP, messages) is { } error)
            {
                connection.RefuseRouge(MsgId.MsgCsRougeChooseChip, error);
                return;
            }

            var packOp = messages.OfType<SC_RougePackOp>().FirstOrDefault();
            if (packOp is not null)
                messages.Remove(packOp);
            messages.Insert(0, new SC_RougeChooseChip { IELOGFIINGN = packOp?.IELOGFIINGN, PlanId = request.PlanId });
            connection.SendAutoEncrypted(messages.ToArray());
        }

        public override void HandleRougeTakeGradeReward(CS_RougeTakeGradeReward request, Connection connection)
        {
            if (connection.Account is null)
                return;

            var messages = new List<Google.Protobuf.IMessage>();
            List<uint> taken;
            HNINDAOJCKP? error = rouge2.IsPlan(request.PlanId)
                ? rouge2.TakeGradeReward(connection.Account.Uid, request.PlanId, request.MMADAMIMGCM, messages, out taken)
                : rouge.TakeGradeReward(connection.Account.Uid, request.PlanId, request.MMADAMIMGCM, messages, out taken);
            if (error is not null)
            {
                connection.RefuseRouge(MsgId.MsgCsRougeTakeGradeReward, error.Value);
                return;
            }

            messages.Insert(0, new SC_RougeTakeGradeReward { EJCFAFMIDBH = { taken }, PlanId = request.PlanId });
            connection.SendAutoEncrypted(messages.ToArray());
        }

        public override void HandleRougeUnlockTalent(CS_RougeUnlockTalent request, Connection connection)
        {
            if (connection.Account is null)
                return;

            var messages = new List<Google.Protobuf.IMessage>();
            List<uint> unlocked;
            HNINDAOJCKP? error = rouge2.IsPlan(request.PlanId)
                ? rouge2.UnlockTalent(connection.Account.Uid, request.PlanId, request.TalentId, messages, out unlocked)
                : rouge.UnlockTalent(connection.Account.Uid, request.PlanId, request.TalentId, messages, out unlocked);
            if (error is not null)
            {
                connection.RefuseRouge(MsgId.MsgCsRougeUnlockTalent, error.Value);
                return;
            }

            messages.Insert(0, new SC_RougeUnlockTalent { MMIKNJIBMBA = { unlocked }, PlanId = request.PlanId });
            connection.SendAutoEncrypted(messages.ToArray());
        }

        public override void HandleRougeFinish(CS_RougeFinish request, Connection connection)
        {
            if (connection.Account is null)
                return;

            var extra = new List<Google.Protobuf.IMessage>();
            SC_RougeFinish? result;
            HNINDAOJCKP? error = rouge2.IsPlan(request.PlanId)
                ? rouge2.Finish(connection.Account.Uid, request.PlanId, request.Reason, out result, extra)
                : rouge.Finish(connection.Account.Uid, request.PlanId, request.Reason, out result, extra);
            if (error is not null)
            {
                connection.RefuseRouge(MsgId.MsgCsRougeFinish, error.Value);
                return;
            }

            // Official Capture #7 [1188-1190]: for Rouge2 (600004), SC_RougeGameUpdate pushes precede SC_RougeFinish; for Rouge1, SC_RougeFinish leads.
            if (rouge2.IsPlan(request.PlanId))
                extra.Add(result!);
            else
                extra.Insert(0, result!);
            connection.SendAutoEncrypted(extra.ToArray());
        }

        public override void HandleRougeSeasonInfo(CS_RougeSeasonInfo request, Connection connection)
        {
            if (connection.Account is null)
                return;

            uint plan = request.PlanId != 0 ? request.PlanId : Rouge2Service.PlanId;
            connection.Send(new SC_RougeSeasonInfo
            {
                PlanId = plan,
                KCCBNBAGLII = rouge2.BuildSeasonInfo(connection.Account.Uid, plan),
            });
        }
    }

    /// <summary>The node requests of the 遗珍回收 map (preview, open, interact); the logic is in <see cref="RougeService"/>.</summary>
    public sealed class RougeNodeHandler(IRougeService rouge) : RougeNodeHandlerBase
    {
        public override void HandleRougeNodePreview(CS_RougeNodePreview request, Connection connection)
        {
            if (connection.Account is null)
                return;

            if (rouge.PreviewNode(connection.Account.Uid, request.PlanId, request.Id, out ODFMONHCBIO? node) is { } error)
            {
                connection.RefuseRouge(MsgId.MsgCsRougeNodePreview, error);
                return;
            }

            connection.Send(new SC_RougeNodePreview { GCMADDJNGMI = node, PlanId = request.PlanId });
        }

        public override void HandleRougeNodeOpen(CS_RougeNodeOpen request, Connection connection)
        {
            if (connection.Account is null)
                return;

            if (rouge.OpenNode(connection.Account.Uid, request.PlanId, request.Id, out ODFMONHCBIO? node, out PJDHPAHKGJL? gunPack) is { } error)
            {
                connection.RefuseRouge(MsgId.MsgCsRougeNodeOpen, error);
                return;
            }

            var replies = new List<Google.Protobuf.IMessage> { new SC_RougeNodeOpen { GCMADDJNGMI = node, PlanId = request.PlanId } };
            if (gunPack is not null)
                replies.Add(new SC_RougePackOp { HIOLNHOOLOE = gunPack, PlanId = request.PlanId });
            connection.SendAutoEncrypted(replies.ToArray());
        }

        public override void HandleRougeNodeInteract(CS_RougeNodeInteract request, Connection connection)
        {
            if (connection.Account is null)
                return;

            var extra = new List<Google.Protobuf.IMessage>();
            if (rouge.InteractNode(connection.Account.Uid, request.PlanId, request.Id, request.LJJEFHEDHLB, request.KBJHHBCEPLB, out ODFMONHCBIO? node, extra) is { } error)
            {
                connection.RefuseRouge(MsgId.MsgCsRougeNodeInteract, error);
                return;
            }

            extra.Insert(0, new SC_RougeNodeInteract { GCMADDJNGMI = node, PlanId = request.PlanId });
            connection.SendAutoEncrypted(extra.ToArray());
        }
    }
}
