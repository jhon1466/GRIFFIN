using Griffin.Common.Networking;
using Griffin.Common.Proto;
using Griffin.Common.Protocol;
using Griffin.Common.Table;
using Griffin.GameServer.Services;

namespace Griffin.GameServer.Handlers
{
    public sealed class SystemHandler(ISystemUnlockService systemUnlocks, IAccountStateService accountState) : SystemHandlerBase
    {
        private const string ReadUnlocksKey = "system.unlock.read";

        public override void HandleSystemUnlocks(CS_SystemUnlocks request, Connection connection)
        {
            uint uid = connection.Account?.Uid ?? 0;
            connection.SendAutoEncrypted(systemUnlocks.BuildUnlocksMessage(uid));
        }

        public override void HandleSystemUnlockRead(CS_SystemUnlockRead request, Connection connection)
        {
            if (connection.Account is { } acc)
            {
                lock (AccountLock.For(acc.Uid))
                {
                    HashSet<uint> read = accountState.Get<HashSet<uint>>(acc.Uid, ReadUnlocksKey) ?? [];
                    if (read.Add(request.UnlockId))
                        accountState.Set(acc.Uid, ReadUnlocksKey, read);
                }
            }

            connection.Send(new SC_SystemUnlockRead { UnlockId = request.UnlockId });
        }
    }
}
