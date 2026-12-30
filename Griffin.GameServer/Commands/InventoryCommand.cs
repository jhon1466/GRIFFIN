using Griffin.Command;
using Griffin.Common.Proto;
using Griffin.Common.Table;
using Griffin.Database.Entities;
using Griffin.GameServer.Extensions;
using Griffin.GameServer.Services;

namespace Griffin.GameServer.Commands;

[Command(
    "inventory",
    "Desbloqueo masivo: addall entrega todo (muñecas, armas, módulos, trajes, objetos y monedas); provision solo rellena objetos faltantes o en 0",
    "inventory addall [type] | inventory provision",
    CommandSource.Client,
    DescriptionEn = "Bulk unlock & refill: addall grants ALL dolls/weapons/mods/skins/costumes/items & refills currencies (or one category); provision only fills missing/0 base items",
    DescriptionZh = "全图鉴批量发放：addall 一键解锁全角色/武器/配件/涂装/时装/道具并补满所有货币（也可加分类单发）；provision 仅补全数量为 0 的基础道具（不改已有余额、不强发新角色）",
    DescriptionJa = "所持品の一括解放：addall で全人形・武器・付属品・衣装・アイテム・通貨を一括配布（カテゴリ単体指定も可）；provision は不足/0 の基礎アイテムのみ補充")]
public sealed class InventoryCommand(IInventoryService inventoryService, ITableService tableService, IProvisioningService provisioning, IAccountStateService accountState, ILoveBackfillService loveBackfill, IGunService gunService, IGunListService gunList, IAchievementService achievements, IIndexListService indexList) : ICommand
{
    private const int ItemsPerResponse = 7000;

    private enum InventoryType
    {
        Gun,
        Weapon,
        WeaponMod,
        WeaponSkin,
        WeaponModSkin,
        Item,
        Costume,
        CostumePart,
        Background,
        AvgDuo,
    }

    private static readonly Dictionary<string, InventoryType> TypeAliases = new(StringComparer.OrdinalIgnoreCase)
    {
        ["gun"] = InventoryType.Gun,
        ["char"] = InventoryType.Gun,
        ["character"] = InventoryType.Gun,
        ["weapon"] = InventoryType.Weapon,
        ["weaponmod"] = InventoryType.WeaponMod,
        ["weaponskin"] = InventoryType.WeaponSkin,
        ["weaponmodskin"] = InventoryType.WeaponModSkin,
        ["item"] = InventoryType.Item,
        ["characterskin"] = InventoryType.Costume,
        ["costume"] = InventoryType.Costume,
        ["costumepart"] = InventoryType.CostumePart,
        ["background"] = InventoryType.Background,
        ["avgduo"] = InventoryType.AvgDuo,
    };

    [Argument(
        "provision",
        "Solo crea o sube desde 0 los objetos base faltantes (monedas, regalos, ingredientes, llaves, muebles); nunca reduce saldos positivos ni añade muñecas",
        pattern: "true",
        flags: ArgumentFlags.Optional | ArgumentFlags.IgnoreCase,
        DescriptionEn = "Only create or raise missing/zero base items (currencies, gifts, ingredients, keys, furniture); keeps positive balances and does not add dolls",
        DescriptionZh = "基础补给模式：只把缺失或数量为 0 的基础道具（货币、礼物、食材、互动钥匙、家具等）补齐；不改动已有正数余额，也不会发角色",
        DescriptionJa = "基礎補充モード：未所持または 0 の基礎アイテム（通貨・ギフト・食材・家具など）のみ補充し、既存の正残高や人形は変更しません")]
    public bool Provision { get; set; }

