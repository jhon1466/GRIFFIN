using Google.Protobuf;
using Griffin.Common.Proto;
using Griffin.Common.Table;

namespace Griffin.GameServer.Services;

/// <summary>Only the tutorial fixtures are implicit. Every subsequent purchase belongs to one account.</summary>
internal sealed class LobbyConstruction(
    ITableService tables, IAccountStateService state, ILobbyProgressService progress,
    IItemUseService costs, IRewardService rewards, ILobbyHeatService heat)
{
    internal const string RoomsKey = "lobby.rooms";
    internal const string PartsKey = "lobby.parts";
    internal const string BedroomKey = "lobby.bedroom";
    private static readonly Dictionary<uint, uint[]> Starter = new()
    {
        [101] = [10131, 10101, 10122, 10115, 10123],
        [102] = [10204, 10205, 10212, 10226],
        [103] = [], [106] = [], [109] = [], [110] = [], [201] = [], [202] = [20202],
    };

    // Veteran accounts start at lobby level 49 with every level reward taken, so they gain nothing from cleaning again: the rooms and
    // parts this server has always given them stay open. Fresh-start accounts earn them, as on the official server.
    private static readonly Dictionary<uint, uint[]> Veteran = new()
    {
        [101] = [10131, 10101, 10122, 10123, 10115, 10130, 10108, 10125, 10128, 10132, 10124, 10136, 10116, 10153, 10133],
        [102] = [10204, 10205, 10212, 10226, 10231, 10211, 10201, 10206, 10218],
        [103] = [10304, 10302, 10301], [104] = [10401, 10402], [106] = [10601, 10602, 10603, 10607],
        [107] = [10716, 10701, 10702, 10704, 10703], [109] = [], [110] = [], [201] = [], [202] = [20202, 20203],
    };

    internal bool IsVeteran(uint uid) => !(state.Get<bool?>(uid, FreshStartOptions.StateKey) ?? FreshStartOptions.IsFresh(uid));

    private Dictionary<uint, uint[]> Open(uint uid) => IsVeteran(uid) ? Veteran : Starter;

    // Some column names in the generated outfit protocol refer to older builds.
    // The client item id and numeric ambience are (2,16), (2,14) and (4,34).
    internal static uint FurnitureExperience(ITableService tables, int type, uint itemId)
    {
        static uint Lookup<T>(IEnumerable<T> rows, uint id, int itemColumn, int xpColumn) where T : class, IMessage
        {
            var row = rows.FirstOrDefault(r => TableFields.U(r, itemColumn) == id);
            if (row == null) return 0;
            // Some schemas still declare combo field 14 as text. In the current
            // table the varint is retained in the row as an unknown field.
            // Read its exact wire tag and skip string / model names.
            using var input = new CodedInputStream(row.ToByteArray());
            uint tag;
            while ((tag = input.ReadTag()) != 0)
            {
                if (tag == WireFormat.MakeTag(xpColumn, WireFormat.WireType.Varint))
                    return input.ReadUInt32();
                input.SkipLastField();
            }
            return 0;
        }
        return type switch
        {
            161 => Lookup(tables.GetTable<LobbyOutfitData>(), itemId, 2, 16),
            164 => Lookup(tables.GetTable<LobbyOutfitComboData>(), itemId, 2, 14),
            169 => Lookup(tables.GetTable<LobbyFurnitureData>(), itemId, 4, 34),
            _ => 0,
        };
    }

    private HashSet<uint> Rooms(uint uid, HashSet<uint> parts)
    {
        HashSet<uint> rooms = [.. Open(uid).Keys, .. state.Get<List<uint>>(uid, RoomsKey) ?? []];
        // Old installations could save a part without saving its parent room.
        foreach (var row in tables.GetTable<LobbyPartData>())
            if (parts.Contains(TableFields.U(row, 1))) rooms.Add(TableFields.U(row, 2));
        return rooms;
    }

    // A layout saved with the old, fully opened rooms can still name a
    // closed placement. Hide it only in the transmitted copy. Multiple slots
    // can belong to one part, and some normal slots have no unlock condition.
    internal void HideLockedSlots(uint uid, AFHDBEJPOHJ scheme)
    {
        var parts = new HashSet<uint>(state.Get<List<uint>>(uid, PartsKey) ?? []);
        var initial = Open(uid);
        foreach (var row in tables.GetTable<LobbyPartData>())
        {
            uint id = TableFields.U(row, 1);
            uint room = TableFields.U(row, 2);
            if (parts.Contains(id) || (initial.TryGetValue(room, out var open) && open.Contains(id))) continue;
            if (!scheme.PKDLBOBNCBJ.TryGetValue(room, out var placement)) continue;
            foreach (uint slot in row.Furniture)
                placement.PPKDIKDPBIG.Remove(slot);
        }
    }

    public SC_LobbyGetBuildInfo Build(uint uid)
    {
        lock (AccountLock.For(uid))
        {
            var current = progress.Get(uid);
            var result = new SC_LobbyGetBuildInfo
            {
                Level = current.Level, Exp = current.Exp,
                KAFLIJKLBKO = new ABOOLELFBEE { DAAAANLMKAA = state.Get<bool>(uid, LobbyProgressService.NewFloorKey) ? 166u : 35u },
            };
            result.KAFLIJKLBKO.HKCFCDNFCAE.AddRange(state.Get<List<uint>>(uid, BedroomKey) ?? []);
            result.CFOCLIHKKJL.AddRange(current.ClaimedLevels);
            var parts = new HashSet<uint>(state.Get<List<uint>>(uid, PartsKey) ?? []);
            var open = Open(uid);
            foreach (uint room in Rooms(uid, parts))
            {
                var entry = new OICGGHHHFBI();
                if (open.TryGetValue(room, out var initial)) entry.KICFGBGNDGF.AddRange(initial);
                result.CPJOGIOCNMM[room] = entry;
            }
            foreach (var row in tables.GetTable<LobbyPartData>())
            {
                uint id = TableFields.U(row, 1);
                if (!parts.Contains(id)) continue;
                var list = result.CPJOGIOCNMM[TableFields.U(row, 2)].KICFGBGNDGF;
                if (!list.Contains(id)) list.Add(id);
            }
            return result;
        }
    }

    private bool Spend(uint uid, IMessage row, int column, List<IMessage> messages)
    {
        var cost = TableFields.Map(row, column).Where(p => p.Value != 0)
            .ToDictionary(p => p.Key, p => checked((int)p.Value));
        return cost.Count == 0 || costs.Spend(uid, cost, messages);
    }

    private void Pay(uint uid, IMessage row, int column, uint experience, List<IMessage> messages)
    {
        if (experience > 0)
        {
            var drop = new SC_DropCollect();
            drop.Drops.Add(new UserDropCache { ItemId = ILobbyProgressService.ExpItem, ItemNum = experience });
            messages.Insert(0, drop);
            progress.AddExperience(uid, experience, messages);
        }
        foreach (var (id, count) in TableFields.Map(row, column))
            if (id > 0 && count > 0)
                rewards.Grant(uid, id, checked((int)count), messages);
    }

    public HNINDAOJCKP UnlockPart(uint uid, uint id, long now, List<IMessage> messages)
    {
        lock (AccountLock.For(uid))
        {
            var row = tables.GetTable<LobbyPartData>().FirstOrDefault(r => TableFields.U(r, 1) == id);
            if (row is null) return HNINDAOJCKP.LobbyPartLocked;
            uint room = TableFields.U(row, 2);
            HashSet<uint> parts = new(state.Get<List<uint>>(uid, PartsKey) ?? []);
            if ((Open(uid).TryGetValue(room, out var defaults) && defaults.Contains(id)) || parts.Contains(id))
                return HNINDAOJCKP.LobbyPartAlreadyUnlocked;
            if (!Rooms(uid, parts).Contains(room) || progress.Get(uid).Level < TableFields.U(row, 5))
                return HNINDAOJCKP.LobbyPartLocked;
            if (!Spend(uid, row, 6, messages)) return HNINDAOJCKP.ItemNotEnough;
            parts.Add(id);
            state.Set(uid, PartsKey, parts.Order().ToList());
            messages.Insert(0, new SC_LobbyUnlockPart { EGINIIGDCBO = id });
            // The daily heat cap must not suppress construction experience.
            messages.AddRange(heat.Add(uid, 99016, now));
            Pay(uid, row, 12, TableFields.U(row, 8), messages);
            return HNINDAOJCKP.None;
        }
    }

    public HNINDAOJCKP UnlockRoom(uint uid, uint id, long now, List<IMessage> messages)
    {
        lock (AccountLock.For(uid))
        {
            var row = tables.GetTable<LobbyRoomData>().FirstOrDefault(r => TableFields.U(r, 1) == id);
            if (row is null) return HNINDAOJCKP.LobbyRoomLocked;
            if (Rooms(uid, new(state.Get<List<uint>>(uid, PartsKey) ?? [])).Contains(id))
                return HNINDAOJCKP.LobbyRoomAlreadyUnlocked;
            if (progress.Get(uid).Level < TableFields.U(row, 20)) return HNINDAOJCKP.LobbyRoomLocked;
            if (!Spend(uid, row, 21, messages)) return HNINDAOJCKP.ItemNotEnough;
            List<uint> rooms = [.. state.Get<List<uint>>(uid, RoomsKey) ?? [], id];
            state.Set(uid, RoomsKey, rooms);
            messages.Insert(0, new SC_LobbyUnlockRoom { IAAPPCGFLMD = id, Info = new OICGGHHHFBI() });
            // Room construction and furniture clearing have distinct heat sources.
            messages.AddRange(heat.Add(uid, 99015, now));
            return HNINDAOJCKP.None;
        }
    }

    public HNINDAOJCKP Rebuild(uint uid, uint id, List<IMessage> messages)
    {
        lock (AccountLock.For(uid))
        {
            var row = tables.GetTable<LobbyBedroomUnlockData>().FirstOrDefault(r => TableFields.U(r, 1) == id);
            if (row is null) return HNINDAOJCKP.LobbyBedroomPreConditionNotFinish;
            var done = new List<uint>(state.Get<List<uint>>(uid, BedroomKey) ?? []);
            if (done.Contains(id)) return HNINDAOJCKP.LobbyBedroomUnlockRepeat;
            if (TableFields.List(row, 5).Any(need => need != 0 && !done.Contains(need)))
                return HNINDAOJCKP.LobbyBedroomPreConditionNotFinish;
            if (!Spend(uid, row, 7, messages)) return HNINDAOJCKP.ItemNotEnough;
            done.Add(id);
            state.Set(uid, BedroomKey, done);
            messages.Insert(0, new SC_LobbyBedRoomRebuildUnlock { FKDDKKFIKCA = id });
            Pay(uid, row, 9, TableFields.U(row, 14), messages);
            return HNINDAOJCKP.None;
        }
    }
}
