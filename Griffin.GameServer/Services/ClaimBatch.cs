using Google.Protobuf;
using Griffin.Common.Proto;

namespace Griffin.GameServer.Services
{
    /// <summary>
    /// The order of an official claim (capture 2026-12-19, quests and battle pass levels): the "obtained" window (SC_DropCollect, each drop with
    /// the source of the claim) and the progress pushes, then the claim answer, then the item and resource updates (R-115).
    /// </summary>
    public static class ClaimBatch
    {
        public static IMessage[] Order(List<IMessage> messages, FMMNODBGEJC source, Func<IMessage, bool> isReply)
        {
            if (source != FMMNODBGEJC.NoneNull)
                foreach (SC_DropCollect drop in messages.OfType<SC_DropCollect>())
                    foreach (UserDropCache item in drop.Drops.Where(d => d.CIPFHAHNMBM == FMMNODBGEJC.NoneNull))
                        item.CIPFHAHNMBM = source;
            static bool IsUpdate(IMessage m) => m is SC_Items or SC_ResourceUpdate or SC_UpdateItem;
            return [.. messages.Where(m => !IsUpdate(m) && !isReply(m)), .. messages.Where(isReply), .. messages.Where(IsUpdate)];
        }
    }
}