    [Argument(
        "addall",
        "Desbloquea todas las entradas de una categoría o de todo el juego (muñecas, armas, módulos, trajes, objetos, recursos, chips de apoyo y llaves de afinidad)",
        pattern: "true",
        flags: ArgumentFlags.Optional | ArgumentFlags.IgnoreCase,
        DescriptionEn = "Unlock everything in one category, or ALL categories at once (dolls, weapons, mods, skins, costumes, items, currencies, support chips & affinity keys)",
        DescriptionZh = "全解锁模式：直接加 /inventory addall 会一键发齐全部角色、武器、配件、涂装、时装、道具、货币、支援芯片和契合共键；也可在后面跟分类名只发一类",
        DescriptionJa = "全解放モード：/inventory addall で全人形・武器・付属品・衣装・アイテム・通貨・支援チップ・契合キーを一括配布（後ろにカテゴリ名指定も可）")]
    public bool AddAll { get; set; }

    [Argument(
        "type",
        "Categoría opcional para addall: gun | weapon | weaponmod | weaponskin | weaponmodskin | item | costume | costumepart | background | avgduo",
        pattern: "gun|char|character|weapon|weaponmod|weaponskin|weaponmodskin|item|characterskin|costume|costumepart|background|avgduo",
        flags: ArgumentFlags.Optional | ArgumentFlags.IgnoreCase,
        DescriptionEn = "Optional category for addall: gun (dolls), weapon, weaponmod, weaponskin, weaponmodskin, item (items+currencies), costume, costumepart, background, avgduo",
        DescriptionZh = "配合 addall 使用的可选分类：gun(全部人形) | weapon(武器) | weaponmod(配件) | weaponskin(武器涂装) | weaponmodskin(配件涂装) | item(道具与货币) | costume(时装) | costumepart(时装部件) | background(背景) | avgduo(双人剧情)",
        DescriptionJa = "addall 用の任意カテゴリ：gun(人形) | weapon(武器) | weaponmod(付属品) | weaponskin(武器塗装) | weaponmodskin(付属品塗装) | item(アイテム＆通貨) | costume(衣装) | costumepart(衣装パーツ) | background(背景) | avgduo(ペアストーリー)")]
    public string? Type { get; set; }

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

        uint accountUid = ctx.Connection.Account.Uid;

        if (Provision || ctx.RawArgs.ContainsKey("provision"))
        {
            ProvisionReport report = provisioning.Provision(accountUid, refill: false);
            if (report.ResourceUpdate is not null)
                ctx.Connection.SendAutoEncrypted(report.ResourceUpdate);
            SendInventoryResponses(ctx, [InventoryType.Item]);
            ctx.Reply(CommandLang.Format(
                lang,
                $"基础补给完成：新增 {report.ItemsAdded} 个道具，补齐 {report.ItemsRepaired} 个零数量道具，补齐 {report.ResourcesRepaired} 项零余额资源。",
                $"Provisioned: {report.ItemsAdded} item(s) added, {report.ItemsRepaired} raised from 0, {report.ResourcesRepaired} resource(s) raised from 0.",
                $"基礎補充完了：{report.ItemsAdded} 個のアイテムを追加、{report.ItemsRepaired} 個を 0 から補充、{report.ResourcesRepaired} 種の資源を 0 から補充しました。",
                $"Aprovisionado: {report.ItemsAdded} objeto(s) añadidos, {report.ItemsRepaired} subidos desde 0, {report.ResourcesRepaired} recurso(s) subidos desde 0."));
            return;
        }

        if (!AddAll && !ctx.RawArgs.ContainsKey("addall"))
        {
            ctx.Reply(CommandLang.Format(
                lang,
                "用法：/inventory addall [分类] 或 /inventory provision",
                "Usage: /inventory addall [type] | /inventory provision",
                "使用法：/inventory addall [カテゴリ] | /inventory provision",
                "Uso: /inventory addall [tipo] | /inventory provision"));
            return;
        }

