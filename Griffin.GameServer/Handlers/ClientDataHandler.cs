using Google.Protobuf;
using Griffin.Common.Networking;
using Griffin.Common.Proto;
using Griffin.GameServer.Services;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Griffin.GameServer.Handlers
{
    /// <summary>
    /// The opaque blob the client keeps on the server (which hints and guides it already showed). The client uploads it in the
    /// background and asks for it at login: what it uploads is stored per account (<c>client.data</c>, base64) and returned
    /// from then on; the fixed blob below is only the starting value. Every upload is answered (an unanswered or refused upload
    /// would make the client report an error each time).
    /// </summary>
    public class ClientDataHandler(IAccountStateService accountState, IGunService gunService, IDarkovService darkov) : ClientDataHandlerBase
    {
        private const string StateKey = "client.data";
        /// <summary>
        /// Numbers per lobby preset in field 14: 19 up to client 4.0.5136, 20 from 4.0.5171 (three presets and the active index = 61). With the old
        /// fixed 19 the second and third presets and the active index were read at the wrong place and "repaired", and the lobby went back to an
        /// older scene after a restart (R-77).
        /// </summary>
        private static int PresetStride(int count)
        {
            foreach (int stride in new[] { 20, 19 })
                if (count > 1 && (count - 1) % stride == 0 && (count - 1) / stride is >= 1 and <= 8)
                    return stride;
            return count % 20 == 0 ? 20 : 19;
        }

        public override void HandleClientDataGet(CS_ClientDataGet request, Connection connection)
        {
            HashSet<uint> ownedGuns = connection.Account is null
                ? []
                : gunService.GetPlayerGuns(connection.Account.Uid).Select(g => g.GunId).ToHashSet();

            if (connection.Account is not null && accountState.Get<string>(connection.Account.Uid, StateKey) is { Length: > 0 } saved)
            {
                byte[] data = ByteString.FromBase64(saved).ToByteArray();
                bool changed = false;
                // accounts that started with the captured blob keep its "skip the barrack animations" (A-85): changed once to "always play"
                if (accountState.Get<bool?>(connection.Account.Uid, BarrackFixKey) != true)
                {
                    data = WithBarrackSkip(data, BarrackAlwaysPlay);
                    accountState.Set<bool?>(connection.Account.Uid, BarrackFixKey, true);
                    changed = true;
                }

                byte[] sanitized = SanitizeLobbyPresets(data, ownedGuns);
                if (sanitized != data)
                {
                    data = sanitized;
                    changed = true;
                }

                if (changed)
                    accountState.Set(connection.Account.Uid, StateKey, Convert.ToBase64String(data));

                connection.Send(new SC_ClientDataGet { Data = ByteString.CopyFrom(data) });
                PushDarkovInfo(connection);
                return;
            }

            byte[] initial = SanitizeLobbyPresets(WithBarrackSkip(DefaultBlob, BarrackAlwaysPlay), ownedGuns);
            connection.Send(new SC_ClientDataGet
            {
                Data = ByteString.CopyFrom(initial)
            });
            PushDarkovInfo(connection);
        }

        /// <summary>
        /// The main lobby panel reads the Darkov season pass (SC_GetDarkovInfo field 6) for its red points as soon as it opens, but the
        /// client asks for that info near the end of the login: on the first lobby the panel threw NullReferenceException half-built and
        /// the barrack doll never appeared until the player opened a menu and came back. Sent here, early in the login, as well.
        /// </summary>
        private void PushDarkovInfo(Connection connection)
        {
            try
            {
                darkov.Answer(connection, new CS_GetDarkovInfo(), new SC_GetDarkovInfo());
                connection.Send(LobbyHandler.DurabilityInfo());
            }
            catch (Exception ex)
            {
                Serilog.Log.Warning(ex, "Early Darkov info could not be sent");
            }
        }

        private const string BarrackFixKey = "client.data.barrack";

        /// <summary>
        /// Field 9 of the client data is the setting «animations of the barracks» (<c>BarrackSkipKey</c>: 0 automatic = once a day per character, 1 skip, 2 always). The blob
        /// captured from the real game carried 1, so the level-up and break cutscenes never played. Replaced by 2 (A-85).
        /// </summary>
        private const uint BarrackAlwaysPlay = 2;

        private static byte[] WithBarrackSkip(byte[] data, uint value)
        {
            using MemoryStream output = new();
            CodedInputStream input = new(data);
            CodedOutputStream writer = new(output);
            try
            {
                bool seen = false;
                uint tag;
                while ((tag = input.ReadTag()) != 0)
                {
                    if (tag >> 3 == 9 && (tag & 7) == 0)
                    {
                        input.ReadUInt32();
                        writer.WriteTag(tag);
                        writer.WriteUInt32(value);
                        seen = true;
                        continue;
                    }

                    writer.WriteTag(tag);
                    switch (tag & 7)
                    {
                        case 0: writer.WriteUInt64(input.ReadUInt64()); break;
                        case 1: writer.WriteFixed64(input.ReadFixed64()); break;
                        case 2: writer.WriteBytes(input.ReadBytes()); break;
                        case 5: writer.WriteFixed32(input.ReadFixed32()); break;
                        default: return data;
                    }
                }

                if (!seen)
                {
                    writer.WriteTag(9, WireFormat.WireType.Varint);
                    writer.WriteUInt32(value);
                }

                writer.Flush();
                return output.ToArray();
            }
            catch (InvalidProtocolBufferException)
            {
                return data;
            }
        }

        /// <summary>
        /// Field 14 of the client data holds up to 3 Barrack/Lobby camera presets (19 ints each + 1 active index = 58 ints, where
        /// index 0 of each 19-int slot is the GunId). The captured DefaultBlob carries GunId 1052 in slots 0 and 2; if the account
        /// does not own a doll referenced there, opening the Barrack "Set as Lobby" dialog throws NullReferenceException in the client
        /// after hiding the UI. Clear any slot referencing an unowned doll (and drop field 14 when all slots are empty).
        /// </summary>
        private static byte[] SanitizeLobbyPresets(byte[] data, HashSet<uint> ownedGuns)
        {
            using MemoryStream output = new();
            CodedInputStream input = new(data);
            CodedOutputStream writer = new(output);
            bool modified = false;
            try
            {
                uint tag;
                while ((tag = input.ReadTag()) != 0)
                {
                    if (tag >> 3 == 14 && (tag & 7) == 2)
                    {
                        byte[] packed = input.ReadBytes().ToByteArray();
                        List<int> ints = [];
                        CodedInputStream packedIn = new(packed);
                        while (!packedIn.IsAtEnd)
                            ints.Add(packedIn.ReadInt32());
                        int LobbyPresetStride = PresetStride(ints.Count);

                        bool slotChanged = false;
                        int slotCount = ints.Count / LobbyPresetStride;
                        bool anyOwned = false;
                        for (int s = 0; s < slotCount; s++)
                        {
                            int start = s * LobbyPresetStride;
                            int gunId = ints[start];
                            if (gunId > 0 && !ownedGuns.Contains((uint)gunId))
                            {
                                for (int i = 0; i < LobbyPresetStride; i++)
                                    ints[start + i] = 0;
                                slotChanged = true;
                            }
                            else if (gunId > 0)
                            {
                                anyOwned = true;
                            }
                        }

                        if (anyOwned && ints.Count > slotCount * LobbyPresetStride)
                        {
                            int activeIdx = ints[slotCount * LobbyPresetStride];
                            if (activeIdx < 0 || activeIdx >= slotCount || ints[activeIdx * LobbyPresetStride] <= 0)
                            {
                                for (int s = 0; s < slotCount; s++)
                                {
                                    if (ints[s * LobbyPresetStride] > 0)
                                    {
                                        ints[slotCount * LobbyPresetStride] = s;
                                        slotChanged = true;
                                        break;
                                    }
                                }
                            }
                        }

                        if (!slotChanged)
                        {
                            writer.WriteTag(tag);
                            writer.WriteBytes(ByteString.CopyFrom(packed));
                            continue;
                        }

                        modified = true;
                        if (anyOwned)
                        {
                            using MemoryStream repacked = new();
                            CodedOutputStream repackedOut = new(repacked);
                            foreach (int v in ints)
                                repackedOut.WriteInt32(v);
                            repackedOut.Flush();
                            writer.WriteTag(tag);
                            writer.WriteBytes(ByteString.CopyFrom(repacked.ToArray()));
                        }
                        continue;
                    }

                    writer.WriteTag(tag);
                    switch (tag & 7)
                    {
                        case 0: writer.WriteUInt64(input.ReadUInt64()); break;
                        case 1: writer.WriteFixed64(input.ReadFixed64()); break;
                        case 2: writer.WriteBytes(input.ReadBytes()); break;
                        case 5: writer.WriteFixed32(input.ReadFixed32()); break;
                        default: return data;
                    }
                }

                if (!modified)
                    return data;

                writer.Flush();
                return output.ToArray();
            }
            catch (InvalidProtocolBufferException)
            {
                return data;
            }
        }

        private static readonly byte[] DefaultBlob = new byte[]
        {
                    10,
        217,
        1,
        255,
        172,
        226,
        4,
        255,
        255,
        255,
        255,
        15,
        255,
        255,
        255,
        255,
        15,
        255,
        255,
        255,
        255,
        15,
        255,
        255,
        255,
        3,
        0,
        0,
        128,
        128,
        128,
        128,
        14,
        255,
        6,
        0,
        0,
        252,
        159,
        128,
        120,
        128,
        255,
        127,
        0,
        128,
        224,
        255,
        255,
        15,
        128,
        128,
        248,
        7,
        248,
        191,
        128,
        128,
        8,
        255,
        255,
        255,
        255,
        15,
        163,
        192,
        255,
        255,
        15,
        191,
        128,
        240,
        255,
        15,
        143,
        128,
        252,
        31,
        192,
        255,
        131,
        254,
        15,
        255,
        255,
        143,
        248,
        15,
        255,
        255,
        255,
        192,
        15,
        255,
        255,
        63,
        254,
        255,
        255,
        255,
        7,
        128,
        240,
        255,
        255,
        15,
        255,
        1,
        253,
        255,
        255,
        255,
        15,
        128,
        240,
        255,
        255,
        15,
        255,
        128,
        224,
        255,
        15,
        255,
        255,
        255,
        255,
        15,
        63,
        128,
        240,
        255,
        255,
        15,
        255,
        255,
        255,
        63,
        128,
        255,
        135,
        252,
        15,
        255,
        255,
        255,
        129,
        15,
        143,
        248,
        128,
        192,
        15,
        255,
        255,
        255,
        1,
        248,
        255,
        255,
        255,
        15,
        255,
        255,
        15,
        240,
        255,
        255,
        255,
        3,
        128,
        128,
        254,
        255,
        15,
        255,
        159,
        144,
        240,
        15,
        255,
        255,
        255,
        15,
        224,
        255,
        255,
        63,
        254,
        255,
        255,
        135,
        12,
        255,
        255,
        255,
        129,
        15,
        252,
        255,
        255,
        255,
        15,
        131,
        128,
        191,
        224,
        15,
        255,
        255,
        255,
        31,
        192,
        255,
        255,
        127,
        252,
        255,
        255,
        15,
        50,
        13,
        8,
        5,
        16,
        255,
        255,
        255,
        255,
        255,
        255,
        255,
        255,
        255,
        1,
        50,
        13,
        8,
        6,
        16,
        255,
        255,
        255,
        255,
        255,
        255,
        255,
        255,
        255,
        1,
        50,
        2,
        8,
        7,
        56,
        255,
        255,
        255,
        255,
        255,
        255,
        255,
        255,
        255,
        1,
        64,
        1,
        72,
        1,
        82,
        4,
        8,
        10,
        16,
        45,
        82,
        2,
        8,
        26,
        82,
        2,
        8,
        11,
        82,
        4,
        8,
        36,
        16,
        1,
        82,
        2,
        8,
        45,
        82,
        2,
        8,
        48,
        82,
        4,
        8,
        51,
        16,
        1,
        82,
        4,
        8,
        35,
        16,
        2,
        82,
        4,
        8,
        33,
        16,
        1,
        82,
        2,
        8,
        53,
        98,
        49,
        0,
        9,
        156,
        8,
        244,
        181,
        6,
        192,
        130,
        20,
        240,
        164,
        45,
        136,
        242,
        100,
        232,
        196,
        63,
        240,
        169,
        188,
        50,
        0,
        192,
        157,
        216,
        16,
        1,
        8,
        0,
        0,
        0,
        0,
        0,
        0,
        0,
        0,
        2,
        8,
        0,
        0,
        0,
        0,
        0,
        0,
        0,
        0,
        0,
        114,
        177,
        1,
        156,
        8,
        192,
        132,
        61,
        128,
        152,
        246,
        83,
        138,
        236,
        175,
        250,
        255,
        255,
        255,
        255,
        255,
        1,
        0,
        128,
        146,
        246,
        255,
        255,
        255,
        255,
        255,
        255,
        1,
        228,
        220,
        14,
        167,
        138,
        152,
        1,
        192,
        153,
        187,
        165,
        1,
        160,
        247,
        135,
        84,
        0,
        128,
        180,
        137,
        19,
        207,
        197,
        249,
        255,
        255,
        255,
        255,
        255,
        255,
        1,
        142,
        221,
        81,
        199,
        203,
        73,
        198,
        132,
        61,
        160,
        152,
        246,
        83,
        1,
        142,
        230,
        196,
        9,
        0,
        0,
        0,
        0,
        0,
        0,
        0,
        0,
        0,
        0,
        0,
        0,
        0,
        0,
        0,
        0,
        0,
        0,
        0,
        156,
        8,
        192,
        132,
        61,
        0,
        221,
        220,
        165,
        6,
        0,
        209,
        156,
        255,
        255,
        255,
        255,
        255,
        255,
        255,
        1,
        233,
        182,
        82,
        185,
        129,
        231,
        254,
        255,
        255,
        255,
        255,
        255,
        1,
        246,
        181,
        220,
        5,
        167,
        223,
        17,
        0,
        128,
        180,
        137,
        19,
        129,
        209,
        254,
        255,
        255,
        255,
        255,
        255,
        255,
        1,
        131,
        150,
        81,
        190,
        140,
        183,
        255,
        255,
        255,
        255,
        255,
        255,
        1,
        195,
        132,
        61,
        0,
        0,
        142,
        230,
        196,
        9,
        2,
        168,
        1,
        178,
        8,
        208,
        1,
        1,
        218,
        1,
        15,
        2,
        0,
        0,
        0,
        0,
        0,
        0,
        0,
        0,
        0,
        0,
        0,
        0,
        0,
        0,
        234,
        1,
        13,
        10,
        9,
        76,
        111,
        98,
        98,
        121,
        82,
        111,
        111,
        109,
        16,
        9,
        234,
        1,
        18,
        10,
        14,
        76,
        111,
        98,
        98,
        121,
        73,
        110,
        116,
        101,
        114,
        84,
        121,
        112,
        101,
        16,
        85,
        234,
        1,
        16,
        10,
        11,
        76,
        111,
        98,
        98,
        121,
        79,
        117,
        116,
        102,
        105,
        116,
        16,
        147,
        2,
        234,
        1,
        18,
        10,
        14,
        72,
        97,
        110,
        100,
        109,
        97,
        100,
        101,
        67,
        111,
        110,
        102,
        105,
        103,
        16,
        1,
        234,
        1,
        17,
        10,
        13,
        76,
        111,
        98,
        98,
        121,
        72,
        97,
        110,
        100,
        109,
        97,
        100,
        101,
        16,
        22,
        234,
        1,
        16,
        10,
        12,
        76,
        111,
        98,
        98,
        121,
        65,
        115,
        109,
        114,
        71,
        117,
        110,
        16,
        2,
        234,
        1,
        13,
        10,
        9,
        76,
        111,
        98,
        98,
        121,
        80,
        97,
        114,
        116,
        16,
        59,
        234,
        1,
        17,
        10,
        13,
        76,
        111,
        98,
        98,
        121,
        67,
        111,
        111,
        107,
        66,
        117,
        102,
        102,
        16,
        78,
        234,
        1,
        17,
        10,
        13,
        76,
        111,
        98,
        98,
        121,
        67,
        97,
        102,
        101,
        66,
        117,
        102,
        102,
        16,
        73,
        234,
        1,
        25,
        10,
        21,
        76,
        111,
        98,
        98,
        121,
        77,
        105,
        110,
        105,
        103,
        97,
        109,
        101,
        71,
        97,
        109,
        101,
        84,
        121,
        112,
        101,
        16,
        3,
        234,
        1,
        18,
        10,
        14,
        76,
        111,
        98,
        98,
        121,
        65,
        115,
        109,
        114,
        83,
        99,
        101,
        110,
        101,
        16,
        1,
        234,
        1,
        18,
        10,
        14,
        76,
        111,
        98,
        98,
        121,
        68,
        117,
        97,
        108,
        73,
        110,
        116,
        101,
        114,
        16,
        7,
        234,
        1,
        22,
        10,
        18,
        77,
        97,
        112,
        95,
        76,
        111,
        98,
        98,
        121,
        73,
        110,
        116,
        101,
        114,
        84,
        121,
        112,
        101,
        16,
        85
        };

        /// <summary>The doll of the active lobby preset saved by the client (0 when none).</summary>
        public static uint ActiveLobbyDoll(IAccountStateService accountState, uint uid)
        {
            if (accountState.Get<string>(uid, StateKey) is not { Length: > 0 } saved)
                return 0;
            try
            {
                CodedInputStream input = new(ByteString.FromBase64(saved).ToByteArray());
                uint tag;
                while ((tag = input.ReadTag()) != 0)
                {
                    if (tag >> 3 == 14 && (tag & 7) == 2)
                    {
                        CodedInputStream packedIn = new(input.ReadBytes().ToByteArray());
                        List<int> ints = [];
                        while (!packedIn.IsAtEnd)
                            ints.Add(packedIn.ReadInt32());
                        int LobbyPresetStride = PresetStride(ints.Count);
                        int slotCount = ints.Count / LobbyPresetStride;
                        if (slotCount <= 0)
                            return 0;
                        int active = ints.Count > slotCount * LobbyPresetStride ? ints[slotCount * LobbyPresetStride] : 0;
                        if (active >= 0 && active < slotCount && ints[active * LobbyPresetStride] > 0)
                            return (uint)ints[active * LobbyPresetStride];
                        for (int s = 0; s < slotCount; s++)
                            if (ints[s * LobbyPresetStride] > 0)
                                return (uint)ints[s * LobbyPresetStride];
                        return 0;
                    }
                    switch (tag & 7)
                    {
                        case 0: input.ReadUInt64(); break;
                        case 1: input.ReadFixed64(); break;
                        case 2: input.ReadBytes(); break;
                        case 5: input.ReadFixed32(); break;
                        default: return 0;
                    }
                }
            }
            catch (InvalidProtocolBufferException) { }
            return 0;
        }

        public static bool HasLobbyPreset(IAccountStateService accountState, uint uid)
        {
            if (accountState.Get<string>(uid, StateKey) is not { Length: > 0 } saved)
                return false;
            try
            {
                CodedInputStream input = new(ByteString.FromBase64(saved).ToByteArray());
                uint tag;
                while ((tag = input.ReadTag()) != 0)
                {
                    if (tag >> 3 == 14 && (tag & 7) == 2)
                    {
                        CodedInputStream packedIn = new(input.ReadBytes().ToByteArray());
                        List<int> ints = [];
                        while (!packedIn.IsAtEnd)
                            ints.Add(packedIn.ReadInt32());
                        int LobbyPresetStride = PresetStride(ints.Count);
                        int slotCount = ints.Count / LobbyPresetStride;
                        if (slotCount <= 0)
                            return false;
                        if (ints.Count > slotCount * LobbyPresetStride)
                        {
                            int active = ints[slotCount * LobbyPresetStride];
                            return active >= 0 && active < slotCount && ints[active * LobbyPresetStride] > 0;
                        }
                        for (int s = 0; s < slotCount; s++)
                            if (ints[s * LobbyPresetStride] > 0)
                                return true;
                        return false;
                    }
                    switch (tag & 7)
                    {
                        case 0: input.ReadUInt64(); break;
                        case 1: input.ReadFixed64(); break;
                        case 2: input.ReadBytes(); break;
                        case 5: input.ReadFixed32(); break;
                        default: return false;
                    }
                }
            }
            catch (InvalidProtocolBufferException) { }
            return false;
        }

        public override void HandleClientDataUpload(CS_ClientDataUpload request, Connection connection)
        {
            if (connection.Account is not null && request.Data.Length > 0)
                accountState.Set(connection.Account.Uid, StateKey, request.Data.ToBase64());

            connection.Send(new SC_ClientDataUpload());
        }
    }
}
