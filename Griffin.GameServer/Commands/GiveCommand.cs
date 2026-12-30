using System.Globalization;
using Google.Protobuf;
using Griffin.Command;
using Griffin.Common.Proto;
using Griffin.Common.Table;
using Griffin.Database.Entities;
using Griffin.Database.Services;
using Griffin.GameServer.Extensions;
using Griffin.GameServer.Services;
using Microsoft.Extensions.Logging;

namespace Griffin.GameServer.Commands;

[Command(
    "give",
    "Entrega rápida: muñecas (dolls), armas insignia (sigweapons), Piezas de Colapso (collapse), boletos de gacha (gacha) o monedas",
    "give <dolls|sigweapons|collapse|gacha|credit|gold> [amount|max]",
    CommandSource.Client,
    DescriptionEn = "Quickly grant all dolls, equip signature weapons, Collapse Pieces, all gacha tickets, or currencies",
    DescriptionZh = "快捷发放：全部角色(dolls)、全角色配专武(sigweapons)、坍塌晶条(collapse)、全卡池抽卡券(gacha)、信用币(credit)、萨狄斯金(gold)",
    DescriptionJa = "クイック配布：全人形(dolls)・全専用武器装備(sigweapons)・コーラップスピース(collapse)・全ガチャ券(gacha)・通貨")]
