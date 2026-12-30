using System.Runtime.CompilerServices;
using Griffin.Common.Networking;
using Griffin.Common.Proto;
using Griffin.Common.Table;
using Griffin.Common.Protocol;
using Griffin.Database.Entities;
using Griffin.Database.Repositories;
using Griffin.GameServer.Extensions;
using Griffin.GameServer.Services;
using static Griffin.Common.Proto.DarkZoneBuff.Types;

namespace Griffin.GameServer.Handlers
{
    public sealed class GunWeaponHandler(
        IInventoryService inventoryService,
        IWeaponRepository weaponRepository,
        IWeaponProgressService progress,
        IWeaponModService weaponMods,
        IModProgressService modProgress,
        IAccountStateService accountState,
        ITableService tableService,
        IItemUseService itemUse) : GunWeaponHandlerBase
    {
        private const uint GoldItem = 2;

        /// <summary>
        /// The only way the 4.0.5136 client levels a mod up (<c>CS_GunWeaponModLvUp</c> is never sent): fodder (mods in <c>materials</c>, upgrade items in
        /// <c>items</c>) raises the level as before and <c>FKBCLPBCILC</c> = N amplifies N affixes of a mod at its last level (A-78): it costs N times the
        /// amplification item and gold, rolls a polarity for N affixes, keeps a backup so that the player can redo or confirm it (<c>CS_WeaponModPolarityRollBack</c>)
        /// and answers with the mod after the level push.
        /// </summary>
        public override void HandleGunWeaponModPolarization(CS_GunWeaponModPolarization request, Connection connection)
        {
            if (connection.Account is null)
                return;

            uint uid = connection.Account.Uid;
            lock (AccountLock.For(uid))
            {
                WeaponModEntity? mod = inventoryService.GetPlayerInventory<WeaponModEntity>(uid).FirstOrDefault(m => m.Id == request.Id);
                if (mod is null)
                {
                    connection.Refuse(MsgId.MsgCsGunWeaponModPolarization, HNINDAOJCKP.GunWeaponModNotFound);
                    return;
                }

                void Refuse(HNINDAOJCKP error) => connection.Refuse(MsgId.MsgCsGunWeaponModPolarization, error);
                uint n = request.FKBCLPBCILC;
                uint rank = ModPolarity.Rank(tableService, mod.WeaponModId);
                if (!ModPolarity.CanPolarize(tableService, mod.WeaponModId))
                {
                    Refuse(HNINDAOJCKP.ThisRankModHaveNotPolarityItem);
                    return;
                }

                int affixCount = ModPolarity.AffixCount(mod.Field7);
                if (n > affixCount || affixCount == 0)
                {
                    Refuse(HNINDAOJCKP.ClientInputInvalid);
                    return;
                }

                // The panel's button "精调" (client screenshot: material 5000/5000, gold 20000): the fodder has to reach 1500 (rank 4) or 5000 (rank 5) experience, which costs
                // 3000 / 20000 gold (the community wiki: military 1500 + 3000, precision 5000 + 20000); N extra amplification items (N x 131002 + N x 8000 gold) are optional
                long need = rank >= 5 ? 5000 : 1500;
                long gold = rank >= 5 ? 20000 : 3000;
                (uint item, uint count) = ModPolarity.AmplifyItem(tableService);
                Dictionary<uint, int> extra = new() { [GoldItem] = (int)(gold + ModPolarity.AmplifyGold(tableService) * n) };
                if (n > 0)
                    extra[item] = (int)(count * n);
                List<Google.Protobuf.IMessage> messages = [];
                if (!modProgress.ConsumeFodder(uid, mod.Id, request.Materials, request.Items.ToDictionary(p => p.Key, p => p.Value), need, extra, messages))
                {
                    Refuse(modProgress.LastError);
                    return;
                }

                // every roll is a random polarity for all the affixes; with N amplification items the better of N + 1 rolls is kept; the previous state is kept for "redo"
                ModRefineState refine = ModPolarity.Get(accountState, uid, mod.Id);
                refine.HasBackup = true;
                refine.BackupPolarity = refine.Polarity;
                refine.BackupCount = refine.Count;
                ulong best = 0;
                long bestSum = -1;
                for (int roll = 0; roll <= n; roll++)
                {
                    ulong bits = ModPolarity.Roll(tableService, mod.WeaponModId, mod.Field7, affixCount, Random.Shared);
                    long sum = Enumerable.Range(0, 4).Sum(slot => (long)ModPolarity.PermilleOf(bits, slot));
                    if (sum > bestSum)
                    {
                        best = bits;
                        bestSum = sum;
                    }
                }

                refine.Polarity = best;
                ModPolarity.Set(accountState, uid, mod.Id, refine);
                weaponMods.Save();
                // the client builds a NEW mod object from the answer (level 1): the level push goes AFTER it (A-82)
                messages.Add(new SC_GunWeaponModPolarization { Id = mod.Id, Mod = ModPolarity.ToProto(tableService, accountState, uid, mod), FKBCLPBCILC = n });
                messages.Add(new SC_GunWeaponModLvUp { Id = mod.Id, Level = Math.Max(1, mod.Level), Exp = mod.Field6 });
                SendWithRefreshBatch(connection, messages, tableService, accountState, inventoryService, weaponMods, uid);
            }
        }

        private const int MaxModLevelFrameBytes = 48_000;

        /// <summary>
        /// Sends the leading response messages followed by the login-style mod/weapon refresh split across ordered frames
        /// (leading -> intact SC_GunWeaponMods -> byte-chunked SC_GunWeaponModLvUp -> SC_GunWeapons) so large inventories
        /// never overflow the 65,535-byte framed packet limit while preserving strict client arrival order (A-92 / L701).
        /// </summary>
        internal static void SendWithRefreshBatch(
            Connection connection,
            List<Google.Protobuf.IMessage> leading,
            ITableService tableService,
            IAccountStateService accountState,
            IInventoryService inventoryService,
            IWeaponModService weaponMods,
            uint uid)
        {
            if (leading.Count > 0)
                connection.SendAutoEncrypted(leading.ToArray());

            if (DedupeMods(inventoryService.GetPlayerInventory<WeaponEntity>(uid)))
                weaponMods.Save();
            WeaponModEntity[] mods = weaponMods.GetPlayerWeaponMods(uid);
            SC_GunWeaponMods modList = new();
            Dictionary<string, ModRefineState> allRefine = ModPolarity.All(accountState, uid);
            foreach (WeaponModEntity mod in mods)
                modList.Mods.Add(ModPolarity.ToProto(tableService, allRefine, mod));

            connection.SendAutoEncrypted(modList);
            SendModLevelChunks(connection, mods.Where(m => m.Level > 1 || m.Field6 > 0));
            connection.SendAutoEncrypted(WeaponsMessage(inventoryService, accountState, uid));
        }

        internal static void SendModLevelChunks(Connection connection, IEnumerable<WeaponModEntity> mods)
        {
            List<Google.Protobuf.IMessage> chunk = [];
            int chunkBytes = 0;
            foreach (WeaponModEntity mod in mods)
            {
                SC_GunWeaponModLvUp msg = new() { Id = mod.Id, Level = Math.Max(1, mod.Level), Exp = mod.Field6 };
                int size = msg.CalculateSize() + 16;
                if (chunk.Count > 0 && chunkBytes + size > MaxModLevelFrameBytes)
                {
                    connection.SendAutoEncrypted(chunk.ToArray());
                    chunk.Clear();
                    chunkBytes = 0;
                }
                chunk.Add(msg);
                chunkBytes += size;
            }
            if (chunk.Count > 0)
                connection.SendAutoEncrypted(chunk.ToArray());
        }

        /// <summary>
        /// The weapon list as <see cref="HandleGunWeapons"/> sends it. Sent after a mod answer so that the client rebuilds the weapons (and their accessory cards) from the new
        /// mod objects: the polarity "+" of a card only showed after logging in again (A-92).
        /// </summary>
        internal static List<Google.Protobuf.IMessage> RefreshBatch(ITableService tableService, IAccountStateService accountState, IInventoryService inventoryService, IWeaponModService weaponMods, uint uid)
        {
            // the same pushes as at login (mods + their levels, then the weapons), so that every panel is rebuilt from the saved data without logging in again (A-92)
            if (DedupeMods(inventoryService.GetPlayerInventory<WeaponEntity>(uid)))
                weaponMods.Save();
            WeaponModEntity[] mods = weaponMods.GetPlayerWeaponMods(uid);
            SC_GunWeaponMods modList = new();
            Dictionary<string, ModRefineState> allRefine = ModPolarity.All(accountState, uid);
            foreach (WeaponModEntity mod in mods)
                modList.Mods.Add(ModPolarity.ToProto(tableService, allRefine, mod));

            List<Google.Protobuf.IMessage> batch = [modList];
            foreach (WeaponModEntity mod in mods.Where(m => m.Level > 1 || m.Field6 > 0))
                batch.Add(new SC_GunWeaponModLvUp { Id = mod.Id, Level = Math.Max(1, mod.Level), Exp = mod.Field6 });
            batch.Add(WeaponsMessage(inventoryService, accountState, uid));
            return batch;
        }

        /// <summary>A mod belongs to ONE weapon: older versions could leave the same mod in two (the parts panel showed several characters on it); the first weapon keeps it (A-103).</summary>
        internal static bool DedupeMods(IEnumerable<WeaponEntity> weapons)
        {
            HashSet<uint> seen = [];
            bool changed = false;
            foreach (WeaponEntity weapon in weapons.OrderBy(w => w.Id))
            {
                uint[] equipped = (uint[])weapon.EquippedModIds.Clone();
                bool weaponChanged = false;
                for (int index = 0; index < equipped.Length; index++)
                    if (equipped[index] != 0 && !seen.Add(equipped[index]))
                    {
                        equipped[index] = 0;
                        weaponChanged = true;
                    }

                if (weaponChanged)
                {
                    weapon.EquippedModIds = equipped;
                    changed = true;
                }
            }

            return changed;
        }

        internal static SC_GunWeapons WeaponsMessage(IInventoryService inventoryService, IAccountStateService accountState, uint uid)
        {
            SC_GunWeapons message = new();
            foreach (WeaponEntity weapon in inventoryService.GetPlayerInventory<WeaponEntity>(uid))
            {
                message.Weapons.Add(weapon.ToProtoWeapon(WeaponModSkins.Of(accountState, uid, weapon.Id)));
                // no equipped-weapon map here: the client Add()s it into its own map and a resend threw on the first equipped weapon (A-199);
                // a mod answer does not change which doll holds which weapon (SC_GunWeaponBelong does)
            }

            return message;
        }

        /// <summary>
        /// Continuous polarization (rank 5): every round of the request consumes its fodder and rolls one set of polarities for the mod; the polarity bits of every
        /// round come back and the player keeps one of them with <c>ContinuouslyPolarizationSelect</c> (an index, -1 = none). A polarized mod re-rolls the polarity of the
        /// affixes it already has, an unpolarized one polarizes the N affixes of the round. The experience a round needs is the one the mod is worth as a material (A-78).
        /// </summary>
        public override void HandleGunWeaponModContinuouslyPolarization(CS_GunWeaponModContinuouslyPolarization request, Connection connection)
        {
            if (connection.Account is null)
                return;

            uint uid = connection.Account.Uid;
            lock (AccountLock.For(uid))
            {
                WeaponModEntity? mod = inventoryService.GetPlayerInventory<WeaponModEntity>(uid).FirstOrDefault(m => m.Id == request.Id);
                if (mod is null)
                {
                    connection.Refuse(MsgId.MsgCsGunWeaponModContinuouslyPolarization, HNINDAOJCKP.GunWeaponModNotFound);
                    return;
                }

                void Refuse(HNINDAOJCKP error) => connection.Refuse(MsgId.MsgCsGunWeaponModContinuouslyPolarization, error);
                if (ModPolarity.Rank(tableService, mod.WeaponModId) < 5 || !ModPolarity.CanPolarize(tableService, mod.WeaponModId))
                {
                    Refuse(HNINDAOJCKP.GunWeaponModContinuousLyPolarityLowRank);
                    return;
                }

                if (request.JFMFOHAHOBL.Count == 0)
                {
                    Refuse(HNINDAOJCKP.ClientInputInvalid);
                    return;
                }

                ModRefineState refine = ModPolarity.Get(accountState, uid, mod.Id);
                bool polarized = ModPolarity.Polarized(refine.Polarity);
                (uint amplifyItem, uint amplifyCount) = ModPolarity.AmplifyItem(tableService);
                uint amplifyGold = ModPolarity.AmplifyGold(tableService);
                long minExp = ModPolarity.BaseExp(tableService, mod.WeaponModId);
                int affixCount = ModPolarity.AffixCount(mod.Field7);
                foreach (DDFNNIBCBND round in request.JFMFOHAHOBL)
                {
                    uint n = round.FKBCLPBCILC;
                    if ((!polarized && n == 0) || n > affixCount)
                    {
                        Refuse(HNINDAOJCKP.ClientInputInvalid);
                        return;
                    }
                }

                ulong rolledAffixes = polarized ? PolarizedAffixes(refine.Polarity, mod.Field7) : mod.Field7;
                List<Google.Protobuf.IMessage> messages = [];
                List<ulong> candidates = [];
                foreach (DDFNNIBCBND round in request.JFMFOHAHOBL)
                {
                    uint n = round.FKBCLPBCILC;
                    Dictionary<uint, int> extra = new() { [GoldItem] = (int)(minExp * modProgress.GoldPerExp() + amplifyGold * n) };
                    if (n > 0)
                        extra[amplifyItem] = (int)(amplifyCount * n);
                    if (!modProgress.ConsumeFodder(uid, mod.Id, round.Materials, round.Items.ToDictionary(p => p.Key, p => p.Value), minExp, extra, messages))
                    {
                        // rounds already paid stay paid; the refusal only ends the series
                        if (candidates.Count == 0)
                        {
                            Refuse(modProgress.LastError);
                            return;
                        }

                        break;
                    }

                    candidates.Add(ModPolarity.Roll(tableService, mod.WeaponModId, rolledAffixes, polarized ? ModPolarity.AffixCount(rolledAffixes) : (int)n, Random.Shared));
                }

                refine.Candidates = candidates;
                refine.CandidateBase = refine.Polarity;
                ModPolarity.Set(accountState, uid, mod.Id, refine);
                weaponMods.Save();
                SC_GunWeaponModContinuouslyPolarization response = new() { Id = mod.Id };
                response.GENGCMEPHFM.AddRange(candidates);
                messages.Add(response);
                connection.SendAutoEncrypted(messages.ToArray());
            }
        }

        /// <summary>The affixes that carry polarity (their 16-bit slot of <paramref name="affixes"/>, the other slots empty) so that a re-roll keeps the same affixes.</summary>
        private static ulong PolarizedAffixes(ulong polarity, ulong affixes)
        {
            ulong mask = 0;
            for (int slot = 0; slot < 4; slot++)
                if (((polarity >> (slot * 16)) & 0xFFF) != 0)
                    mask |= 0xFFFFUL << (slot * 16);
            return affixes & mask;
        }

        public override void HandleGunWeaponModContinuouslyPolarizationSelect(CS_GunWeaponModContinuouslyPolarizationSelect request, Connection connection)
        {
            if (connection.Account is null)
                return;

            uint uid = connection.Account.Uid;
            lock (AccountLock.For(uid))
            {
                WeaponModEntity? mod = inventoryService.GetPlayerInventory<WeaponModEntity>(uid).FirstOrDefault(m => m.Id == request.Id);
                if (mod is null)
                {
                    connection.Refuse(MsgId.MsgCsGunWeaponModContinuouslyPolarizationSelect, HNINDAOJCKP.GunWeaponModNotFound);
                    return;
                }

                ModRefineState refine = ModPolarity.Get(accountState, uid, mod.Id);
                int index = request.LMLFNAACPPN;
                if (refine.Candidates.Count == 0 || index >= refine.Candidates.Count)
                {
                    connection.Refuse(MsgId.MsgCsGunWeaponModContinuouslyPolarizationSelect, HNINDAOJCKP.GunWeaponModContinuousLyPolarityCanNotSelect);
                    return;
                }

                if (index >= 0)
                    refine.Polarity = refine.Candidates[index];
                refine.Candidates = [];
                ModPolarity.Set(accountState, uid, mod.Id, refine);
                List<Google.Protobuf.IMessage> messages =
                [
                    new SC_GunWeaponModContinuouslyPolarizationSelect { Id = mod.Id, LMLFNAACPPN = index },
                    new SC_WeaponModAdvanceEnhance { Mod = ModPolarity.ToProto(tableService, accountState, uid, mod) },
                    new SC_GunWeaponModLvUp { Id = mod.Id, Level = Math.Max(1, mod.Level), Exp = mod.Field6 },
                ];
                // the mod list and the weapons after the answer, as every other mod answer does: without them the client
                // keeps its old accessory cards and the batch selection looked like nothing happened until the next
                // login (the same missing refresh as A-92)
                SendWithRefreshBatch(connection, messages, tableService, accountState, inventoryService, weaponMods, uid);
            }
        }

        /// <summary>
        /// Buys a weapon skin (gun_id = WeaponSkinData id) with the price in its item_id map (item:count). The client keeps nothing from the answer:
        /// ownership comes from index 60 and SC_UpdateGunWeaponSkinItem (A-201). Skins without a price are not for sale.
        /// </summary>
        public override void HandleBuyGunWeaponSkin(CS_BuyGunWeaponSkin request, Connection connection)
        {
            if (connection.Account is null)
                return;
            uint uid = connection.Account.Uid;
            WeaponSkinData? skin = tableService.GetTable<WeaponSkinData>().FirstOrDefault(row => row.Id == request.GunId);
            if (skin is null || skin.ItemId.Count == 0)
            {
                connection.Refuse(MsgId.MsgCsBuyGunWeaponSkin, HNINDAOJCKP.WeaponSkinHasNoRequiredItem);
                return;
            }
            if (inventoryService.GetPlayerInventory<WeaponSkinEntity>(uid).Any(owned => owned.WeaponSkinId == skin.Id))
            {
                connection.Refuse(MsgId.MsgCsBuyGunWeaponSkin, HNINDAOJCKP.WeaponSkinHasNoRequiredItem);
                return;
            }

            List<Google.Protobuf.IMessage> messages = [];
            if (!itemUse.Spend(uid, skin.ItemId.ToDictionary(pair => pair.Key, pair => (int)pair.Value), messages))
            {
                connection.Refuse(MsgId.MsgCsBuyGunWeaponSkin, HNINDAOJCKP.ItemNotEnough);
                return;
            }
            inventoryService.Add(uid, new WeaponSkinEntity { WeaponSkinId = skin.Id });
            messages.Add(new SC_AddIndex { Type = 60, Id = skin.Id, Ts = 0 });
            messages.Add(new SC_UpdateGunWeaponSkinItem { PGMKLGCFAOF = { [skin.Id] = 1 } });
            PurchaseFeedback.Add(messages, [(skin.Id, 1)]);
            messages.Add(new SC_BuyGunWeaponSkin { GunId = skin.Id });
            connection.SendAutoEncrypted(messages.ToArray());
        }

        public override void HandleUnlockGunWeaponSkin(CS_UnlockGunWeaponSkin request, Connection connection)
        {
            if (connection.Account is null)
                return;

            uint uid = connection.Account.Uid;
            WeaponEntity? weapon = inventoryService.GetPlayerInventory<WeaponEntity>(uid)
                .FirstOrDefault(candidate => candidate.Id == request.Id);
            if (weapon is null)
            {
                connection.Refuse(MsgId.MsgCsUnlockGunWeaponSkin, HNINDAOJCKP.GunWeaponNotFound);
                return;
            }

            WeaponSkinData? skin = tableService.GetTable<WeaponSkinData>()
                .FirstOrDefault(candidate => candidate.Id == request.GunId && candidate.WeaponId == weapon.WeaponId);
            if (skin is null)
            {
                connection.Refuse(MsgId.MsgCsUnlockGunWeaponSkin, HNINDAOJCKP.GunConfigNotExist);
                return;
            }

            if (!inventoryService.GetPlayerInventory<WeaponSkinEntity>(uid).Any(owned => owned.WeaponSkinId == skin.Id))
                inventoryService.Add(uid, new WeaponSkinEntity { WeaponSkinId = skin.Id });

            connection.Send(new SC_UnlockGunWeaponSkin { Id = request.Id, GunId = skin.Id });
            connection.Send(new SC_UpdateGunWeaponSkinItem { PGMKLGCFAOF = { [skin.Id] = 1 } });
            connection.Send(new SC_AddIndex { Type = 60, Id = skin.Id, Ts = 0 });
        }

        /// <summary>Buys an accessory skin (WeaponModSkinData id) with the price in its item_id map; ownership is index 61, as at login (A-201).</summary>
        public override void HandleBuyGunWeaponModSkin(CS_BuyGunWeaponModSkin request, Connection connection)
        {
            if (connection.Account is null)
                return;
            uint uid = connection.Account.Uid;
            WeaponModSkinData? skin = tableService.GetTable<WeaponModSkinData>().FirstOrDefault(row => row.Id == request.GunId);
            if (skin is null || skin.ItemId.Count == 0
                || inventoryService.GetPlayerInventory<WeaponModSkinEntity>(uid).Any(owned => owned.WeaponModSkinId == skin.Id))
            {
                connection.Refuse(MsgId.MsgCsBuyGunWeaponModSkin, HNINDAOJCKP.WeaponModSkinHasNoRequiredItem);
                return;
            }

            List<Google.Protobuf.IMessage> messages = [];
            if (!itemUse.Spend(uid, skin.ItemId.ToDictionary(pair => pair.Key, pair => (int)pair.Value), messages))
            {
                connection.Refuse(MsgId.MsgCsBuyGunWeaponModSkin, HNINDAOJCKP.ItemNotEnough);
                return;
            }
            inventoryService.Add(uid, new WeaponModSkinEntity { WeaponModSkinId = skin.Id });
            messages.Add(new SC_AddIndex { Type = 61, Id = skin.Id, Ts = 0 });
            PurchaseFeedback.Add(messages, [(skin.Id, 1)]);
            messages.Add(new SC_BuyGunWeaponModSkin { GunId = skin.Id });
            connection.SendAutoEncrypted(messages.ToArray());
        }

        // ---- mod lock plans: saved selections of mods to keep locked, per plan group and slot (stored in mod.lockplans)
        private sealed class LockSlot
        {
            public List<uint> Mods { get; set; } = [];
            public uint Flag { get; set; }
        }

        private static SC_SetGunWeaponModLockPlan PlanReply(uint group, Dictionary<uint, LockSlot> slots)
        {
            SimCombatMythicInfo info = new() { BEFHELAINLN = group };
            foreach ((uint slot, LockSlot value) in slots)
            {
                SimCombatMythicInfo.Types.DCDLLEBGAHH entry = new() { IFKCJEAGCFH = value.Flag };
                entry.CEAEBKMHDCJ.AddRange(value.Mods);
                info.LCPMEOFCFPB[slot] = entry;
            }

            return new SC_SetGunWeaponModLockPlan { CLMMDIGBOJC = info };
        }

        public override void HandleSetGunWeaponModLockPlan(CS_SetGunWeaponModLockPlan request, Connection connection)
        {
            if (connection.Account is null)
                return;

            uint uid = connection.Account.Uid;
            SC_SetGunWeaponModLockPlan reply;
            lock (AccountLock.For(uid))
            {
                Dictionary<uint, Dictionary<uint, LockSlot>> plans = accountState.Get<Dictionary<uint, Dictionary<uint, LockSlot>>>(uid, "mod.lockplans") ?? [];
                if (!plans.TryGetValue(request.BEFHELAINLN, out Dictionary<uint, LockSlot>? slots))
                    plans[request.BEFHELAINLN] = slots = [];

                slots[request.ODMAMCEEMBD] = new LockSlot { Mods = request.CEAEBKMHDCJ.ToList(), Flag = request.IFKCJEAGCFH };
                accountState.Set(uid, "mod.lockplans", plans);
                reply = PlanReply(request.BEFHELAINLN, slots);
            }
            connection.Send(reply);
        }

        public override void HandleDelGunWeaponModLockPlan(CS_DelGunWeaponModLockPlan request, Connection connection)
        {
            if (connection.Account is null)
                return;

            uint uid = connection.Account.Uid;
            SC_DelGunWeaponModLockPlan reply;
            lock (AccountLock.For(uid))
            {
                Dictionary<uint, Dictionary<uint, LockSlot>> plans = accountState.Get<Dictionary<uint, Dictionary<uint, LockSlot>>>(uid, "mod.lockplans") ?? [];
                if (!plans.TryGetValue(request.BEFHELAINLN, out Dictionary<uint, LockSlot>? slots) || !slots.Remove(request.ODMAMCEEMBD))
                {
                    connection.Refuse(MsgId.MsgCsDelGunWeaponModLockPlan, HNINDAOJCKP.GunWeaponModLockPlanIndexNotFound);
                    return;
                }

                accountState.Set(uid, "mod.lockplans", plans);
                reply = new SC_DelGunWeaponModLockPlan { CLMMDIGBOJC = PlanReply(request.BEFHELAINLN, slots).CLMMDIGBOJC };
            }
            connection.Send(reply);
        }

        /// <summary>Unlocks the given mods (clears the lock flag of each mod that is owned).</summary>
        public override void HandleUnlockGunWeaponModLockPlan(CS_UnlockGunWeaponModLockPlan request, Connection connection)
        {
            if (connection.Account is null)
                return;

            SC_UnlockGunWeaponModLockPlan response = new() { Locked = false };
            foreach (WeaponModEntity mod in inventoryService.GetPlayerInventory<WeaponModEntity>(connection.Account.Uid).Where(m => request.JNADCNCACDA.Contains(m.Id)))
            {
                mod.Field5 = 0;
                response.Ids.Add(mod.Id);
            }

            if (response.Ids.Count == 0)
            {
                connection.Refuse(MsgId.MsgCsUnlockGunWeaponModLockPlan, HNINDAOJCKP.GunWeaponModNotFound);
                return;
            }

            weaponMods.Save();
            connection.Send(response);
        }

        public override void HandleGunWeaponModLvUp(CS_GunWeaponModLvUp request, Connection connection)
        {
            if (connection.Account is null)
                return;

            List<Google.Protobuf.IMessage> messages = [];
            ModLevelResult? result = modProgress.LevelUp(connection.Account.Uid, (uint)request.Id, request.Materials.Select(m => (uint)m),
                request.Items.ToDictionary(p => p.Key, p => p.Value), messages);
            if (result is null)
            {
                connection.Refuse(MsgId.MsgCsGunWeaponModLvUp, modProgress.LastError);
                return;
            }

            messages.Add(new SC_GunWeaponModLvUp { Id = result.Id, Level = result.Level, Exp = result.Exp });
            SendWithRefreshBatch(connection, messages, tableService, accountState, inventoryService, weaponMods, connection.Account.Uid);
        }

        /// <summary>
        /// A batch dismantle used to push one SC_Items and one SC_ResourceUpdate per weapon or mod (hundreds of packets in one answer). The values they carry are
        /// totals, so the last one of each item wins: the batch keeps one SC_Items and one SC_ResourceUpdate with the final totals (A-151).
        /// </summary>
        internal static List<Google.Protobuf.IMessage> CoalesceTotals(List<Google.Protobuf.IMessage> messages)
        {
            SC_Items items = new();
            SC_ResourceUpdate resources = new();
            List<Google.Protobuf.IMessage> others = [];
            foreach (Google.Protobuf.IMessage message in messages)
            {
                if (message is SC_Items i)
                    foreach (var pair in i.Items)
                        items.Items[pair.Key] = pair.Value;
                else if (message is SC_ResourceUpdate r)
                    foreach (var pair in r.ResourceEx)
                        resources.ResourceEx[pair.Key] = pair.Value;
                else
                    others.Add(message);
            }

            List<Google.Protobuf.IMessage> result = [];
            if (items.Items.Count > 0)
                result.Add(items);
            if (resources.ResourceEx.Count > 0)
                result.Add(resources);
            result.AddRange(others);
            return result;
        }

        public override void HandleGunWeaponModDismantle(CS_GunWeaponModDismantle request, Connection connection)
        {
            if (connection.Account is null)
                return;

            List<Google.Protobuf.IMessage> messages = [];
            IReadOnlyList<uint> removed = modProgress.Dismantle(connection.Account.Uid, request.Ids.Select(i => (uint)i), messages);
            if (removed.Count == 0)
            {
                connection.Refuse(MsgId.MsgCsGunWeaponModDismantle, HNINDAOJCKP.GunWeaponModIsNotFree);
                return;
            }

            SC_GunWeaponModDismantle response = new();
            response.Ids.AddRange(removed.Select(i => (ulong)i));
            messages = CoalesceTotals(messages);
            messages.Add(response);
            connection.SendAutoEncrypted(messages.ToArray());
        }

        /// <summary>Toggles the lock of a mod (stored in <c>Field5</c>: 0 free, 1 locked); the answer carries the new state.</summary>
        public override void HandleGunWeaponModLockUnlock(CS_GunWeaponModLockUnlock request, Connection connection)
        {
            if (connection.Account is null)
                return;

            WeaponModEntity? mod = inventoryService.GetPlayerInventory<WeaponModEntity>(connection.Account.Uid).FirstOrDefault(m => m.Id == request.Id);
            if (mod is null)
            {
                connection.Refuse(MsgId.MsgCsGunWeaponModLockUnlock, HNINDAOJCKP.GunWeaponModNotFound);
                return;
            }

            mod.Field5 = mod.Field5 == 0 ? 1u : 0u;
            weaponMods.Save();
            connection.Send(new SC_GunWeaponModLockUnlock { Id = request.Id, Locked = mod.Field5 != 0 });
        }

        public override void HandleGunWeaponLvUp(CS_GunWeaponLvUp request, Connection connection)
        {
            if (connection.Account is null)
                return;

            WeaponLevelResult? result = progress.LevelUp(connection.Account.Uid, request.Id, request.Level);
            if (result is null)
            {
                connection.Refuse(MsgId.MsgCsGunWeaponLvUp, progress.LastError);
                return;
            }

            List<Google.Protobuf.IMessage> messages = [new SC_GunWeaponUp { Id = result.WeaponUid, Level = result.Level, Exp = result.Exp }];
            messages.AddRange(result.Updates);
            // SC_GunWeaponUp updates the weapon object the screens hold; resending the weapon list replaced every weapon object (stale level on screen,
            // wrong weapon types in the equip list until a restart) and threw on the client's equipped-weapon map (A-199)
            connection.SendAutoEncrypted(messages.ToArray());
        }

        public override void HandleGunWeaponLockUnlock(CS_GunWeaponLockUnlock request, Connection connection)
        {
            if (connection.Account is null)
                return;

            if (progress.ToggleLock(connection.Account.Uid, request.Id) is { } locked)
                connection.Send(new SC_GunWeaponLockUnlock { Id = request.Id, Locked = locked });
            else
                connection.Refuse(MsgId.MsgCsGunWeaponLockUnlock, HNINDAOJCKP.GunWeaponNotFound);
        }

        public override void HandleGunWeaponDismantle(CS_GunWeaponDismantle request, Connection connection)
        {
            if (connection.Account is null)
                return;

            List<Google.Protobuf.IMessage> messages = [];
            IReadOnlyList<uint> removed = progress.Dismantle(connection.Account.Uid, request.Uids, messages);
            if (removed.Count == 0)
            {
                connection.Refuse(MsgId.MsgCsGunWeaponDismantle, HNINDAOJCKP.GunWeaponLocked);
                return;
            }

            SC_GunWeaponDismantle response = new();
            response.Uids.AddRange(removed);
            messages = CoalesceTotals(messages);
            messages.Add(response);
            connection.SendAutoEncrypted(messages.ToArray());
        }

        public override void HandleGunWeaponBreak(CS_GunWeaponBreak request, Connection connection)
        {
            if (connection.Account is null)
                return;

            if (progress.Break(connection.Account.Uid, request.Id, request.MaterialUid) is { } times)
            {
                // the duplicate used as material leaves the client's list with SC_RemoveGunWeapon; no weapon list resend (A-199)
                List<Google.Protobuf.IMessage> messages = [new SC_RemoveGunWeapon { Id = request.MaterialUid }, new SC_GunWeaponBreak { Id = request.Id, BreakTimes = times }];
                connection.SendAutoEncrypted(messages.ToArray());
            }
            else
                connection.Refuse(MsgId.MsgCsGunWeaponBreak, progress.LastError);
        }

        public override void HandleGunWeapons(CS_GunWeapons request, Connection connection)
        {
            if (connection.Account == null) return;

            SC_GunWeapons scGunWeapons = new SC_GunWeapons();
            if (DedupeMods(inventoryService.GetPlayerInventory<WeaponEntity>(connection.Account.Uid)))
                weaponRepository.SaveChanges();

            foreach (WeaponEntity weapon in inventoryService.GetPlayerInventory<WeaponEntity>(connection.Account.Uid))
            {
                scGunWeapons.Weapons.Add(weapon.ToProtoWeapon(WeaponModSkins.Of(accountState, connection.Account.Uid, weapon.Id)));

                if (weapon.GunId != 0)
                    scGunWeapons.FEDCFGGDNBN[weapon.Id] = weapon.GunId;
            }

            connection.SendAutoEncrypted(scGunWeapons);
            PushMountedModLevels(connection, weaponsSent: true);
        }

        internal SC_GetGunWeaponModLockPlan BuildLockPlanResponse(uint? uid)
        {
            (uint Index, uint[] Slots, uint PlanField2)[] defaults =
            {
                (0, new uint[] { 1, 2, 9 }, 2),
                (1, new uint[] { 1, 2, 4 }, 2),
                (2, new uint[] { 1, 2, 9 }, 2),
                (3, new uint[] { 1, 2, 10 }, 3),
                (4, new uint[] { 1, 2, 4 }, 2),
                (5, new uint[] { 1, 2, 4 }, 2),
                (6, new uint[] { 1, 2, 4 }, 2),
                (7, new uint[] { 1, 2, 10 }, 3),
                (8, new uint[] { 1, 2, 10 }, 3),
                (9, new uint[] { 1, 2, 10 }, 3),
                (10, new uint[] { 1, 2, 10 }, 3),
                (11, new uint[] { 1, 2, 10 }, 3),
                (12, new uint[] { 1, 2, 10 }, 3),
                (13, new uint[] { 1, 2, 9 }, 3),
                (14, new uint[] { 1, 2, 9 }, 3),
                (15, new uint[] { 1, 2, 9 }, 3),
                (16, new uint[] { 1, 2, 9 }, 3),
            };

            Dictionary<uint, Dictionary<uint, LockSlot>>? saved = null;
            if (uid is { } accountUid)
            {
                lock (AccountLock.For(accountUid))
                    saved = accountState.Get<Dictionary<uint, Dictionary<uint, LockSlot>>>(accountUid, "mod.lockplans");
            }

            SC_GetGunWeaponModLockPlan response = new SC_GetGunWeaponModLockPlan
            {
                DEOAAPJBIGP = new FJKJEJJPNLI
                {
                    KJDFHNBFOMB = false,
                },
            };
            HashSet<uint> emitted = [];
            foreach ((uint Index, uint[] Slots, uint PlanField2) plan in defaults)
            {
                emitted.Add(plan.Index);
                if (saved is not null && saved.TryGetValue(plan.Index, out Dictionary<uint, LockSlot>? savedSlots))
                {
                    response.DEOAAPJBIGP.PMDFJCLFFPB.Add(PlanReply(plan.Index, savedSlots).CLMMDIGBOJC);
                    continue;
                }

                SimCombatMythicInfo entry = new SimCombatMythicInfo
                {
                    BEFHELAINLN = plan.Index,
                };
                SimCombatMythicInfo.Types.DCDLLEBGAHH planValue = new SimCombatMythicInfo.Types.DCDLLEBGAHH
                {
                    IFKCJEAGCFH = plan.PlanField2,
                };
                planValue.CEAEBKMHDCJ.AddRange(plan.Slots);
                entry.LCPMEOFCFPB[1] = planValue;
                response.DEOAAPJBIGP.PMDFJCLFFPB.Add(entry);
            }

            if (saved is not null)
            {
                foreach ((uint group, Dictionary<uint, LockSlot> savedSlots) in saved.OrderBy(p => p.Key))
                    if (emitted.Add(group))
                        response.DEOAAPJBIGP.PMDFJCLFFPB.Add(PlanReply(group, savedSlots).CLMMDIGBOJC);
            }

            return response;
        }

        public override void HandleGetGunWeaponModLockPlan(CS_GetGunWeaponModLockPlan request, Connection connection)
        {
            connection.Send(1, BuildLockPlanResponse(connection.Account?.Uid));
        }

        public override void HandleGunWeaponMods(CS_GunWeaponMods request, Connection connection)
        {
            if (connection.Account == null) return;

            // mods created before the affixes existed get them here too (the list is what the client builds its panels from)
            WeaponModEntity[] mods = weaponMods.GetPlayerWeaponMods(connection.Account.Uid);
            SC_GunWeaponMods response = new SC_GunWeaponMods();
            Dictionary<string, ModRefineState> allRefine = ModPolarity.All(accountState, connection.Account.Uid);
            foreach (WeaponModEntity mod in mods)
                response.Mods.Add(ModPolarity.ToProto(tableService, allRefine, mod));

            // field 2 = which weapon holds each mod (mod id -> weapon id): the client takes the owner shown on the accessory card from it, so without it the character disappeared from the card after logging in (A-114)
            foreach (WeaponEntity weapon in inventoryService.GetPlayerInventory<WeaponEntity>(connection.Account.Uid))
                foreach (uint equipped in weapon.EquippedModIds ?? [])
                    if (equipped != 0)
                        response.OKPBGHGHPCH[equipped] = weapon.Id;

            // the client creates every mod at level 1 without experience (the list has no field for them) and takes the real ones from this push (A-74)
            // A mod mounted on a weapon is looked up by the client's level-up handler (NGBFNMONBGC.NNKMHHNHAIB) through that weapon:
            // pushed before SC_GunWeapons it threw a NullReferenceException at every login. Loose mods go now; mounted ones once both
            // lists have been sent (see PushMountedModLevels).
            connection.SendAutoEncrypted(response);
            SendModLevelChunks(connection, mods.Where(m => (m.Level > 1 || m.Field6 > 0) && !response.OKPBGHGHPCH.ContainsKey(m.Id)));
            PushMountedModLevels(connection, modsSent: true);
        }

        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Connection, StrongBox<(bool Mods, bool Weapons)>> loginLists = new();

        private void PushMountedModLevels(Connection connection, bool modsSent = false, bool weaponsSent = false)
        {
            if (connection.Account is null)
                return;
            StrongBox<(bool Mods, bool Weapons)> state = loginLists.GetOrCreateValue(connection);
            lock (state)
            {
                bool before = state.Value.Mods && state.Value.Weapons;
                state.Value = (state.Value.Mods || modsSent, state.Value.Weapons || weaponsSent);
                if (before || !(state.Value.Mods && state.Value.Weapons))
                    return;
            }

            HashSet<uint> mounted = [];
            foreach (WeaponEntity weapon in inventoryService.GetPlayerInventory<WeaponEntity>(connection.Account.Uid))
                foreach (uint equipped in weapon.EquippedModIds ?? [])
                    if (equipped != 0)
                        mounted.Add(equipped);
            SendModLevelChunks(connection, weaponMods.GetPlayerWeaponMods(connection.Account.Uid)
                .Where(mod => mounted.Contains(mod.Id) && (mod.Level > 1 || mod.Field6 > 0)));
        }

        public override void HandleGunWeaponSkinItems(CS_GunWeaponSkinItems request, Connection connection)
        {
            if (connection.Account == null)
            {
                connection.Send(new SC_GunWeaponSkinItems { PGMKLGCFAOF = { } });
                return;
            }

            uint uid = connection.Account.Uid;
            EnsureEquippedWeaponSkinsOwned(uid);

            SC_GunWeaponSkinItems response = new SC_GunWeaponSkinItems();
            foreach (WeaponSkinEntity weaponSkin in inventoryService.GetPlayerInventory<WeaponSkinEntity>(uid))
                response.PGMKLGCFAOF[weaponSkin.WeaponSkinId] = 1;

            connection.Send(response);
            if (response.PGMKLGCFAOF.Count > 0)
            {
                SC_UpdateGunWeaponSkinItem update = new();
                foreach ((uint skinId, uint value) in response.PGMKLGCFAOF)
                    update.PGMKLGCFAOF[skinId] = value;
                connection.Send(update);
            }
        }

        /// <summary>The pending continuous polarization (a mod with unchosen candidates), or an empty state.</summary>
        public override void HandleGunWeaponModGetContinuouslyPolarization(CS_GunWeaponModGetContinuouslyPolarization request, Connection connection)
        {
            GEDLLJGMIED state = new();
            if (connection.Account is not null)
            {
                uint uid = connection.Account.Uid;
                Dictionary<string, ModRefineState> allRefine = ModPolarity.All(accountState, uid);
                foreach (WeaponModEntity mod in inventoryService.GetPlayerInventory<WeaponModEntity>(uid))
                {
                    ModRefineState refine = ModPolarity.From(allRefine, mod.Id);
                    if (refine.Candidates.Count == 0)
                        continue;

                    state.AMKICOIHKPD = mod.Id;
                    state.DDGMKANMOLN = refine.CandidateBase;
                    state.GENGCMEPHFM.AddRange(refine.Candidates);
                    break;
                }
            }

            connection.Send(new SC_GunWeaponModGetContinuouslyPolarization { NHJFCEMIPEO = state });
        }

        public override void HandleReplaceGunWeaponSkin(CS_ReplaceGunWeaponSkin request, Connection connection)
        {
            // CS: weapon id + skin id (0 = none). The skin is kept on the weapon and travels in field 5 of its message (A-88).
            if (connection.Account is null)
                return;

            WeaponEntity? weapon = inventoryService.GetPlayerInventory<WeaponEntity>(connection.Account.Uid).FirstOrDefault(w => w.Id == request.Id);
            if (weapon is null)
            {
                connection.Refuse(MsgId.MsgCsReplaceGunWeaponSkin, HNINDAOJCKP.GunWeaponNotFound);
                return;
            }

            if (request.GunId != 0)
            {
                WeaponSkinData? skin = tableService.GetTable<WeaponSkinData>()
                    // Weapon-specific skins name their weapon; generic ones (e.g. 4133135, 4133235) have no weapon_id and the client
                    // offers them for every weapon of their category. Requiring an exact weapon refused them: the skin looked equipped
                    // in the menu but was never saved.
                    // A skin also fits every weapon of its type (field 12 = GunWeaponData.type): the client offers the DSR-50 skin 3114995
                    // (type 3) for a VSK-94, and refusing it left the menu showing it equipped while nothing was kept (R-118).
                    .FirstOrDefault(candidate => candidate.Id == request.GunId
                        && (candidate.WeaponId == weapon.WeaponId || candidate.WeaponId == 0 || candidate.Type == WeaponType(weapon.WeaponId)));
                if (skin is null)
                {
                    connection.Refuse(MsgId.MsgCsReplaceGunWeaponSkin, HNINDAOJCKP.GunConfigNotExist);
                    return;
                }

                if (!inventoryService.GetPlayerInventory<WeaponSkinEntity>(connection.Account.Uid).Any(owned => owned.WeaponSkinId == skin.Id))
                    inventoryService.Add(connection.Account.Uid, new WeaponSkinEntity { WeaponSkinId = skin.Id });
            }

            weapon.EquippedSkinId = request.GunId;
            weaponRepository.SaveChanges();
            connection.Send(new SC_ReplaceGunWeaponSkin
            {
                Id = request.Id,
                GunId = request.GunId,
            });
            if (request.GunId != 0)
            {
                connection.Send(new SC_AddIndex { Type = 60, Id = request.GunId, Ts = 0 });
                connection.Send(new SC_UpdateGunWeaponSkinItem { PGMKLGCFAOF = { [request.GunId] = 1 } });
            }
        }

        private uint WeaponType(uint weaponId) =>
            tableService.GetTable<GunWeaponData>().FirstOrDefault(row => row.Id == weaponId)?.Type ?? uint.MaxValue;

        private void EnsureEquippedWeaponSkinsOwned(uint uid)
        {
            HashSet<uint> knownSkins = tableService.GetTable<WeaponSkinData>()
                .Select(skin => skin.Id)
                .ToHashSet();
            HashSet<uint> owned = inventoryService.GetPlayerInventory<WeaponSkinEntity>(uid)
                .Select(skin => skin.WeaponSkinId)
                .ToHashSet();

            foreach (ItemEntity item in inventoryService.GetPlayerInventory<ItemEntity>(uid))
            {
                if (knownSkins.Contains(item.ItemId) && owned.Add(item.ItemId))
                    inventoryService.Add(uid, new WeaponSkinEntity { WeaponSkinId = item.ItemId });
            }

            foreach (WeaponEntity weapon in inventoryService.GetPlayerInventory<WeaponEntity>(uid))
            {
                uint skinId = weapon.EquippedSkinId;
                if (skinId != 0 && knownSkins.Contains(skinId) && owned.Add(skinId))
                    inventoryService.Add(uid, new WeaponSkinEntity { WeaponSkinId = skinId });
            }
        }

        /// <summary>Switches "show the weapon skin" (<c>skin_use</c>, bit 2 of the weapon flags, next to lock = bit 0 and red dot = bit 1) and keeps it.</summary>
        public override void HandleUseGunWeaponSkin(CS_UseGunWeaponSkin request, Connection connection)
        {
            if (connection.Account is null)
                return;

            WeaponEntity? weapon = inventoryService.GetPlayerInventory<WeaponEntity>(connection.Account.Uid).FirstOrDefault(w => w.Id == request.Id);
            if (weapon is null)
            {
                connection.Refuse(MsgId.MsgCsUseGunWeaponSkin, HNINDAOJCKP.GunWeaponNotFound);
                return;
            }

            weapon.Flags = request.PMKFBMGBDNP ? weapon.Flags | SkinUseFlag : weapon.Flags & ~SkinUseFlag;
            weaponRepository.SaveChanges();
            connection.Send(new SC_UseGunWeaponSkin
            {
                Id = request.Id,
                PMKFBMGBDNP = request.PMKFBMGBDNP,
            });
        }

        private const uint SkinUseFlag = 1u << 2;

        /// <summary>
        /// Puts a mod (accessory) in a slot of a weapon and keeps it (<c>WeaponEntity.EquippedModIds</c>, index = slot - 1; the weapon list
        /// reports them in <c>weapon_mods</c>). The mod leaves its previous weapon and slot and a mod already in the target slot is
        /// taken out, each announced to the client as <c>SC_GunWeaponModBelong</c> with weapon 0 and the slot it left. A request with
        /// weapon 0 takes the mod off. The client also clears a slot by sending its weapon/slot with mod id 0.
        /// ASSUMPTION: slots are 1..8 and capacity or mod type are not checked.
        /// </summary>
        public override void HandleGunWeaponModBelong(CS_GunWeaponModBelong request, Connection connection)
        {
            if (connection.Account is null)
                return;

            uint uid = connection.Account.Uid;
            WeaponEntity[] weapons = inventoryService.GetPlayerInventory<WeaponEntity>(uid);
            if (request.WeaponId != 0 && request.WeaponModId == 0)
            {
                WeaponEntity? target = weapons.FirstOrDefault(w => w.Id == request.WeaponId);
                if (target is null)
                {
                    connection.Refuse(MsgId.MsgCsGunWeaponModBelong, HNINDAOJCKP.GunWeaponNotFound);
                    return;
                }
                if (request.Slot == 0)
                {
                    // "unequip everything" (the red button of the parts panel): the request carries no slot
                    // the client takes a mod off its weapon when told {weapon 0, slot, mod}: it finds the weapon through the mod (A-103; before it got {weapon, slot, 0} and
                    // the parts panel kept showing the character on the mods)
                    List<Google.Protobuf.IMessage> cleared = [];
                    for (int index = 0; index < target.EquippedModIds.Length; index++)
                        if (target.EquippedModIds[index] != 0)
                        {
                            uint occupant = target.EquippedModIds[index];
                            Unequip(target, index);
                            cleared.Add(new SC_GunWeaponModBelong { WeaponId = 0, Slot = (uint)index + 1, WeaponModId = occupant });
                        }

                    weaponRepository.SaveChanges();
                    if (cleared.Count > 0)
                        SendWithRefreshBatch(connection, cleared, tableService, accountState, inventoryService, weaponMods, uid);

                    return;
                }

                if (request.Slot is < 1 or > 8)
                {
                    connection.Refuse(MsgId.MsgCsGunWeaponModBelong, HNINDAOJCKP.GunWeaponModNotMatchWithSlot);
                    return;
                }

                int emptyIndex = (int)request.Slot - 1;
                uint removed = emptyIndex < target.EquippedModIds.Length ? target.EquippedModIds[emptyIndex] : 0;
                if (emptyIndex < target.EquippedModIds.Length)
                {
                    Unequip(target, emptyIndex);
                    weaponRepository.SaveChanges();
                }

                if (removed == 0)
                {
                    connection.Send(new SC_GunWeaponModBelong { WeaponId = target.Id, Slot = request.Slot, WeaponModId = 0 });
                    return;
                }

                List<Google.Protobuf.IMessage> taken = [new SC_GunWeaponModBelong { WeaponId = 0, Slot = request.Slot, WeaponModId = removed }];
                SendWithRefreshBatch(connection, taken, tableService, accountState, inventoryService, weaponMods, uid);
                return;
            }

            if (inventoryService.GetPlayerInventory<WeaponModEntity>(uid).All(m => m.Id != request.WeaponModId))
            {
                connection.Refuse(MsgId.MsgCsGunWeaponModBelong, HNINDAOJCKP.GunWeaponModNotFound);
                return;
            }

            List<SC_GunWeaponModBelong> messages = [];
            (WeaponEntity Weapon, int Index)? holder = weapons
                .Select(w => (Weapon: w, Index: Array.IndexOf(w.EquippedModIds, request.WeaponModId)))
                .Where(h => h.Index >= 0).Select(h => ((WeaponEntity, int)?)h).FirstOrDefault();

            if (request.WeaponId == 0)
            {
                if (holder is null)
                {
                    connection.Refuse(MsgId.MsgCsGunWeaponModBelong, HNINDAOJCKP.GunWeaponModNotEquip);
                    return;
                }

                Unequip(holder.Value.Weapon, holder.Value.Index);
                messages.Add(new SC_GunWeaponModBelong { WeaponId = 0, Slot = (uint)holder.Value.Index + 1, WeaponModId = request.WeaponModId });
            }
            else
            {
                WeaponEntity? weapon = weapons.FirstOrDefault(w => w.Id == request.WeaponId);
                if (weapon is null)
                {
                    connection.Refuse(MsgId.MsgCsGunWeaponModBelong, HNINDAOJCKP.GunWeaponNotFound);
                    return;
                }

                if (request.Slot is < 1 or > 8)
                {
                    connection.Refuse(MsgId.MsgCsGunWeaponModBelong, HNINDAOJCKP.GunWeaponModNotMatchWithSlot);
                    return;
                }

                int slot = (int)request.Slot - 1;
                if (holder is { } current && !(current.Weapon.Id == weapon.Id && current.Index == slot))
                {
                    Unequip(current.Weapon, current.Index);
                    messages.Add(new SC_GunWeaponModBelong { WeaponId = 0, Slot = (uint)current.Index + 1, WeaponModId = request.WeaponModId });
                }

                uint occupant = weapon.EquippedModIds.Length > slot ? weapon.EquippedModIds[slot] : 0;
                if (occupant != 0 && occupant != request.WeaponModId)
                {
                    Unequip(weapon, slot);
                    messages.Add(new SC_GunWeaponModBelong { WeaponId = 0, Slot = request.Slot, WeaponModId = occupant });
                }

                uint[] equipped = new uint[Math.Max(weapon.EquippedModIds.Length, slot + 1)];
                weapon.EquippedModIds.CopyTo(equipped, 0);
                equipped[slot] = request.WeaponModId;
                weapon.EquippedModIds = equipped;
                messages.Add(new SC_GunWeaponModBelong { WeaponId = weapon.Id, Slot = request.Slot, WeaponModId = request.WeaponModId });
            }

            weaponRepository.SaveChanges();
            connection.SendAutoEncrypted(messages.Cast<Google.Protobuf.IMessage>().ToArray());
        }

        private static void Unequip(WeaponEntity weapon, int index)
        {
            uint[] equipped = (uint[])weapon.EquippedModIds.Clone();
            equipped[index] = 0;
            weapon.EquippedModIds = equipped;
        }

        public override void HandleUnlockGunWeaponModSkin(CS_UnlockGunWeaponModSkin request, Connection connection)
        {
            connection.Send(new SC_UnlockGunWeaponModSkin
            {
                GunId = request.GunId,
            });
        }

        public override void HandleGunWeaponRedDotClear(CS_GunWeaponRedDotClear request, Connection connection)
        {
            connection.Send(new SC_GunWeaponRedDotClear
            {
                KNGOGHKBHBE = { request.KNGOGHKBHBE },
            });
        }

        public override void HandleGunWeaponBelong(CS_GunWeaponBelong request, Connection connection)
        {
            if (connection.Account == null) return;

            WeaponEntity[] weapons = inventoryService.GetPlayerInventory<WeaponEntity>(connection.Account.Uid);
            GunEntity[] guns = inventoryService.GetPlayerInventory<GunEntity>(connection.Account.Uid);

            GunEntity? gun = guns.FirstOrDefault(g => g.GunId == request.GunId);
            WeaponEntity? previous = gun is null ? null : weapons.FirstOrDefault(w => w.Id == gun.WeaponId);
            WeaponEntity? weapon = weapons.FirstOrDefault(w => w.Id == request.Id);
            if (gun is null || previous is null || weapon is null)
            {
                connection.Refuse(MsgId.MsgCsGunWeaponBelong, gun is null ? HNINDAOJCKP.GunNotFound : HNINDAOJCKP.GunWeaponNotFound);
                return;
            }

            if (previous.Id == weapon.Id)
            {
                connection.Send(new SC_GunWeaponBelong
                {
                    Id = request.Id,
                    GunId = request.GunId,
                });
                return;
            }

            if (weapon.GunId != 0 && weapon.GunId != request.GunId)
            {
                GunEntity? otherGun = guns.FirstOrDefault(g => g.GunId == weapon.GunId);
                if (otherGun is not null)
                {
                    otherGun.WeaponId = previous.Id;
                    previous.GunId = otherGun.GunId;
                }
                else
                {
                    previous.GunId = 0;
                }
            }
            else
            {
                previous.GunId = 0;
            }

            weapon.GunId = request.GunId;
            gun.WeaponId = request.Id;
            weaponRepository.SaveChanges();

            connection.Send(
                new SC_GunWeaponBelong { Id = previous.Id, GunId = previous.GunId },
                new SC_GunWeaponBelong { Id = weapon.Id, GunId = weapon.GunId });
        }

    }
}
