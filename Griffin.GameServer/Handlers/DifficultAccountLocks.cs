using Griffin.GameServer.Services;

namespace Griffin.GameServer.Handlers;

/// <summary>Serializes all difficult-mode state transitions for one account across its handlers.</summary>
internal static class DifficultAccountLocks
{
    public static object For(uint accountUid) => AccountLock.For(accountUid);
}
