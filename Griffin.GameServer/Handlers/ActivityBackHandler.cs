using Griffin.Common.Networking;
using Griffin.Common.Proto;
using Griffin.Common.Protocol;
using Griffin.GameServer.Extensions;
using Griffin.GameServer.Services;

namespace Griffin.GameServer.Handlers
{
    public sealed class ActivityBackHandler(IActivityBackService back) : ActivityBackHandlerBase
    {
        // empty, as the official server answers an account that is not a returning player (see LoginHandler)
        // Fresh-start mode: a low-level account sees the "Elmo Reignition" (69999, returning player) tab in the event dialog and the client
        // builds its panel from this reply; an empty info made the panel constructor throw (NullReferenceException) and froze the dialog.
        // There the info is the open state the old login push carried (version 2, normal track, days claimed from the check-in state).
        public override void HandleActivityBackInfo(CS_ActivityBackInfo request, Connection connection)
        {
            if (!FreshStartOptions.IsEnabled || connection.Account is not { } account)
            {
                connection.Send(new SC_ActivityBackInfo());
                return;
            }

            CheckInState state = back.State(account.Uid);
            long now = connection.GameClockSeconds();
            connection.Send(new SC_ActivityBackInfo
            {
                Info = new IGHEKKLGNLA
                {
                    IAPDLJKLLNM = 1,
                    OpenTime = now - 18800,
                    HNAKPBEGGFK = 3,
                    HPABIPEOBKN = now,
                    CJOINHJCPII = state.DaysClaimed,
                    CheckinDone = state.LastClaimDate == ActivityBackService.Today(),
                    Version = 2,
                    ANGHCINLCJO = new OCLANMMGEGA { Type = IFIMADGKJOO.Normal },
                },
            });
        }

        // The paid track is sold for real money (store 7504), which this server never charges.
        public override void HandleActivityBackPaidCheckIn(CS_ActivityBackPaidCheckIn request, Connection connection) =>
            connection.Refuse(MsgId.MsgCsActivityBackPaidCheckIn, HNINDAOJCKP.ClientInputInvalid);
    }
}
