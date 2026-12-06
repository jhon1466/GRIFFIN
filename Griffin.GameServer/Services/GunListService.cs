using Griffin.Common.Proto;
using Griffin.Database.Entities;
using Griffin.GameServer.Extensions;
using Griffin.GameServer.Handlers;

namespace Griffin.GameServer.Services
{
    /// <summary>
    /// The full character list (SC_Guns) as the client needs it. The client REPLACES its whole list with every SC_Guns it receives, so every
    /// sender must build the same complete one: the bare <c>ToProtoGunCharacter()</c> list sent by "/inventory addall" and by the GM level change
    /// lost, for EVERY doll, the slots of its core plugins, its cooking stats, its affinity keys and its costume parts until the next login (the
    /// core and the dormitory then read the dolls wrong, A-291).
    /// </summary>
    public interface IGunListService : IGameService
    {
        SC_Guns Build(uint uid);
    }

    public sealed class GunListService(IInventoryService inventoryService, IAccountStateService accountState, ILobbyCookingService cooking) : IGunListService
    {
        public const string PartsStateKey = "costume.parts";
        public const string SelectedStateKey = "gun.selected";

        public static string PartsKey(uint costume, BAGPCFGACEF.Types.GCBADMLINMA place) => $"{costume}:{(int)place}";

        public static Dictionary<string, uint> SavedParts(IAccountStateService state, uint uid) => state.Get<Dictionary<string, uint>>(uid, PartsStateKey) ?? [];

        public static Dictionary<uint, uint> SelectedForms(IAccountStateService state, uint uid) => state.Get<Dictionary<uint, uint>>(uid, SelectedStateKey) ?? [];

        public SC_Guns Build(uint uid)
        {
            SC_Guns list = new();
            Dictionary<string, uint> savedParts = SavedParts(accountState, uid);
            foreach (GunEntity gun in inventoryService.GetPlayerInventory<GunEntity>(uid))
            {
                Gun reported = gun.ToProtoGunCharacter(RemouldingPlugins.SlotsOf(accountState, uid, gun.GunId), cooking.FoodBytes(uid, gun.GunId));
                LoveKeySlots.Slots loveKeys = LoveKeySlots.Of(accountState, uid, gun.GunId);
                reported.INKGHGACOKA.AddRange(TalentKeySlots.ForClient(gun.GunId, loveKeys.Stc, 18));
                reported.HMKBFECHGJD.AddRange(TalentKeySlots.ForClient(gun.GunId, loveKeys.Uid, 18));
                // the parts saved for the costume the character wears win over the copy kept in the character row (A-103)
                if (savedParts.TryGetValue(PartsKey(reported.Costume, BAGPCFGACEF.Types.GCBADMLINMA.Barrack), out uint savedBarrack))
                    reported.CostumeParts = savedBarrack;
                list.Guns.Add(reported);
            }

            // field 2 = the Barrack parts of every costume (A-104)
            foreach ((string key, uint parts) in savedParts)
            {
                string[] pieces = key.Split(':');
                if (pieces.Length == 2 && uint.TryParse(pieces[0], out uint costume) && pieces[1] == ((int)BAGPCFGACEF.Types.GCBADMLINMA.Barrack).ToString())
                    list.GDJOKNOBNBM[costume] = parts;
            }

            // field 4 = the form on show of each transformable character
            foreach ((uint gunId, uint form) in SelectedForms(accountState, uid).Where(p => p.Value != 0))
                list.EBNELAOPLIE[gunId] = form;

            return list;
        }
    }
}
