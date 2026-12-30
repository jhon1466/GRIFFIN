using Griffin.Common.Networking;
using Griffin.Common.Proto;
using Griffin.GameServer.Services;

namespace Griffin.GameServer.Handlers
{
    public sealed class BackgroundHandler(IBackgroundService backgroundService, IAccountStateService accountState,
        IDailyQuestProgressService questProgress, IBattlepassService battlepass, IEventTaskService eventTasks,
        ILobbyCookingService cooking, ILobbyGardenService garden, Services.Darkov.IDarkovSeasonService? darkovSeason = null, IControlRoomExamineService? gunExamine = null) : BackgroundHandlerBase
    {
        public override void HandleBackgroundInfo(CS_BackgroundInfo request, Connection connection)
        {
            // the stored choice (BackgroundChange); the default for an account that never changed it
            uint background = connection.Account is null ? 3056 : backgroundService.GetCurrentBackground(connection.Account.Uid);
            if (connection.Account is not null && background == 998 && !ClientDataHandler.HasLobbyPreset(accountState, connection.Account.Uid))
                background = BackgroundService.DefaultBackgroundId;
            connection.Send(new SC_BackgroundInfo { Background = background });
            // the login counter syncs held back by the first CS_QuestCount (A-294)
            if (connection.Account is not null && LoginSyncs.TakePending(connection))
                connection.SendAutoEncrypted(LoginSyncs.Build(connection.Account.Uid, questProgress, battlepass, eventTasks, cooking, garden, connection.GameClockSeconds(), darkovSeason, gunExamine));
        }

        public override void HandleBackgroundChange(CS_BackgroundChange request, Connection connection)
        {
            if (connection.Account == null) return;

            if (request.BackGround != 0)
                backgroundService.SetCurrentBackground(connection.Account.Uid, request.BackGround);

            connection.Send(new SC_BackgroundChange());
        }
    }
}