        var requestedType = ResolveRequestedType(ctx.RawArgs, Type);
        InventoryType? inventoryType = null;
        if (!string.IsNullOrEmpty(requestedType))
        {
            if (!TypeAliases.TryGetValue(requestedType, out var resolvedType))
            {
                ctx.Reply(CommandLang.Format(
                    lang,
                    $"未知分类 '{requestedType}'。可选分类：gun|char|character|weapon|weaponmod|weaponskin|weaponmodskin|item|characterskin|costume|costumepart|background|avgduo",
                    $"Unknown type '{requestedType}'. Valid types: gun|char|character|weapon|weaponmod|weaponskin|weaponmodskin|item|characterskin|costume|costumepart|background|avgduo",
                    $"不明なカテゴリ '{requestedType}'。有効値：gun|char|character|weapon|weaponmod|weaponskin|weaponmodskin|item|characterskin|costume|costumepart|background|avgduo",
                    $"Tipo desconocido '{requestedType}'. Tipos válidos: gun|char|character|weapon|weaponmod|weaponskin|weaponmodskin|item|characterskin|costume|costumepart|background|avgduo"));
                return;
            }

            inventoryType = resolvedType;
        }

        // addall refills the objects and resources too (A-113): everything below the amount of its category goes back up to it
        if (requestedType is null || inventoryType == InventoryType.Item)
        {
            ProvisionReport refill = provisioning.Provision(accountUid, refill: true, full: true);
            if (refill.ResourceUpdate is not null)
                ctx.Connection.SendAutoEncrypted(refill.ResourceUpdate);
            ctx.Reply(CommandLang.Format(
                lang,
                $"资源与道具已补满：新增 {refill.ItemsAdded} 个，补充 {refill.ItemsRepaired} 个，补充资源 {refill.ResourcesRepaired} 项。",
                $"Resources and items refilled: {refill.ItemsAdded} added, {refill.ItemsRepaired} topped up, {refill.ResourcesRepaired} resource(s) topped up.",
                $"資源とアイテムを満タン補充：{refill.ItemsAdded} 個追加、{refill.ItemsRepaired} 個補充、資源 {refill.ResourcesRepaired} 種を補充しました。",
                $"Recursos y objetos rellenados: {refill.ItemsAdded} añadidos, {refill.ItemsRepaired} subidos, {refill.ResourcesRepaired} recurso(s) subidos."));
            // the client keeps the balances it was sent: without this the screens kept showing the old amounts until the next login
            SendInventoryResponses(ctx, [InventoryType.Item]);
        }

        if (requestedType is null || inventoryType == InventoryType.Item)
        {
            // the support chips of the heavy ordnance corps (base chips of 框架拓展, core chips): fresh-start accounts own none until now (R-76)
            accountState.Set<bool?>(accountUid, SupportChips.GrantedKey, true);
            ctx.Reply(CommandLang.Format(
                lang,
                "已发放火力支援小队支援芯片（重新打开对应界面即可生效）。",
                "Heavy ordnance support chips granted (reopen the screen to view them).",
                "重装部隊の支援チップを配布しました（該当画面を開き直すと反映されます）。",
                "Chips de apoyo del cuerpo de artillería pesada añadidos (vuelve a abrir la pantalla)."));
        }

