using Griffin.Common.Table;

namespace Griffin.GameServer.Services
{
    /// <summary>
    /// Which dolls can wear an outfit. An outfit belongs to ClothesData column 21, but variants share outfits with their base doll: ClothesData
    /// column 40 lists every doll that can wear it (1100901 -> [1009, 1084]) and GunData column 39 lists the outfits of a doll. Checking only
    /// column 21 refused Colphne: Doppelgänger in Colphne's outfits with error 10114 in the lounge (A-286).
    /// </summary>
    public static class CostumeFit
    {
        public static bool Fits(ITableService tables, ClothesData clothes, uint gunId) =>
            gunId != 0 && (TableFields.U(clothes, 21) == gunId
                || TableFields.List(clothes, 40).Contains(gunId)
                || tables.GetTable<GunData>().FirstOrDefault(gun => gun.Id == gunId) is { } gun && TableFields.List(gun, 39).Contains(clothes.Id));

        public static bool Fits(ITableService tables, uint costumeId, uint gunId) =>
            tables.GetTable<ClothesData>().FirstOrDefault(clothes => clothes.Id == costumeId) is { } clothes && Fits(tables, clothes, gunId);
    }
}
