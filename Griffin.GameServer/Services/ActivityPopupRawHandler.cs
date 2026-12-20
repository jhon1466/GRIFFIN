using Griffin.Common.Networking;
using Griffin.Common.Packets;
using Griffin.GameServer.Services.Darkov;

namespace Griffin.GameServer.Services
{
    /// <summary>
    /// The red dot click of an event (12657) and the "popup read" mark (29932), answered like the official capture of 2026-12-19 (R-102):
    /// the click is echoed whole, and the read mark <c>{1: kind, 2: packed ids}</c> is answered <c>{1: kind, 2: {1: packed ids}}</c>.
    /// The empty templates answered before gave the client nothing back to mark.
    /// </summary>
    public sealed class ActivityPopupRawHandler : IRawPacketHandler
    {
        private const ushort RedDotClick = 12657, RedDotClickReply = 12658, PopupRead = 29932, PopupReadReply = 29933;

        public bool TryHandle(Connection connection, ushort rawMsgId, byte[] payload)
        {
            if (rawMsgId == RedDotClick)
            {
                connection.SendRawPacket(RedDotClickReply, payload);
                return true;
            }
            if (rawMsgId != PopupRead)
                return false;
            PbMsg request = PbMsg.Parse(payload);
            PbW reply = new PbW().V(1, request.U(1));
            reply.M(2, new PbW().Packed(1, request.Nums(2)));
            connection.SendRawPacket(PopupReadReply, reply.ToArray());
            return true;
        }
    }
}