        if (requestedType is null)
        {
            AddAllTypes(accountUid, ctx);
        }
        else
        {
            AddSingleType(accountUid, inventoryType!.Value, ctx);
        }
    }

    private static string? ResolveRequestedType(IReadOnlyDictionary<string, string> rawArgs, string? typedTypeArg)
    {
        if (!string.IsNullOrWhiteSpace(typedTypeArg))
            return typedTypeArg;

        foreach (var (key, value) in rawArgs)
        {
            if (key.Equals("addall", StringComparison.OrdinalIgnoreCase))
                continue;
            if (key.Equals("type", StringComparison.OrdinalIgnoreCase))
                continue;

            if (string.Equals(value, "true", StringComparison.OrdinalIgnoreCase))
                return key;

            return value;
        }

        return null;
    }

    private void AddAllTypes(uint accountUid, CommandContext ctx)
    {
        InventoryType[] types = Enum.GetValues<InventoryType>()
            .Where(type => type != InventoryType.Item)
            .ToArray();

        int totalAdded = 0;
        int totalExisting = 0;
        List<string> breakdown = [];
        foreach (InventoryType type in types)
        {
            int before = CountInventoryType(accountUid, type);
            AddInventoryType(accountUid, type);
            int after = CountInventoryType(accountUid, type);
            int added = Math.Max(0, after - before);
            totalAdded += added;
            totalExisting += before;
            breakdown.Add($"{type.ToString().ToLowerInvariant()}(+{added}/{after})");
        }

        SendInventoryResponses(ctx, types, silent: true);

        // affinity keys (契合键) of every owned doll: they are public talent keys, not inventory items, so the loop above misses them
        var keys = loveBackfill.GrantAffinityKeys(accountUid, gunService.GetPlayerGuns(accountUid).Select(g => g.GunId));
        foreach (var key in keys)
            ctx.Connection.SendAutoEncrypted(new SC_NewPublicTalentSkillItem { PublicSkillItem = Griffin.GameServer.Handlers.PublicTalentHandler.ToProto(key.Id, key.StcId, 0) });

        string detail = string.Join(", ", breakdown);
        ctx.Reply(CommandLang.Format(
            ctx.Language,
            $"全图鉴批量发放完成：本次新增 {totalAdded} 项，原有 {totalExisting} 项，另增 {keys.Count} 个契合共键。\n明细（+新增/总数）：{detail}\n⚠️ 提示：此命令属于测试全解锁功能，客户端界面数据已同步（如有红点或新内容未刷新，重登即可）。",
            $"Bulk unlock finished: +{totalAdded} added, {totalExisting} already owned, +{keys.Count} affinity key(s).\nDetails (+new/total): {detail}\n⚠ Note: bulk test command; client lists synced (relogin if any screen does not refresh).",
            $"一括解放完了：新規 +{totalAdded} 件・所持済 {totalExisting} 件・契合キー +{keys.Count} 個。\n内訳（+新規/合計）：{detail}\n⚠ 注意：テスト用一括解放コマンドです。反映されない画面がある場合は再ログインしてください。",
            $"Desbloqueo masivo completado: +{totalAdded} añadidos, {totalExisting} ya poseídos, +{keys.Count} llave(s) de afinidad.\nDetalle (+nuevos/total): {detail}\n⚠ Aviso: comando de prueba; vuelve a entrar si alguna pantalla no se actualiza."));
    }

    private void AddSingleType(uint accountUid, InventoryType type, CommandContext ctx)
    {
        int before = CountInventoryType(accountUid, type);
        AddInventoryType(accountUid, type);
        int after = CountInventoryType(accountUid, type);
        int added = Math.Max(0, after - before);
        SendInventoryResponses(ctx, [type], silent: true);

        string typeName = type.ToString().ToLowerInvariant();
        ctx.Reply(CommandLang.Format(
            ctx.Language,
            $"分类 {typeName} 发放完成：新增 {added} 项，已有 {before} 项（当前共 {after} 项），已同步客户端。",
            $"Category '{typeName}' updated: +{added} added, {before} already owned ({after} total), synced to client.",
            $"カテゴリ {typeName} 配布完了：新規 +{added} 件・所持済 {before} 件（計 {after} 件）、クライアント同期済み。",
            $"Categoría '{typeName}' actualizada: +{added} añadidos, {before} ya poseídos ({after} en total), sincronizado."));
    }

    private int CountInventoryType(uint accountUid, InventoryType type) => type switch
    {
        InventoryType.Gun => inventoryService.GetPlayerInventory<GunEntity>(accountUid).Length,
        InventoryType.Weapon => inventoryService.GetPlayerInventory<WeaponEntity>(accountUid).Length,
        InventoryType.WeaponMod => inventoryService.GetPlayerInventory<WeaponModEntity>(accountUid).Length,
        InventoryType.WeaponSkin => inventoryService.GetPlayerInventory<WeaponSkinEntity>(accountUid).Length,
        InventoryType.WeaponModSkin => inventoryService.GetPlayerInventory<WeaponModSkinEntity>(accountUid).Length,
        InventoryType.Item => inventoryService.GetPlayerInventory<ItemEntity>(accountUid).Length,
        InventoryType.Costume => inventoryService.GetPlayerInventory<CostumeEntity>(accountUid).Length,
        InventoryType.CostumePart => inventoryService.GetPlayerInventory<CostumePartEntity>(accountUid).Length,
        InventoryType.Background => inventoryService.GetPlayerInventory<BackgroundEntity>(accountUid).Length,
        InventoryType.AvgDuo => inventoryService.GetPlayerInventory<AvgDuoEntity>(accountUid).Length,
        _ => 0,
    };

    private void AddInventoryType(uint accountUid, InventoryType type)
    {
        switch (type)
        {
            case InventoryType.Gun:
                inventoryService.AddAll<GunEntity>(accountUid);
                break;
            case InventoryType.Weapon:
                inventoryService.AddAll<WeaponEntity>(accountUid);
                break;
            case InventoryType.WeaponMod:
                inventoryService.AddAll<WeaponModEntity>(accountUid);
                break;
            case InventoryType.WeaponSkin:
                inventoryService.AddAll<WeaponSkinEntity>(accountUid);
                break;
            case InventoryType.WeaponModSkin:
                inventoryService.AddAll<WeaponModSkinEntity>(accountUid);
                break;
            case InventoryType.Item:
                inventoryService.AddAll<ItemEntity>(accountUid);
                break;
            case InventoryType.Costume:
                inventoryService.AddAll<CostumeEntity>(accountUid);
                break;
            case InventoryType.CostumePart:
                inventoryService.AddAll<CostumePartEntity>(accountUid);
                break;
            case InventoryType.Background:
                inventoryService.AddAll<BackgroundEntity>(accountUid);
                break;
            case InventoryType.AvgDuo:
                inventoryService.AddAll<AvgDuoEntity>(accountUid);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(type), type, "Unsupported inventory type.");
        }
    }

    private void SendInventoryResponses(
        CommandContext ctx,
        IEnumerable<InventoryType> types,
        bool silent = false)
    {
        if (ctx.Connection?.Account is null)
            return;

        uint accountUid = ctx.Connection.Account.Uid;

        bool sendIndex = false;

        foreach (InventoryType type in types.Distinct())
        {
            switch (type)
            {
                case InventoryType.Gun:
                    ctx.Connection.SendAutoEncrypted(CreateGunResponse(accountUid));
                    ctx.Connection.SendAutoEncrypted(CreateGunAchievementCountSection(accountUid));
                    if (!silent) ctx.Reply(CommandLang.Inline(ctx.Language, "人形已更新。", "Dolls updated.", "人形を更新しました。", "Personajes actualizados."));
                    break;
                case InventoryType.Weapon:
                    ctx.Connection.SendAutoEncrypted(CreateWeaponResponse(accountUid));
                    if (!silent) ctx.Reply(CommandLang.Inline(ctx.Language, "武器已更新。", "Weapons updated.", "武器を更新しました。", "Armas actualizadas."));
                    break;
                case InventoryType.WeaponMod:
                    ctx.Connection.SendAutoEncrypted(CreateWeaponModResponse(accountUid));
                    if (!silent) ctx.Reply(CommandLang.Inline(ctx.Language, "武器配件已更新。", "Weapon mods updated.", "アタッチメントを更新しました。", "Módulos de arma actualizados."));
                    sendIndex = true;
                    break;
                case InventoryType.WeaponSkin:
                    ctx.Connection.SendAutoEncrypted(CreateWeaponSkinResponse(accountUid));
                    if (!silent) ctx.Reply(CommandLang.Inline(ctx.Language, "武器涂装已更新。", "Weapon skins updated.", "武器塗装を更新しました。", "Aspectos de arma actualizados."));
                    sendIndex = true;
                    break;
                case InventoryType.WeaponModSkin:
                case InventoryType.Costume:
                case InventoryType.CostumePart:
                case InventoryType.Background:
                    sendIndex = true;
                    break;
                case InventoryType.Item:
                    foreach (SC_Items response in CreateItemResponses(accountUid))
                        ctx.Connection.SendAutoEncrypted(response);
                    if (!silent) ctx.Reply(CommandLang.Inline(ctx.Language, "道具已更新。", "Items updated.", "アイテムを更新しました。", "Objetos actualizados."));
                    sendIndex = true;
                    break;
                case InventoryType.AvgDuo:
                    if (!silent) ctx.Reply(CommandLang.Inline(ctx.Language, "双人剧情已更新。", "Duo stories updated.", "ペアストーリーを更新しました。", "Historias en pareja actualizadas."));
                    sendIndex = true;
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(type), type, "Unsupported inventory type.");
            }
        }

        // the whole index, as at login (A-292): the items (avatars, frames, titles, name cards, themes, wallpapers...) belong to it too
        if (!sendIndex && !types.Contains(InventoryType.Item))
            return;

        // what the command grants comes already seen: otherwise the profile editor marks each one as read, one request at a time (A-293)
        if (types.Contains(InventoryType.Item))
            Handlers.IndexHandler.MarkReadMany(accountState, accountUid, inventoryService.GetPlayerInventory<ItemEntity>(accountUid)
                .Where(item => item.Count > 0 && IndexListService.SeenFlagTypes.Contains((uint)item.Type))
                .Select(item => Handlers.IndexHandler.Key((uint)item.Type, item.ItemId)));
        ctx.Connection.SendAutoEncrypted(indexList.Build(accountUid));
        if (!silent) ctx.Reply(CommandLang.Inline(ctx.Language, "图鉴已更新。", "Index updated.", "図鑑を更新しました。", "Índice actualizado."));
    }

    // every achievement the account has, with its progress, as at login (A-291): the old section listed only the "obtain the doll" ones, without
    // progress and with nothing of "doll reaches level N", so the talent tree (Mind Spiral) and the dormitory poses of the new dolls stayed
    // locked ("Muñeca nivel 1 alcanzado", "se desbloquea al nivel 20") although the dolls were level 60
    private Google.Protobuf.IMessage CreateGunAchievementCountSection(uint accountUid) =>
        new SC_CommonQuestCountUpdate { Counters = achievements.Counters(accountUid) };

    // the complete list, as at login: the client replaces its whole list with it (A-291)
    private SC_Guns CreateGunResponse(uint accountUid) => gunList.Build(accountUid);

    private SC_GunWeapons CreateWeaponResponse(uint accountUid)
    {
        SC_GunWeapons response = new();
        foreach (WeaponEntity weapon in inventoryService.GetPlayerInventory<WeaponEntity>(accountUid))
        {
            response.Weapons.Add(weapon.ToProtoWeapon(WeaponModSkins.Of(accountState, accountUid, weapon.Id)));

            if (weapon.GunId != 0)
                response.FEDCFGGDNBN[weapon.Id] = weapon.GunId;
        }

        return response;
    }

    private SC_GunWeaponMods CreateWeaponModResponse(uint accountUid)
    {
        SC_GunWeaponMods response = new();
        Dictionary<string, ModRefineState> allRefine = ModPolarity.All(accountState, accountUid);
        foreach (WeaponModEntity mod in inventoryService.GetPlayerInventory<WeaponModEntity>(accountUid))
            response.Mods.Add(ModPolarity.ToProto(tableService, allRefine, mod));

        return response;
    }

    private SC_GunWeaponSkinItems CreateWeaponSkinResponse(uint accountUid)
    {
        SC_GunWeaponSkinItems response = new();
        foreach (WeaponSkinEntity weaponSkin in inventoryService.GetPlayerInventory<WeaponSkinEntity>(accountUid))
            response.PGMKLGCFAOF[weaponSkin.WeaponSkinId] = 1;

        return response;
    }

    private IEnumerable<SC_Items> CreateItemResponses(uint accountUid)
    {
        ItemEntity[] items = inventoryService.GetPlayerInventory<ItemEntity>(accountUid)
            .Where(item => item.Type != ResourceService.ResourceItemType)
            .ToArray();
        if (items.Length == 0)
        {
            yield return new SC_Items();
            yield break;
        }

        for (int offset = 0; offset < items.Length; offset += ItemsPerResponse)
        {
            SC_Items response = new();
            int end = Math.Min(offset + ItemsPerResponse, items.Length);

            for (int i = offset; i < end; i++)
                response.Items[items[i].ItemId] = items[i].Count;

            yield return response;
        }
    }
}
