using System.Text.Json;
using Griffin.Common.Networking;
using Griffin.Common.Proto;
using Griffin.Common.Table;
using Griffin.Database.Entities;
using Griffin.GameServer.Services;

namespace Griffin.GameServer.Services
{
    /// <summary>
    /// The complete collection index (SC_Index) as the login sends it. The client replaces its index with every SC_Index it receives, so every
    /// sender must build this same one: "/inventory addall" sent a partial index (a few types) and the avatars, frames, titles, name cards,
    /// themes and wallpapers it had just given never showed until the next login, while the other collections it left out were wiped (A-292).
    /// </summary>
    public interface IIndexListService : IGameService
    {
        SC_Index Build(uint accountUid);
    }

    public sealed class IndexListService(IInventoryService inventoryService, ITableService tableService, IAccountStateService accountState) : IIndexListService
    {
        /// <summary>Index types whose value is "already seen" (official capture): avatars, badges, titles, frames, name cards, themes.</summary>
        public static readonly uint[] SeenFlagTypes = [12, 36, 37, 39, 40, 41];

        public SC_Index Build(uint accountUid)
        {
            // Older banner code only sent SC_AddIndex for a granted outfit and did not
            // persist CostumeEntity. Backfill outfits already applied to owned characters
            // before rebuilding index 13, so the collection UI agrees with the saved gear.
            HashSet<uint> ownedCostumes = inventoryService.GetPlayerInventory<CostumeEntity>(accountUid)
                .Select(costume => costume.CostumeId)
                .ToHashSet();
            HashSet<uint> clothesIds = tableService.GetTable<ClothesData>()
                .Select(clothes => clothes.Id)
                .ToHashSet();

            void OwnCostume(uint costumeId)
            {
                if (clothesIds.Contains(costumeId) && ownedCostumes.Add(costumeId))
                    inventoryService.Add(accountUid, new CostumeEntity { CostumeId = costumeId });
            }

            // outfit items bought before they unlocked anything (ItemData type 13, column 18 = the outfit) give their outfit now (A-204)
            ItemEntity[] playerItems = inventoryService.GetPlayerInventory<ItemEntity>(accountUid);
            Dictionary<uint, ItemData> itemRows = tableService.GetTable<ItemData>().Where(row => row.Type == RewardService.CostumeItemType).ToDictionary(row => row.Id);
            foreach (ItemEntity item in playerItems)
            {
                OwnCostume(item.ItemId);
                if (itemRows.TryGetValue(item.ItemId, out ItemData? outfitItem) && RewardService.CostumeOfItem(tableService, outfitItem) is { } outfit)
                    OwnCostume(outfit);
            }

            foreach (GunEntity gun in inventoryService.GetPlayerInventory<GunEntity>(accountUid))
                OwnCostume(gun.CostumeId);

            // These outfits live in account-state preferences rather than GunEntity: the
            // lobby adjutant, placed lobby characters, and dorm models each save separately.
            if (PreferenceResponder.Recall<CS_AdjutantSet>(accountState, accountUid, "AdjutantSet") is { } adjutant)
                OwnCostume(adjutant.CostumeId);

            foreach (uint costumeId in accountState.Get<Dictionary<uint, uint>>(accountUid, "dorm.costumes")?.Values ?? Enumerable.Empty<uint>())
                OwnCostume(costumeId);

            if (accountState.Get<Dictionary<uint, JsonElement>>(accountUid, "lobby.guns") is { } lobbyGuns)
                foreach (JsonElement placement in lobbyGuns.Values)
                    OwnCostume(Handlers.IndexHandler.ReadCostumeId(placement));

            if (accountState.Get<List<JsonElement>>(accountUid, "lobby.guns.roster") is { } lobbyRoster)
                foreach (JsonElement placement in lobbyRoster)
                    OwnCostume(Handlers.IndexHandler.ReadCostumeId(placement));

            // the avatar, frame and couple story of every outfit owned before they came with it (gashapon, GM Tools): added once (R-127)
            Dictionary<uint, ItemEntity> itemsById = playerItems.GroupBy(item => item.ItemId).ToDictionary(g => g.Key, g => g.First());
            List<ItemEntity> addedGifts = [];
            Dictionary<uint, ItemData>? allItemsById = null;
            foreach ((uint costumeId, List<uint> gifts) in RewardService.OutfitGifts(tableService))
                if (ownedCostumes.Contains(costumeId))
                    foreach (uint gift in gifts)
                        if (!itemsById.TryGetValue(gift, out ItemEntity? existing) || existing.Count <= 0)
                        {
                            allItemsById ??= tableService.GetTable<ItemData>().GroupBy(row => row.Id).ToDictionary(g => g.Key, g => g.First());
                            if (!allItemsById.TryGetValue(gift, out ItemData? giftRow))
                                continue;
                            // ItemService.AddItem safely merges into an existing Count == 0 row instead of tripping unique-index 23505
                            ItemEntity added = new() { ItemId = gift, Type = giftRow.Type, Count = 1 };
                            inventoryService.Add(accountUid, added);
                            if (existing is not null)
                                existing.Count = Math.Max(1, existing.Count);
                            else
                            {
                                itemsById[gift] = added;
                                addedGifts.Add(added);
                            }
                        }
            if (addedGifts.Count > 0)
                playerItems = [.. playerItems, .. addedGifts];

            HashSet<uint> knownWeaponSkins = tableService.GetTable<WeaponSkinData>()
                .Select(skin => skin.Id)
                .ToHashSet();
            HashSet<uint> ownedWeaponSkins = inventoryService.GetPlayerInventory<WeaponSkinEntity>(accountUid)
                .Select(skin => skin.WeaponSkinId)
                .ToHashSet();
            foreach (ItemEntity item in playerItems)
            {
                if (knownWeaponSkins.Contains(item.ItemId) && ownedWeaponSkins.Add(item.ItemId))
                    inventoryService.Add(accountUid, new WeaponSkinEntity { WeaponSkinId = item.ItemId });
            }

            foreach (WeaponEntity weapon in inventoryService.GetPlayerInventory<WeaponEntity>(accountUid))
            {
                uint skinId = weapon.EquippedSkinId;
                if (skinId != 0 && knownWeaponSkins.Contains(skinId) && ownedWeaponSkins.Add(skinId))
                    inventoryService.Add(accountUid, new WeaponSkinEntity { WeaponSkinId = skinId });
            }

            SC_Index scIndex = new SC_Index
            {
                Indices =
                {
                    {
                        10u,
                        new Griffin.Common.Proto.Index
                        {
                            Type = 10,
                            Details =
                            {
                                { 1001u, false },
                                { 1008u, false },
                                { 1009u, false },
                                { 1013u, false },
                                { 1015u, false },
                                { 1017u, false },
                                { 1021u, false },
                                { 1022u, false },
                                { 1023u, false },
                                { 1024u, false },
                                { 1025u, false },
                                { 1026u, false },
                                { 1027u, false },
                                { 1029u, false },
                                { 1032u, false },
                                { 1033u, false },
                                { 1034u, false },
                                { 1035u, false },
                                { 1036u, false },
                                { 1038u, false },
                                { 1039u, false },
                                { 1040u, false },
                                { 1042u, false },
                                { 1043u, false },
                                { 1044u, false },
                                { 1045u, false },
                                { 1047u, false },
                                { 1048u, false },
                                { 1049u, false },
                                { 1050u, false },
                                { 1051u, false },
                                { 1052u, false },
                                { 1053u, false },
                                { 1054u, false },
                                { 1055u, false },
                                { 1056u, false },
                                { 1057u, false },
                                { 1058u, false },
                                { 1059u, false },
                                { 1060u, false },
                                { 1061u, false },
                                { 1062u, false },
                                { 1063u, false },
                                { 1064u, false },
                                { 1065u, false },
                                { 1066u, false },
                                { 1068u, false },
                                { 1069u, false },
                                { 1070u, false },
                                { 1071u, false },
                                { 1072u, false },
                                { 1073u, false },
                                { 1074u, false },
                                { 1076u, false },
                                { 1077u, false },
                            },
                        }
                    },
                    {
                        12u,
                        new Griffin.Common.Proto.Index
                        {
                            Type = 12,
                            Details =
                            {
                                { 21000u, true },
                                { 21001u, true },
                                { 21002u, true },
                                { 21003u, true },
                                { 21004u, true },
                                { 21005u, true },
                                { 21008u, true },
                                { 21009u, true },
                                { 21010u, true },
                                { 21011u, true },
                                { 21012u, true },
                                { 21014u, true },
                                { 21015u, true },
                                { 21025u, true },
                                { 21026u, true },
                                { 21027u, true },
                                { 21028u, true },
                                { 21029u, true },
                                { 21030u, true },
                                { 21031u, true },
                                { 21032u, true },
                                { 21033u, true },
                                { 21034u, true },
                                { 21035u, true },
                                { 21036u, true },
                                { 21038u, true },
                                { 21039u, true },
                                { 21040u, true },
                                { 21041u, true },
                                { 21042u, true },
                                { 21045u, true },
                                { 21053u, true },
                                { 21054u, true },
                                { 21055u, true },
                                { 21056u, true },
                                { 21057u, true },
                                { 21058u, true },
                                { 21060u, true },
                                { 21061u, true },
                                { 21063u, true },
                                { 21064u, true },
                                { 21065u, true },
                                { 21066u, true },
                                { 21068u, true },
                                { 21069u, true },
                                { 21070u, true },
                                { 21071u, true },
                                { 21072u, true },
                                { 21073u, true },
                                { 21077u, true },
                                { 21080u, true },
                                { 21086u, true },
                                { 21087u, true },
                                { 21088u, true },
                                { 21089u, true },
                                { 21090u, true },
                                { 21091u, true },
                                { 21092u, true },
                                { 21093u, true },
                                { 21094u, true },
                                { 21095u, true },
                                { 21096u, true },
                                { 21097u, true },
                                { 21098u, true },
                                { 21099u, true },
                                { 21100u, true },
                                { 21102u, true },
                                { 21103u, true },
                                { 21104u, true },
                                { 21105u, true },
                                { 21106u, true },
                                { 21110u, true },
                                { 21111u, true },
                                { 21156u, true },
                                { 21157u, true },
                                { 21158u, true },
                                { 21160u, true },
                                { 21162u, true },
                                { 21165u, true },
                                { 21166u, true },
                                { 21167u, true },
                                { 21168u, true },
                                { 21169u, true },
                                { 21173u, true },
                                { 21174u, true },
                                { 21175u, true },
                                { 21177u, true },
                                { 21178u, true },
                                { 21179u, true },
                                { 21181u, true },
                                { 21182u, true },
                                { 21185u, true },
                                { 21187u, true },
                                { 21188u, true },
                                { 21191u, true },
                                { 21192u, true },
                                { 21193u, true },
                                { 21197u, true },
                                { 21198u, true },
                                { 21200u, true },
                                { 21201u, true },
                                { 21202u, true },
                                { 21204u, true },
                                { 21205u, true },
                                { 21206u, true },
                                { 21207u, true },
                                { 21208u, true },
                                { 21210u, true },
                                { 21213u, true },
                                { 21214u, true },
                                { 21215u, true },
                                { 21216u, true },
                                { 21227u, true },
                                { 21228u, true },
                                { 21233u, true },
                                { 21234u, true },
                                { 21243u, true },
                                { 21244u, true },
                                { 21248u, true },
                                { 21249u, true },
                                { 21251u, true },
                                { 21252u, true },
                                { 21256u, true },
                                { 21260u, true },
                                { 21263u, true },
                                { 21264u, true },
                                { 21265u, true },
                                { 21266u, true },
                                { 21501u, true },
                                { 21502u, true },
                                { 21503u, true },
                                { 21504u, true },
                                { 21506u, true },
                                { 21507u, true },
                                { 21901u, true },
                                { 21902u, true },
                                { 21999u, true },
                            },
                        }
                    },
                    {
                        13u,
                        new Griffin.Common.Proto.Index
                        {
                            Type = 13,
                            Details =
                            {
 
                            },
                        }
                    },
                    {
                        14u,
                        new Griffin.Common.Proto.Index
                        {
                            Type = 14,
                            Details = { },
                        }
                    },
                    {
                        20u,
                        new Griffin.Common.Proto.Index
                        {
                            Type = 20,
                            Details =
                            {
                                { 11009u, false },
                                { 11010u, false },
                                { 11014u, false },
                                { 11015u, false },
                                { 11016u, false },
                                { 11017u, false },
                                { 11020u, false },
                                { 11021u, false },
                                { 11022u, false },
                                { 11023u, false },
                                { 11024u, false },
                                { 11026u, false },
                                { 11030u, false },
                                { 11031u, false },
                                { 11036u, false },
                                { 11037u, false },
                                { 11038u, false },
                                { 11039u, false },
                                { 11040u, false },
                                { 11042u, false },
                                { 11043u, false },
                                { 11044u, false },
                                { 11045u, false },
                                { 11046u, false },
                                { 11047u, false },
                                { 11048u, false },
                                { 11049u, false },
                                { 11051u, false },
                            },
                        }
                    },
                    {
                        21u,
                        new Griffin.Common.Proto.Index
                        {
                            Type = 21,
                            Details =
                            {
 
                            },
                        }
                    },
                    {
                        30u,
                        new Griffin.Common.Proto.Index
                        {
                            Type = 30,
                            Details =
                            {
                            },
                        }
                    },
                    {
                        36u,
                        new Griffin.Common.Proto.Index
                        {
                            Type = 36,
                            Details =
                            {
                                { 22001u, true },
                                { 22002u, false },
                                { 22019u, false },
                                { 22020u, false },
                                { 22022u, false },
                                { 22023u, false },
                            },
                        }
                    },
                    {
                        37u,
                        new Griffin.Common.Proto.Index
                        {
                            Type = 37,
                            Details =
                            {
                                { 23001u, true },
                                { 23012u, true },
                                { 23014u, true },
                                { 23015u, true },
                                { 23019u, true },
                                { 23020u, true },
                                { 23021u, true },
                                { 23022u, true },
                                { 23023u, true },
                                { 23024u, true },
                                { 23039u, true },
                                { 23040u, true },
                                { 23041u, true },
                                { 23043u, true },
                                { 23044u, true },
                                { 23045u, true },
                                { 23053u, true },
                                { 23054u, true },
                                { 23056u, true },
                                { 23057u, true },
                                { 23059u, true },
                                { 23060u, true },
                                { 23061u, true },
                                { 23062u, true },
                                { 23064u, true },
                                { 23065u, true },
                                { 23066u, true },
                                { 23067u, true },
                                { 23068u, true },
                                { 23069u, true },
                                { 23074u, true },
                                { 23075u, true },
                                { 23076u, true },
                                { 23077u, true },
                                { 23078u, true },
                                { 23079u, true },
                                { 23080u, true },
                                { 23081u, true },
                                { 23082u, true },
                                { 23083u, true },
                                { 23085u, true },
                                { 23086u, true },
                                { 23087u, true },
                                { 23089u, true },
                                { 23090u, true },
                                { 23091u, true },
                                { 23092u, true },
                                { 23093u, true },
                                { 23141u, true },
                                { 23143u, true },
                                { 23144u, true },
                                { 23145u, true },
                                { 23146u, true },
                                { 23147u, true },
                                { 23158u, true },
                                { 23160u, true },
                                { 23163u, true },
                                { 23164u, true },
                                { 23165u, true },
                                { 23166u, true },
                                { 23167u, true },
                                { 23169u, true },
                                { 23171u, true },
                                { 23173u, true },
                                { 23174u, true },
                                { 23175u, true },
                                { 23176u, true },
                                { 23177u, true },
                                { 23178u, true },
                                { 23179u, true },
                                { 23180u, true },
                                { 23200u, true },
                                { 23202u, true },
                                { 23204u, true },
                                { 23206u, true },
                                { 23208u, true },
                                { 23400u, true },
                                { 23401u, true },
                                { 23402u, true },
                                { 23403u, true },
                                { 23405u, true },
                                { 23406u, true },
                                { 23407u, true },
                                { 25000u, true },
                                { 231204u, true },
                                { 232306u, true },
                            },
                        }
                    },
                    {
                        39u,
                        new Griffin.Common.Proto.Index
                        {
                            Type = 39,
                            Details =
                            {
                                { 24001u, true },
                                { 24032u, true },
                                { 24056u, true },
                                { 24057u, true },
                                { 24061u, true },
                                { 24063u, true },
                                { 24108u, true },
                                { 24109u, true },
                                { 24110u, true },
                                { 24111u, true },
                                { 24112u, true },
                                { 24113u, true },
                                { 24115u, true },
                                { 24129u, true },
                                { 24130u, true },
                                { 24131u, true },
                                { 24132u, true },
                                { 24133u, true },
                                { 24136u, true },
                                { 24139u, true },
                                { 24140u, true },
                                { 24141u, true },
                                { 24142u, true },
                                { 24143u, true },
                                { 24148u, true },
                                { 24149u, true },
                                { 24150u, true },
                                { 24151u, true },
                                { 24152u, true },
                                { 24153u, true },
                                { 24154u, true },
                                { 24159u, true },
                                { 24160u, true },
                                { 24161u, true },
                                { 24162u, true },
                                { 24163u, true },
                                { 24164u, true },
                                { 24166u, true },
                                { 24169u, true },
                                { 24170u, true },
                                { 24171u, true },
                                { 24172u, true },
                                { 24176u, true },
                                { 24178u, true },
                                { 24179u, true },
                                { 24184u, true },
                                { 24186u, true },
                                { 24190u, true },
                                { 24193u, true },
                                { 24194u, true },
                                { 24195u, true },
                                { 24200u, true },
                                { 24201u, true },
                                { 24202u, true },
                                { 24203u, true },
                                { 24204u, true },
                                { 24205u, true },
                            },
                        }
                    },
                    {
                        40u,
                        new Griffin.Common.Proto.Index
                        {
                            Type = 40,
                            Details =
                            {
                                { 25001u, true },
                                // { 25009u, true },
                                // { 25016u, false },
                                // { 25021u, true },
                            },
                        }
                    },
                    {
                        60u,
                        new Griffin.Common.Proto.Index
                        {
                            Type = 60,
                            Details =
                            {
 
                            },
                        }
                    },
                    {
                        61u,
                        new Griffin.Common.Proto.Index
                        {
                            Type = 61,
                            Details =
                            {
 
                            },
                        }
                    },
                    {
                        133u,
                        new Griffin.Common.Proto.Index
                        {
                            Type = 133,
                            Details =
                            {
                                { 1335001u, false },
                                //{ 1335002u, false },
                                { 1335101u, false },
                            },
                        }
                    },
                    {
                        162u, // special char cgs
                        new Griffin.Common.Proto.Index
                        {
                            Type = 162,
                            Details = { },
                        }
                    },
                    {
                        171u,
                        new Griffin.Common.Proto.Index
                        {
                            Type = 171,
                            Details =
                            {
                                { 1600001u, false },
                                { 1600002u, false },
                            },
                        }
                    },
                    {
                        181u,
                        new Griffin.Common.Proto.Index
                        {
                            Type = 181,
                            Details =
                            {
                                { 1581008u, false },
                                { 1581009u, false },
                            },
                        }
                    },
                    {
                        201u,
                        new Griffin.Common.Proto.Index
                        {
                            Type = 201,
                            Details =
                            {
                                { 1002u, false },
                                { 2001u, false },
                                { 2002u, false },
                            },
                        }
                    },
                },
                IndicesInfo =
                {
                    {
                        36u,
                        new IndexInfo
                        {
                            Details =
                            {
                                { 22001u, 1703592104 },
                                { 22002u, 1728668611 },
                                { 22019u, 1737270231 },
                                { 22020u, 1736063989 },
                                { 22022u, 1737956678 },
                                { 22023u, 1731480838 },
                            },
                        }
                    },
                    {
                        37u,
                        new IndexInfo
                        {
                            Details =
                            {
                                { 23001u, 1703592104 },
                                { 23012u, 1703900704 },
                                { 23014u, 1703900704 },
                                { 23015u, 1704824955 },
                                { 23019u, 1703901382 },
                            },
                        }
                    },
                },
            };

            // Doll index (type 10): the hardcoded list predates newer dolls, so register every owned doll (otherwise new characters
            // stay "未登记"). Value = "new, not yet seen" (the client sets true on SC_AddIndex and clears it when viewed), so owned entries go as false.
            // A doll obtained for the first time arrives through SC_AddIndex and stays new until the player looks at it.
            IReadOnlySet<ulong> read = Handlers.IndexHandler.ReadSet(accountState, accountUid);
            foreach (GunEntity gun in inventoryService.GetPlayerInventory<GunEntity>(accountUid))
            {
                if (gun.GunId != 0)
                    scIndex.Indices[10].Details[gun.GunId] = false;
            }

            // Weapon index (type 20): same problem, the hardcoded list is a handful of old weapons; register every owned one.
            foreach (WeaponEntity weapon in inventoryService.GetPlayerInventory<WeaponEntity>(accountUid))
            {
                if (weapon.WeaponId != 0)
                    scIndex.Indices[20].Details[weapon.WeaponId] = false;
            }

            // Entries the player already opened in the index are no longer new (non-profile types where false = already seen).
            foreach (Griffin.Common.Proto.Index index in scIndex.Indices.Values)
            {
                if (SeenFlagTypes.Contains(index.Type))
                    continue;
                foreach (uint id in index.Details.Keys.ToList())
                    if (read.Contains(Handlers.IndexHandler.Key(index.Type, id)))
                        index.Details[id] = false;
            }

            foreach (CostumeEntity costume in inventoryService.GetPlayerInventory<CostumeEntity>(accountUid))
            {
                scIndex.Indices[13].Details[costume.CostumeId] = true;
                // the parts included with an owned outfit (vehicle, effects...) are unlocked with it, also for outfits owned before A-285
                foreach (uint part in RewardService.IncludedParts(tableService, costume.CostumeId))
                    scIndex.Indices[14].Details.TryAdd(part, false);
            }

            foreach (CostumePartEntity costumePart in inventoryService.GetPlayerInventory<CostumePartEntity>(accountUid))
            {
                scIndex.Indices[14].Details[costumePart.CostumePartId] = false;
            }

            foreach (BackgroundEntity background in inventoryService.GetPlayerInventory<BackgroundEntity>(accountUid))
            {
                // false = already seen. Sent as true (new), every command background that "/inventory addall" grants made the client open the
                // command room at login to show it, release it, and leave the lobby without its doll (A-294); the official index has none new.
                scIndex.Indices[30].Details[background.BackgroundId] = false;
            }

            foreach (WeaponModEntity weaponMod in inventoryService.GetPlayerInventory<WeaponModEntity>(accountUid))
            {
                // Multiple owned copies of a mod share the same catalogue ID.
                scIndex.Indices[21].Details[weaponMod.WeaponModId] = true;
            }

            foreach (WeaponSkinEntity weaponSkin in inventoryService.GetPlayerInventory<WeaponSkinEntity>(accountUid))
            {
                scIndex.Indices[60].Details[weaponSkin.WeaponSkinId] = true;
            }

            foreach (WeaponModSkinEntity weaponModSkin in inventoryService.GetPlayerInventory<WeaponModSkinEntity>(accountUid))
            {
                scIndex.Indices[61].Details[weaponModSkin.WeaponModSkinId] = true;
            }

            // a costume part bought before the parts were registered sits in the bag as an item of type 14: the client only lets the part be worn
            // when it is in collection index 14 (A-232)
            foreach (ItemEntity item in playerItems)
                if (item.Type == RewardService.CostumePartItemType && item.Count > 0)
                    scIndex.Indices[14].Details.TryAdd(item.ItemId, false);

            // Collection items kept in the bag (avatars, titles, portrait frames, badges...: RewardService.CollectionItemTypes) belong to the index of
            // their type; the hardcoded lists above only hold the starting ones, so a frame or title earned in game stayed locked (A-280).
            // Accessory / weapon skins that an older server put in the bag as plain items (type 61 / 60) are registered the same way.
            HashSet<uint> modSkinIds = tableService.GetTable<WeaponModSkinData>().Select(row => row.Id).ToHashSet();
            HashSet<uint> weaponSkinIds = tableService.GetTable<WeaponSkinData>().Select(row => row.Id).ToHashSet();
            // Fresh-start mode: the hardcoded starting collections are the endgame account's; a new account only owns the default avatar,
            // badge, frame and title (what it earns is added from the bag below) and no Nemesis transform chip (index 181) or 201 entries.
            if (FreshStartOptions.IsEnabled)
            {
                foreach ((uint type, uint defaultId) in new (uint, uint)[] { (12, 21999), (36, 22001), (39, 24001), (40, 25001), (37, 23001) })
                    if (scIndex.Indices.TryGetValue(type, out Griffin.Common.Proto.Index? index))
                    {
                        index.Details.Clear();
                        index.Details[defaultId] = true;
                    }
                foreach (uint type in new uint[] { 181, 201 })
                    if (scIndex.Indices.TryGetValue(type, out Griffin.Common.Proto.Index? index))
                        index.Details.Clear();
            }
            foreach (ItemEntity item in playerItems)
            {
                if (item.Count <= 0)
                    continue;

                uint type = item.Type switch
                {
                    _ when RewardService.IsCollectionItemType(item.Type) => (uint)item.Type,
                    RewardService.WeaponModSkinItemType when modSkinIds.Contains(item.ItemId) => (uint)RewardService.WeaponModSkinItemType,
                    60 when weaponSkinIds.Contains(item.ItemId) => 60u,
                    _ => 0u,
                };
                if (type == 0)
                    continue;

                if (!scIndex.Indices.TryGetValue(type, out Griffin.Common.Proto.Index? collection))
                    scIndex.Indices[type] = collection = new Griffin.Common.Proto.Index { Type = type };
                collection.Details.TryAdd(item.ItemId, type is 60 or 61);
            }

            // In the profile collections the value means "already seen", the other way round from the dolls: the official server sends every owned
            // avatar, title, frame, name card and theme as true. Sent as false, the client took them all as new and, on every visit to the profile
            // editor, marked each one as read with its own request (thousands after "/inventory addall"): the screen froze (A-293).
            foreach (uint type in SeenFlagTypes)
                if (scIndex.Indices.TryGetValue(type, out Griffin.Common.Proto.Index? seen))
                    foreach (uint id in seen.Details.Keys.ToList())
                        seen.Details[id] = true;

            return scIndex;
        }
    }
}