public sealed class GiveCommand(
    IAccountService accountService,
    IAccountStateService accountState,
    ITableService tableService,
    IGunService gunService,
    IInventoryService inventoryService,
    IPlayerLevelService playerLevel,
    IResourceService resourceService,
    IRewardService rewards,
    ILoveBackfillService loveBackfill,
    IGunListService gunList,
    IAchievementService achievements,
    IIndexListService indexList) : ICommand
{
    private const uint CollapsePieceItemId = 1;
    private const uint SardisGoldItemId = 2;
    private const uint CreditTokenItemId = 11;
    private static readonly uint[] BaseGachaTicketIds = [12u, 45u, 30u, 271u];

    [Argument(
        "target",
        "Qué entregar: dolls [max] | sigweapons [max] | collapse [cantidad] | gacha [cantidad] | credit [cantidad] | gold [cantidad]",
        flags: ArgumentFlags.Optional | ArgumentFlags.IgnoreCase,
        DescriptionEn = "Target: dolls [max] (all dolls) | sigweapons [max] (equip signature weapons) | collapse [n] (Collapse Pieces) | gacha [n] (all gacha tickets) | credit [n] | gold [n]",
        DescriptionZh = "发放项：dolls [max]（全部角色，加 max 满级6椎）| sigweapons [max]（全角色发并装备专武，加 max 满级满精）| collapse [数量]（坍塌晶条，默认50000）| gacha [数量]（全池抽卡券，默认各100）| credit [数量]（信用币）| gold [数量]（萨狄斯金）",
        DescriptionJa = "対象：dolls [max]（全人形）| sigweapons [max]（全人形に専用武器装備）| collapse [数量]（コーラップスピース、既定50000）| gacha [数量]（全ガチャ券、既定各100）| credit [数量] | gold [数量]")]
    public string? Target { get; set; }

    [Argument(
        "amount",
        "Cantidad opcional o 'max' para dolls/sigweapons",
        flags: ArgumentFlags.Optional | ArgumentFlags.IgnoreCase,
        DescriptionEn = "Optional quantity (for currencies/tickets) or 'max' (for dolls/sigweapons)",
        DescriptionZh = "可选数量（货币/抽卡券）或填 max（让 dolls 满级 6 椎 / 让 sigweapons 满级 6 精）",
        DescriptionJa = "任意の数量（通貨/ガチャ券）または max（dolls を Lv.60 6凸 / sigweapons を Lv.60 完凸）")]
    public string? Amount { get; set; }

    public void Execute(CommandContext ctx)
    {
        CommandLanguage lang = ctx.Language;
        if (ctx.Connection?.Account is null)
        {
            ctx.Reply(CommandLang.Format(
                lang,
                "必须先登录账号才能使用此命令。",
                "You must be logged in to use this command.",
                "このコマンドを使用するにはログインが必要です。",
                "Debes haber iniciado sesión para usar este comando."));
            return;
        }

        var (target, arg2) = ResolveArgs(ctx.RawArgs, Target, Amount);
        if (string.IsNullOrWhiteSpace(target))
        {
            ReplyUsage(ctx, lang);
            return;
        }

        uint uid = ctx.Connection.Account.Uid;
        switch (target.ToLowerInvariant())
        {
            case "dolls":
            case "doll":
            case "guns":
            case "gun":
            case "chars":
            case "characters":
                GiveAllDolls(ctx, uid, IsMaxFlag(arg2), lang);
                break;

            case "sigweapons":
            case "sigweapon":
            case "sig":
            case "signatures":
            case "signature":
                GiveSignatureWeapons(ctx, uid, IsMaxFlag(arg2), lang);
                break;

            case "collapse":
            case "gem":
            case "gems":
            case "cp":
                if (!TryParseAmount(arg2, 50_000, 99_999_999, out int collapseAmt))
                {
                    ReplyInvalidAmount(ctx, arg2!, 99_999_999, lang);
                    return;
                }
                GiveSingleCurrency(ctx, uid, CollapsePieceItemId, collapseAmt,
                    "坍塌晶条", "Collapse Pieces", "コーラップスピース", "Piezas de Colapso", lang);
                break;

            case "gacha":
            case "tickets":
            case "ticket":
            case "pulls":
                if (!TryParseAmount(arg2, 100, 999_999, out int gachaAmt))
                {
                    ReplyInvalidAmount(ctx, arg2!, 999_999, lang);
                    return;
                }
                GiveAllGachaTickets(ctx, uid, gachaAmt, lang);
                break;

            case "credit":
            case "credits":
                if (!TryParseAmount(arg2, 50_000, 99_999_999, out int creditAmt))
                {
                    ReplyInvalidAmount(ctx, arg2!, 99_999_999, lang);
                    return;
                }
                GiveSingleCurrency(ctx, uid, CreditTokenItemId, creditAmt,
                    "信用币", "Credit Tokens", "クレジットトークン", "Créditos", lang);
                break;

            case "gold":
            case "sardis":
                if (!TryParseAmount(arg2, 1_000_000, 99_999_999, out int goldAmt))
                {
                    ReplyInvalidAmount(ctx, arg2!, 99_999_999, lang);
                    return;
                }
                GiveSingleCurrency(ctx, uid, SardisGoldItemId, goldAmt,
                    "萨狄斯金", "Sardis Gold", "サルディスゴールド", "Oro Sardis", lang);
                break;

            default:
                ReplyUsage(ctx, lang);
                break;
        }
    }

    private void GiveAllDolls(CommandContext ctx, uint uid, bool maxed, CommandLanguage lang)
    {
        int added = 0;
        int alreadyOwned = 0;
        int failed = 0;
        int upgraded = 0;
        int total;
        IReadOnlyList<Handlers.PublicTalentHandler.ExtraItem> affinityKeys;

        lock (AccountLock.For(uid))
        {
            AccountEntity account = accountService.GetByUid(uid)
                ?? throw new InvalidOperationException($"Account '{uid}' not found.");
            bool isFresh = accountState.Get<bool?>(uid, FreshStartOptions.StateKey) ?? FreshStartOptions.IsFresh(uid);
            int defaultLevel = maxed ? 60 : Math.Clamp((int)playerLevel.GetGunLevelCap(uid), 1, 60);
            uint defaultGrade = maxed || !isFresh ? 6u : 0u;

            HashSet<uint> owned = account.Guns.Select(g => g.GunId).ToHashSet();
            foreach (GunData data in tableService.GetTable<GunData>().Where(d => d.Id != 0))
            {
                if (owned.Contains(data.Id))
                {
                    alreadyOwned++;
                    continue;
                }

                try
                {
                    GunEntity gun = GunService.CreateDefault(data, defaultLevel, grade: defaultGrade);
                    gunService.AddGun(uid, gun);
                    owned.Add(data.Id);
                    added++;
                }
                catch (Exception ex)
                {
                    failed++;
                    ctx.Logger.LogWarning(ex, "GiveAllDolls: failed to add gun {GunId} for uid {Uid}", data.Id, uid);
                }
            }

            if (maxed)
            {
                foreach (GunEntity gun in account.Guns)
                {
                    bool changed = false;
                    if (gun.Level < 60) { gun.Level = 60; changed = true; }
                    uint cls = GunService.ClassForLevel(gun.Level);
                    if (gun.GunClass < cls) { gun.GunClass = cls; changed = true; }
                    if (gun.Grade < 6u) { gun.Grade = 6u; changed = true; }
                    if (changed) upgraded++;
                }
            }

            gunService.Save();
            gunService.RepairWeaponOwners(uid);
            inventoryService.AddAll<CostumeEntity>(uid);
            inventoryService.AddAll<CostumePartEntity>(uid);
            total = account.Guns.Count;
            affinityKeys = loveBackfill.GrantAffinityKeys(uid, account.Guns.Select(g => g.GunId));
        }

        // Send weapons BEFORE dolls (A-147), then achievements & index so barracks never freezes.
        ctx.Connection!.SendAutoEncrypted(BuildWeaponResponse(uid));
        ctx.Connection.SendAutoEncrypted(gunList.Build(uid));
        ctx.Connection.SendAutoEncrypted(new SC_CommonQuestCountUpdate { Counters = achievements.Counters(uid) });
        foreach (var key in affinityKeys)
            ctx.Connection.SendAutoEncrypted(new SC_NewPublicTalentSkillItem
            {
                PublicSkillItem = Handlers.PublicTalentHandler.ToProto(key.Id, key.StcId, 0)
            });
        ctx.Connection.SendAutoEncrypted(indexList.Build(uid));

        ctx.Reply(maxed
            ? CommandLang.Format(
                lang,
                $"全部角色发放完成：新增 {added} 名，已有 {alreadyOwned} 名，失败 {failed} 名（当前共 {total} 名）；本次满级满椎强化 {upgraded} 名，同步解锁时装并新增 {affinityKeys.Count} 个契合共键。",
                $"All dolls processed: {added} added, {alreadyOwned} already owned, {failed} failed ({total} total); {upgraded} maxed to Lv.60 V6, costumes unlocked, +{affinityKeys.Count} affinity key(s).",
                $"全人形配布完了：新規 {added} 体・所持済 {alreadyOwned} 体・失敗 {failed} 体（計 {total} 体）。{upgraded} 体を Lv.60・6 凸に強化、衣装解放・契合キー +{affinityKeys.Count} 個。",
                $"Muñecas procesadas: {added} añadidas, {alreadyOwned} ya poseídas, {failed} fallidas ({total} en total); {upgraded} subidas a Nv.60 V6, trajes desbloqueados y +{affinityKeys.Count} llave(s) de afinidad.")
            : CommandLang.Format(
                lang,
                $"全部角色发放完成：新增 {added} 名，已有 {alreadyOwned} 名，失败 {failed} 名（当前共 {total} 名）；同步解锁时装并新增 {affinityKeys.Count} 个契合共键。如需全员 60 级 6 椎请输入 /give dolls max。",
                $"All dolls processed: {added} added, {alreadyOwned} already owned, {failed} failed ({total} total); costumes unlocked, +{affinityKeys.Count} affinity key(s). Use /give dolls max for Lv.60 V6.",
                $"全人形配布完了：新規 {added} 体・所持済 {alreadyOwned} 体・失敗 {failed} 体（計 {total} 体）。衣装解放・契合キー +{affinityKeys.Count} 個。全員 Lv.60・6 凸にするには /give dolls max。",
                $"Muñecas procesadas: {added} añadidas, {alreadyOwned} ya poseídas, {failed} fallidas ({total} en total); trajes desbloqueados y +{affinityKeys.Count} llave(s). Usa /give dolls max para Nv.60 V6."));
    }

    private void GiveSignatureWeapons(CommandContext ctx, uint uid, bool maxed, CommandLanguage lang)
    {
        int created = 0;
        int reusedFromBag = 0;
        int alreadyEquipped = 0;
        int skippedOrFailed = 0;
        int upgraded = 0;

        Dictionary<uint, uint> weaponRanks = tableService.GetTable<GunWeaponData>()
            .Where(w => w.Id != 0)
            .GroupBy(w => w.Id)
            .ToDictionary(g => g.Key, g => TableFields.U(g.First(), 11));
        Dictionary<uint, GunData> gunTable = tableService.GetTable<GunData>()
            .Where(g => g.Id != 0)
            .GroupBy(g => g.Id)
            .ToDictionary(g => g.Key, g => g.First());

        lock (AccountLock.For(uid))
        {
            AccountEntity account = accountService.GetByUid(uid)
                ?? throw new InvalidOperationException($"Account '{uid}' not found.");
            int weaponCap = Math.Clamp((int)playerLevel.GetWeaponLevelCap(uid), 1, 60);

            foreach (GunEntity gun in account.Guns.ToList())
            {
                try
                {
                    if (!gunTable.TryGetValue(gun.GunId, out GunData? gunData))
                    {
                        skippedOrFailed++;
                        continue;
                    }

                    uint sigId = ResolveSignatureWeaponId(gunData, weaponRanks);
                    if (sigId == 0)
                    {
                        skippedOrFailed++;
                        continue;
                    }

                    WeaponEntity? current = gun.WeaponId != 0
                        ? account.Weapons.FirstOrDefault(w => w.Id == gun.WeaponId)
                        : null;

                    WeaponEntity targetWeapon;
                    if (current is not null && current.WeaponId == sigId)
                    {
                        targetWeapon = current;
                        alreadyEquipped++;
                    }
                    else
                    {
                        if (current is not null && current.GunId == gun.GunId)
                            current.GunId = 0;

                        WeaponEntity? spare = account.Weapons
                            .Where(w => w.WeaponId == sigId && w.GunId == 0)
                            .OrderByDescending(w => w.BreakTimes)
                            .ThenByDescending(w => w.Level)
                            .FirstOrDefault();

                        if (spare is not null)
                        {
                            targetWeapon = spare;
                            targetWeapon.GunId = gun.GunId;
                            reusedFromBag++;
                        }
                        else
                        {
                            int lv = maxed ? 60 : Math.Clamp(gun.Level, 1, weaponCap);
                            targetWeapon = new WeaponEntity
                            {
                                WeaponId = sigId,
                                Level = lv,
                                CurExp = 0,
                                BreakTimes = maxed ? 6 : 1,
                                GunId = gun.GunId,
                                Flags = 0,
                                EquippedSkinId = 0,
                                EquippedModIds = [],
                                TimeCreated = DateTime.UtcNow,
                            };
                            account.Weapons.Add(targetWeapon);
                            gunService.Save();
                            created++;
                        }

                        gun.WeaponId = targetWeapon.Id;
                    }

                    if (maxed)
                    {
                        bool changed = false;
                        if (targetWeapon.Level < 60) { targetWeapon.Level = 60; changed = true; }
                        if (targetWeapon.BreakTimes < 6) { targetWeapon.BreakTimes = 6; changed = true; }
                        if (changed) upgraded++;
                    }
                }
                catch (Exception ex)
                {
                    skippedOrFailed++;
                    ctx.Logger.LogWarning(ex, "GiveSignatureWeapons: failed for gun {GunId} uid {Uid}", gun.GunId, uid);
                }
            }

            gunService.Save();
            gunService.RepairWeaponOwners(uid);
        }

        // Push weapons BEFORE dolls (A-147), then collection index.
        ctx.Connection!.SendAutoEncrypted(BuildWeaponResponse(uid));
        ctx.Connection.SendAutoEncrypted(gunList.Build(uid));
        ctx.Connection.SendAutoEncrypted(indexList.Build(uid));

        ctx.Reply(maxed
            ? CommandLang.Format(
                lang,
                $"全角色专武配备完成：新发放并装备 {created} 把，复用背包已有专武 {reusedFromBag} 把，原本已装备 {alreadyEquipped} 名，跳过/失败 {skippedOrFailed} 名；本次满级 6 精强化 {upgraded} 把。",
                $"Signature weapons done: {created} created & equipped, {reusedFromBag} reused from bag, {alreadyEquipped} already equipped, {skippedOrFailed} skipped/failed; {upgraded} upgraded to Lv.60 R6.",
                $"専用武器装備完了：新規配布＆装備 {created} 本・所持品から装備 {reusedFromBag} 本・装備済 {alreadyEquipped} 体・スキップ/失敗 {skippedOrFailed} 体（{upgraded} 本を Lv.60・完凸に強化）。",
                $"Armas insignia listas: {created} creadas y equipadas, {reusedFromBag} reutilizadas de la mochila, {alreadyEquipped} ya equipadas, {skippedOrFailed} omitidas/fallidas; {upgraded} subidas a Nv.60 R6.")
            : CommandLang.Format(
                lang,
                $"全角色专武配备完成：新发放并装备 {created} 把，复用背包已有专武 {reusedFromBag} 把，原本已装备 {alreadyEquipped} 名，跳过/失败 {skippedOrFailed} 名（金色人形配 5★ 专武，紫色人形配 4★ 专武）。如需全满级 6 精请输入 /give sigweapons max。",
                $"Signature weapons done: {created} created & equipped, {reusedFromBag} reused from bag, {alreadyEquipped} already equipped, {skippedOrFailed} skipped/failed (5★ for SSR, 4★ for SR). Use /give sigweapons max for Lv.60 R6.",
                $"専用武器装備完了：新規配布＆装備 {created} 本・所持品から装備 {reusedFromBag} 本・装備済 {alreadyEquipped} 体・スキップ/失敗 {skippedOrFailed} 体。全て Lv.60・完凸にするには /give sigweapons max。",
                $"Armas insignia listas: {created} creadas y equipadas, {reusedFromBag} reutilizadas, {alreadyEquipped} ya equipadas, {skippedOrFailed} omitidas/fallidas. Usa /give sigweapons max para Nv.60 R6."));
    }

    private static uint ResolveSignatureWeaponId(GunData gunData, IReadOnlyDictionary<uint, uint> weaponRanks)
    {
        uint f24 = TableFields.U(gunData, 24);
        if (f24 != 0 && weaponRanks.ContainsKey(f24))
            return f24;

        uint best = 0;
        uint bestRank = 0;
        foreach (uint wid in TableFields.List(gunData, 25))
        {
            if (weaponRanks.TryGetValue(wid, out uint rank) && rank > bestRank)
            {
                best = wid;
                bestRank = rank;
            }
        }
        if (best != 0)
            return best;

        uint fallback = GunService.GetDefaultWeaponId(gunData);
        return fallback != 0 && weaponRanks.ContainsKey(fallback) ? fallback : 0;
    }

    private void GiveSingleCurrency(
        CommandContext ctx,
        uint uid,
        uint itemId,
        int amount,
        string nameZh,
        string nameEn,
        string nameJa,
        string nameEs,
        CommandLanguage lang)
    {
        int before;
        int after;
        bool ok;
        List<IMessage> messages = [];
        lock (AccountLock.For(uid))
        {
            before = resourceService.GetBalance(uid, itemId);
            ok = rewards.Grant(uid, itemId, amount, messages).Granted;
            after = resourceService.GetBalance(uid, itemId);
        }

        if (messages.Count > 0)
            ctx.Connection!.SendAutoEncrypted(messages.ToArray());

        ctx.Reply(ok
            ? CommandLang.Format(
                lang,
                $"发放成功：{nameZh} +{amount:N0}（当前余额：{before:N0} -> {after:N0}）。",
                $"Granted {nameEn} +{amount:N0} (balance: {before:N0} -> {after:N0}).",
                $"配布完了：{nameJa} +{amount:N0}（残高：{before:N0} -> {after:N0}）。",
                $"Entregado {nameEs} +{amount:N0} (saldo: {before:N0} -> {after:N0}).")
            : CommandLang.Format(
                lang,
                $"发放失败：{nameZh}（ID {itemId}）未能写入，请查看服务端日志。",
                $"Failed to grant {nameEn} (ID {itemId}); check server logs.",
                $"配布失敗：{nameJa}（ID {itemId}）を付与できませんでした。",
                $"No se pudo entregar {nameEs} (ID {itemId}); revisa los logs del servidor."));
    }

    private void GiveAllGachaTickets(CommandContext ctx, uint uid, int amount, CommandLanguage lang)
    {
        HashSet<uint> validItems = tableService.GetTable<ItemData>()
            .Where(i => i.Id != 0)
            .Select(i => i.Id)
            .ToHashSet();

        HashSet<uint> ticketIds = new(BaseGachaTicketIds);
        foreach (GachaData banner in tableService.GetTable<GachaData>())
        {
            if (banner.Cost != 0)
                ticketIds.Add(banner.Cost);
        }

        List<uint> succeeded = [];
        List<uint> failed = [];
        List<IMessage> messages = [];
        lock (AccountLock.For(uid))
        {
            foreach (uint id in ticketIds.Where(validItems.Contains).OrderBy(id => id))
            {
                if (rewards.Grant(uid, id, amount, messages).Granted)
                    succeeded.Add(id);
                else
                    failed.Add(id);
            }
        }

        if (messages.Count > 0)
            ctx.Connection!.SendAutoEncrypted(messages.ToArray());

        string okIds = string.Join(", ", succeeded);
        string failNote = failed.Count > 0 ? $" [{string.Join(", ", failed)}]" : string.Empty;
        ctx.Reply(CommandLang.Format(
            lang,
            $"全部抽卡资源发放完成：成功 {succeeded.Count} 种，失败 {failed.Count} 种{failNote}（每种 +{amount:N0}；含常驻池访问许可 12、限定角色/武器专访许可 45、采购许可 30、时装池新装许可 271 等：{okIds}）。",
            $"All gacha tickets processed: {succeeded.Count} granted (+{amount:N0} each), {failed.Count} failed{failNote} (Standard 12, Limited Doll/Weapon 45, Procurement 30, Outfit 271, etc.: {okIds}).",
            $"全ガチャ券配布完了：成功 {succeeded.Count} 種（各 +{amount:N0}）・失敗 {failed.Count} 種{failNote}（恒常 12・限定キャラ/武器 45・調達 30・衣装 271 など：{okIds}）。",
            $"Boletos de gacha procesados: {succeeded.Count} entregados (+{amount:N0} c/u), {failed.Count} fallidos{failNote} (Estándar 12, Limitado personaje/arma 45, Adquisición 30, Trajes 271, etc.: {okIds})."));
    }

    private SC_GunWeapons BuildWeaponResponse(uint uid)
    {
        SC_GunWeapons response = new();
        foreach (WeaponEntity weapon in inventoryService.GetPlayerInventory<WeaponEntity>(uid))
        {
            response.Weapons.Add(weapon.ToProtoWeapon(WeaponModSkins.Of(accountState, uid, weapon.Id)));
            if (weapon.GunId != 0)
                response.FEDCFGGDNBN[weapon.Id] = weapon.GunId;
        }
        return response;
    }

    private static void ReplyInvalidAmount(CommandContext ctx, string raw, int max, CommandLanguage lang)
    {
        ctx.Reply(CommandLang.Format(
            lang,
            $"数量参数无效：'{raw}'。请输入 1 到 {max:N0} 之间的正整数（或省略使用默认值）。",
            $"Invalid amount '{raw}'. Enter a positive integer between 1 and {max:N0} (or omit for default).",
            $"数量指定が無効です：'{raw}'。1〜{max:N0} の正の整数を入力してください（省略時は既定値）。",
            $"Cantidad no válida '{raw}'. Introduce un entero entre 1 y {max:N0} (u omítelo para el valor por defecto)."));
    }

    private static void ReplyUsage(CommandContext ctx, CommandLanguage lang)
    {
        ctx.Reply(CommandLang.Format(
            lang,
            "用法：\n"
            + "• /give dolls [max] — 发放全部角色（加 max 全员 60 级 6 椎）\n"
            + "• /give sigweapons [max] — 给所有已拥有角色发放并装备专属武器（加 max 满级 6 精）\n"
            + "• /give collapse [数量] — 发放坍塌晶条（默认 50000）\n"
            + "• /give gacha [数量] — 发放全部抽卡券（常驻/限定角色与武器/时装池，默认各 100）\n"
            + "• /give credit [数量] — 发放信用币（默认 50000）\n"
            + "• /give gold [数量] — 发放萨狄斯金（默认 1000000）",
            "Usage:\n"
            + "• /give dolls [max] — Grant all dolls (add 'max' for Lv.60 V6)\n"
            + "• /give sigweapons [max] — Grant & equip signature weapons for all owned dolls ('max' for Lv.60 R6)\n"
            + "• /give collapse [amount] — Grant Collapse Pieces (default 50000)\n"
            + "• /give gacha [amount] — Grant all gacha tickets (standard/limited doll & weapon/outfit, default 100 each)\n"
            + "• /give credit [amount] — Grant Credit Tokens (default 50000)\n"
            + "• /give gold [amount] — Grant Sardis Gold (default 1000000)",
            "使用法：\n"
            + "• /give dolls [max] — 全人形を配布（max 付きで Lv.60・6 凸）\n"
            + "• /give sigweapons [max] — 所持中の全人形に専用武器を配布＆装備（max 付きで Lv.60・完凸）\n"
            + "• /give collapse [数量] — コーラップスピースを配布（既定 50000）\n"
            + "• /give gacha [数量] — 全ガチャ券を配布（恒常/限定キャラ・武器/衣装、既定各 100）\n"
            + "• /give credit [数量] — クレジットトークンを配布（既定 50000）\n"
            + "• /give gold [数量] — サルディスゴールドを配布（既定 1000000）",
            "Uso:\n"
            + "• /give dolls [max] — Dar todas las muñecas ('max' para Nv.60 V6)\n"
            + "• /give sigweapons [max] — Dar y equipar el arma insignia de cada muñeca ('max' para Nv.60 R6)\n"
            + "• /give collapse [cantidad] — Dar Piezas de Colapso (por defecto 50000)\n"
            + "• /give gacha [cantidad] — Dar todos los boletos de gacha (estándar/limitado/arma/traje, 100 c/u)\n"
            + "• /give credit [cantidad] — Dar Créditos (por defecto 50000)\n"
            + "• /give gold [cantidad] — Dar Oro Sardis (por defecto 1000000)"));
    }

    private static (string? Target, string? Second) ResolveArgs(
        IReadOnlyDictionary<string, string> rawArgs,
        string? namedTarget,
        string? namedAmount)
    {
        List<string> positional = [];
        foreach (var (key, value) in rawArgs)
        {
            if (key.Equals("target", StringComparison.OrdinalIgnoreCase)
                || key.Equals("amount", StringComparison.OrdinalIgnoreCase))
                continue;

            positional.Add(string.Equals(value, "true", StringComparison.OrdinalIgnoreCase) ? key : value);
        }

        string? t = !string.IsNullOrWhiteSpace(namedTarget) ? namedTarget : positional.ElementAtOrDefault(0);
        string? a = !string.IsNullOrWhiteSpace(namedAmount) ? namedAmount
            : (!string.IsNullOrWhiteSpace(namedTarget) ? positional.ElementAtOrDefault(0) : positional.ElementAtOrDefault(1));
        return (t, a);
    }

    private static bool IsMaxFlag(string? value) =>
        string.Equals(value, "max", StringComparison.OrdinalIgnoreCase)
        || string.Equals(value, "full", StringComparison.OrdinalIgnoreCase);

    private static bool TryParseAmount(string? raw, int defaultAmount, int maxAmount, out int amount)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            amount = defaultAmount;
            return true;
        }

        if (int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out int n) && n > 0 && n <= maxAmount)
        {
            amount = n;
            return true;
        }

        amount = 0;
        return false;
    }
}
