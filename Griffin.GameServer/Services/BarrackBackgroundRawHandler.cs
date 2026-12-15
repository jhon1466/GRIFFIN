using Griffin.Common.Networking;
using Griffin.Common.Packets;

namespace Griffin.GameServer.Services
{
    /// <summary>
    /// Barrack background (整备室背景, client 4.0.5171, messages unknown to the protos): 29920 {1: background} applies one and expects 29921
    /// (empty); 29922 asks for the applied one and expects 29923 {1: background} (0 = the default). 29920 was dropped without a reply, so
    /// applying «新古典印象» did nothing (R-74). Kept per account.
    /// </summary>
    public sealed class BarrackBackgroundRawHandler(IAccountStateService accountState) : IRawPacketHandler
    {
        private const ushort Set = 29920, SetReply = 29921, Get = 29922, GetReply = 29923;
        private const string Key = "barrack.background";

        public bool TryHandle(Connection connection, ushort rawMsgId, byte[] payload)
        {
            if (rawMsgId is not (Set or Get) || connection.Account is null)
                return false;

            uint uid = connection.Account.Uid;
            if (rawMsgId == Set)
            {
                uint id = 0;
                int i = 0;
                while (i < payload.Length)
                {
                    ulong tag = ReadVarint(payload, ref i);
                    if (tag == 0x08)
                        id = (uint)ReadVarint(payload, ref i);
                    else
                        break;
                }

                accountState.Set<uint?>(uid, Key, id);
                connection.SendRawPacket(SetReply, []);
                return true;
            }

            uint saved = accountState.Get<uint?>(uid, Key) ?? 0;
            using MemoryStream reply = new();
            if (saved != 0)
            {
                reply.WriteByte(0x08);
                ulong v = saved;
                while (v >= 0x80)
                {
                    reply.WriteByte((byte)(v | 0x80));
                    v >>= 7;
                }
                reply.WriteByte((byte)v);
            }

            connection.SendRawPacket(GetReply, reply.ToArray());
            return true;
        }

        private static ulong ReadVarint(byte[] b, ref int i)
        {
            ulong v = 0;
            for (int s = 0; i < b.Length; s += 7)
            {
                byte c = b[i++];
                v |= (ulong)(c & 0x7F) << s;
                if ((c & 0x80) == 0)
                    break;
            }
            return v;
        }
    }
}
