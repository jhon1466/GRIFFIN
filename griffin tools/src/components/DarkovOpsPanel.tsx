import { For, Show, createEffect, createMemo, createSignal } from 'solid-js';
import {
  Boxes, Check, Coins, Gift, LoaderCircle, Package, Plus, RefreshCw, Search, Shield, Sparkles, Trash2, Wrench, Zap,
} from 'lucide-solid';
import type { Language } from '../i18n';

export type DarkovCatalogItem = {
  id: number;
  name: string;
  itemType: number;
  rank: number;
  stackMax: number;
  durMax: number;
  isCurrency: boolean;
  isAttachment: boolean;
};

type DarkovSlotItem = {
  slot: number;
  uid: string;
  cfg: number;
  count: number;
  durCur: number;
  durMax: number;
  isModDur: boolean;
};

type DarkovCurrencyEntry = { id: number; count: number };

type DarkovProfileResponse = {
  uid: number;
  online: boolean;
  inRaid: boolean;
  level: number;
  exp: number;
  worldLevel: number;
  stashSlots: number;
  baseStashSlots: number;
  bagSlots: number;
  extraBagSlots: number;
  safeBoxSlots: number;
  attachmentSlots: number;
  currencies: DarkovCurrencyEntry[];
  stash: DarkovSlotItem[];
  bag: DarkovSlotItem[];
  safeBox: DarkovSlotItem[];
  attachmentStorage: DarkovSlotItem[];
  equip: DarkovSlotItem[];
};

type ContainerKey = 'stash' | 'bag' | 'safebox' | 'equip' | 'attachments';

const text = {
  zh: {
    accountBarTitle: '危区探遗 · 目标账号',
    accountBarHint: '输入 UID 并加载危区探遗存档后，下方道具发放、货币与库存编辑均会实时生效（离线或大厅内均支持）',
    uidLabel: '账号 UID',
    loadProfile: '加载存档',
    reloadCatalog: '刷新道具目录',
    inRaidWarn: '该账号当前正在局内战斗，修改已写入数据库，撤离返回大厅后生效。',
    onlineHint: '在线（大厅）：修改后将实时同步到游戏内。',
    offlineHint: '离线：修改已保存，下次登录生效。',
    grantTitle: '发放危区探遗道具',
    grantHint: '从服务器 EsItemData 全量目录搜索并添加到仓库、背包、保险箱、协算单元库或货币钱包',
    categoryLabel: '物品分类',
    catAll: '全部分类',
    catAmmo: '弹药 (307)',
    catArmor: '防具 / 头盔 / 背包 (305)',
    catMod: '武器配件 (306)',
    catMed: '医疗 / 针剂 / 散热 (313)',
    catGrenade: '投掷物 / 手雷 (301)',
    catPlate: '护甲组件 / 插板 (316)',
    catMat: '物资 / 材料 / 珍品 (302)',
    catCurrency: '危区货币 / 凭证 (304)',
    catKey: '门禁钥匙 (308)',
    catSpecial: '战术单元 / 蓝图 / 扩容 / 其他',
    searchLabel: '搜索道具名称或 ID',
    searchPlaceholder: '输入中文名或 ID，例如：王牌、传奇防弹、医疗、新克朗…',
    targetLabel: '发放位置',
    targetAuto: '自动分配（推荐：货币进钱包 / 协算单元进协算单元库 / 武器配件与其余道具进仓库）',
    targetStash: '仓库 (Stash)',
    targetBag: '背包 (Bag)',
    targetSafeBox: '保险箱 (SafeBox)',
    targetAttachments: '协算单元库 (AttachmentStorage)',
    qtyLabel: '数量',
    grantBtn: '发放到危区探遗',
    selectedNone: '请从上方列表点选一个危区探遗道具',
    catalogCount: '共 {shown} / {total} 项',
    catalogEmpty: '没有匹配的危区探遗道具（请先连接服务器）',
    profileTitle: '危区档案、货币与快捷补给',
    profileHint: '直接调整六大危区货币、探遗深度、阅历经验、仓库/保险箱/背包容量，或一键发放常用战备套件',
    statLevel: '阅历等级',
    statDepth: '探遗深度',
    statStash: '仓库占用',
    statBag: '背包占用',
    statSafe: '保险箱',
    statAtt: '协算单元库',
    currenciesTitle: '危区货币与凭证',
    worldLevelLabel: '探遗深度 (1–6)',
    expLabel: '阅历经验 (Exp)',
    stashSlotsLabel: '基础仓库格数 (50–350)',
    safeSlotsLabel: '保险箱格数 (1–9)',
    extraBagLabel: '永久背包扩容 (0–40)',
    saveProfileBtn: '保存档案与货币',
    quickKitsTitle: '快捷补给套件',
    kitCurrenciesBtn: '补满六大危区货币',
    kitTopGearBtn: '发放顶级战备套件（6 级甲/头/包 + 王牌穿甲弹 + 针剂）',
    kitConfirm: '确认向账号 {uid} 发放该危区探遗补给套件？',
    invTitle: '危区库存实时查看与编辑',
    invHint: '查看仓库、背包、保险箱、装备栏与协算单元库中的每一格道具，支持修改数量、满耐久修复与单格删除',
    tabStash: '仓库',
    tabBag: '背包',
    tabSafeBox: '保险箱',
    tabEquip: '装备栏',
    tabAttachments: '协算单元库',
    invFilterPlaceholder: '筛选当前容器内的物品名称或 ID…',
    clearContainerBtn: '清空当前容器',
    clearConfirm: '确定清空账号 {uid} 的【{container}】全部物品吗？请输入完整 UID {uid} 确认：',
    slotCol: '格 #{n}',
    durLabel: '耐久 {cur}/{max}',
    applyCountBtn: '改数量',
    repairBtn: '满修',
    deleteBtn: '删除',
    invEmpty: '当前容器为空，或尚未加载该账号的危区探遗存档。',
    uidInvalid: '请先输入有效的账号 UID。',
    selectItemErr: '请先在列表中选择一个危区探遗道具。',
    qtyInvalid: '请输入有效的正整数数量。',
    loadedNotice: '已加载 UID {uid} 的危区探遗存档（深度 {wl}，阅历 Lv.{lv}）。',
    grantedNotice: '已发放 {name} ×{count}。',
    profileSavedNotice: '危区探遗档案与货币已保存。',
    kitDoneNotice: '危区探遗补给套件已发放。',
    slotUpdatedNotice: '已更新格 #{slot}。',
    slotRemovedNotice: '已移除格 #{slot}。',
    containerClearedNotice: '已清空 {count} 格道具。',
  },
  en: {
    accountBarTitle: 'Darkov (Extraction) Target Account',
    accountBarHint: 'Enter a UID and load its Darkov profile to edit items, currencies, capacities and containers (pushes live when in lobby).',
    uidLabel: 'Account UID',
    loadProfile: 'Load profile',
    reloadCatalog: 'Reload catalog',
    inRaidWarn: 'Player is currently in a raid. Changes are saved to DB and apply after extraction.',
    onlineHint: 'Online (Lobby): changes sync live to the client.',
    offlineHint: 'Offline: changes are persisted for next login.',
    grantTitle: 'Grant Darkov item',
    grantHint: 'Search all EsItemData entries and grant to Stash, Bag, SafeBox, Attachments or Currency wallet',
    categoryLabel: 'Category',
    catAll: 'All categories',
    catAmmo: 'Ammo (307)',
    catArmor: 'Armor / Helmets / Bags (305)',
    catMod: 'Weapon Attachments (306)',
    catMed: 'Medical / Stims / Radiators (313)',
    catGrenade: 'Grenades (301)',
    catPlate: 'Armor Plates / Plugins (316)',
    catMat: 'Materials / Loot (302)',
    catCurrency: 'Currencies / Vouchers (304)',
    catKey: 'Keys (308)',
    catSpecial: 'Tactical / Blueprints / Expansion / Other',
    searchLabel: 'Search item name or ID',
    searchPlaceholder: 'Name or EsItemData ID…',
    targetLabel: 'Destination',
    targetAuto: 'Auto (Currencies→Wallet / Co-Compute Units→AttachmentStorage / Mods & Others→Stash)',
    targetStash: 'Stash',
    targetBag: 'Bag',
    targetSafeBox: 'SafeBox',
    targetAttachments: 'Co-Compute Storage (AttachmentStorage)',
    qtyLabel: 'Quantity',
    grantBtn: 'Grant to Darkov',
    selectedNone: 'Select a Darkov item from the list above',
    catalogCount: 'Showing {shown} / {total}',
    catalogEmpty: 'No matching Darkov items (connect to server first)',
    profileTitle: 'Darkov Profile, Currencies & Quick Kits',
    profileHint: 'Edit Darkov currencies, World Level (Depth), Exp, container capacities, or grant quick loadouts',
    statLevel: 'Darkov Lv.',
    statDepth: 'Depth',
    statStash: 'Stash',
    statBag: 'Bag',
    statSafe: 'SafeBox',
    statAtt: 'Attachments',
    currenciesTitle: 'Darkov Currencies & Vouchers',
    worldLevelLabel: 'World Level / Depth (1–6)',
    expLabel: 'Darkov Exp',
    stashSlotsLabel: 'Base Stash Slots (50–350)',
    safeSlotsLabel: 'SafeBox Slots (1–9)',
    extraBagLabel: 'Permanent Extra Bag Slots (0–40)',
    saveProfileBtn: 'Save Profile & Currencies',
    quickKitsTitle: 'One-Click Supply Kits',
    kitCurrenciesBtn: 'Max all 6 Darkov currencies',
    kitTopGearBtn: 'Grant Top Gear Kit (Lv.6 Armor/Helmet/Bag + Ace AP Ammo + Stims)',
    kitConfirm: 'Grant this Darkov kit to account {uid}?',
    invTitle: 'Darkov Container Inspector & Editor',
    invHint: 'Inspect Stash, Bag, SafeBox, Equip and Attachment Storage slots; adjust count, repair durability or delete',
    tabStash: 'Stash',
    tabBag: 'Bag',
    tabSafeBox: 'SafeBox',
    tabEquip: 'Equip',
    tabAttachments: 'Attachments',
    invFilterPlaceholder: 'Filter items in this container by name or ID…',
    clearContainerBtn: 'Clear container',
    clearConfirm: 'Clear ALL items in {container} for account {uid}? Type exact UID {uid} to confirm:',
    slotCol: 'Slot #{n}',
    durLabel: 'Dur {cur}/{max}',
    applyCountBtn: 'Set qty',
    repairBtn: 'Repair',
    deleteBtn: 'Remove',
    invEmpty: 'Container is empty, or load an account profile first.',
    uidInvalid: 'Enter a valid account UID first.',
    selectItemErr: 'Select a Darkov item from the list first.',
    qtyInvalid: 'Enter a valid positive quantity.',
    loadedNotice: 'Loaded Darkov profile for UID {uid} (Depth {wl}, Lv.{lv}).',
    grantedNotice: 'Granted {name} ×{count}.',
    profileSavedNotice: 'Darkov profile and currencies saved.',
    kitDoneNotice: 'Darkov supply kit granted.',
    slotUpdatedNotice: 'Updated slot #{slot}.',
    slotRemovedNotice: 'Removed slot #{slot}.',
    containerClearedNotice: 'Cleared {count} slots.',
  },
  es: {
    accountBarTitle: 'Cuenta objetivo de Darkov (Extracción)',
    accountBarHint: 'Indica el UID y carga su perfil de Darkov para editar ítems, monedas y contenedores.',
    uidLabel: 'UID de cuenta',
    loadProfile: 'Cargar perfil',
    reloadCatalog: 'Recargar catálogo',
    inRaidWarn: 'El jugador está en incursión. Los cambios se guardan en la base y se verán al extraer.',
    onlineHint: 'En línea (Lobby): los cambios se sincronizan al instante.',
    offlineHint: 'Desconectado: los cambios se aplicarán al entrar.',
    grantTitle: 'Entregar objeto de Darkov',
    grantHint: 'Busca en EsItemData y entrega a almacén, mochila, caja segura, accesorios o monedas',
    categoryLabel: 'Categoría',
    catAll: 'Todas',
    catAmmo: 'Munición (307)',
    catArmor: 'Armadura / Cascos / Mochilas (305)',
    catMod: 'Accesorios de arma (306)',
    catMed: 'Curación / Estimulantes (313)',
    catGrenade: 'Granadas (301)',
    catPlate: 'Placas de blindaje (316)',
    catMat: 'Materiales / Botín (302)',
    catCurrency: 'Monedas / Vales (304)',
    catKey: 'Llaves (308)',
    catSpecial: 'Táctico / Planos / Expansión / Otros',
    searchLabel: 'Buscar nombre o ID',
    searchPlaceholder: 'Nombre o ID de EsItemData…',
    targetLabel: 'Destino',
    targetAuto: 'Automático (Monedas / Accesorios / Almacén)',
    targetStash: 'Almacén (Stash)',
    targetBag: 'Mochila (Bag)',
    targetSafeBox: 'Caja segura (SafeBox)',
    targetAttachments: 'Almacén de accesorios',
    qtyLabel: 'Cantidad',
    grantBtn: 'Entregar a Darkov',
    selectedNone: 'Elige un objeto de Darkov de la lista superior',
    catalogCount: 'Mostrando {shown} / {total}',
    catalogEmpty: 'Sin resultados (conecta primero al servidor)',
    profileTitle: 'Perfil Darkov, monedas y kits rápidos',
    profileHint: 'Ajusta monedas, profundidad, experiencia y capacidad de contenedores o entrega un kit completo',
    statLevel: 'Nivel',
    statDepth: 'Profundidad',
    statStash: 'Almacén',
    statBag: 'Mochila',
    statSafe: 'Caja segura',
    statAtt: 'Accesorios',
    currenciesTitle: 'Monedas y vales de Darkov',
    worldLevelLabel: 'Profundidad (1–6)',
    expLabel: 'Experiencia Darkov',
    stashSlotsLabel: 'Ranuras base de almacén (50–350)',
    safeSlotsLabel: 'Ranuras de caja segura (1–9)',
    extraBagLabel: 'Expansión permanente de mochila (0–40)',
    saveProfileBtn: 'Guardar perfil y monedas',
    quickKitsTitle: 'Kits rápidos de suministro',
    kitCurrenciesBtn: 'Llenar las 6 monedas de Darkov',
    kitTopGearBtn: 'Entregar equipo máximo (Armadura/Casco/Mochila Nv.6 + Munición AP + Curas)',
    kitConfirm: '¿Entregar este kit de Darkov a la cuenta {uid}?',
    invTitle: 'Inspector y editor de inventario Darkov',
    invHint: 'Inspecciona almacén, mochila, caja segura, equipo y accesorios; ajusta cantidad, repara o borra',
    tabStash: 'Almacén',
    tabBag: 'Mochila',
    tabSafeBox: 'Caja segura',
    tabEquip: 'Equipo',
    tabAttachments: 'Accesorios',
    invFilterPlaceholder: 'Filtrar objetos en este contenedor…',
    clearContainerBtn: 'Vaciar contenedor',
    clearConfirm: '¿Vaciar TODOS los objetos de {container} en la cuenta {uid}? Escribe el UID {uid}:',
    slotCol: 'Ranura #{n}',
    durLabel: 'Dur {cur}/{max}',
    applyCountBtn: 'Fijar',
    repairBtn: 'Reparar',
    deleteBtn: 'Borrar',
    invEmpty: 'Contenedor vacío o perfil aún no cargado.',
    uidInvalid: 'Escribe un UID válido primero.',
    selectItemErr: 'Selecciona primero un objeto de Darkov.',
    qtyInvalid: 'Indica una cantidad positiva válida.',
    loadedNotice: 'Perfil Darkov de UID {uid} cargado (Prof. {wl}, Nv.{lv}).',
    grantedNotice: 'Entregado {name} ×{count}.',
    profileSavedNotice: 'Perfil y monedas de Darkov guardados.',
    kitDoneNotice: 'Kit de suministro Darkov entregado.',
    slotUpdatedNotice: 'Ranura #{slot} actualizada.',
    slotRemovedNotice: 'Ranura #{slot} eliminada.',
    containerClearedNotice: '{count} ranuras vaciadas.',
  },
  ja: {
    accountBarTitle: 'Darkov（危区探遺）対象アカウント',
    accountBarHint: 'UIDを入力してDarkovデータを読み込むと、アイテム付与・通貨・倉庫編集が即時反映されます。',
    uidLabel: 'アカウント UID',
    loadProfile: 'データ読込',
    reloadCatalog: 'カタログ更新',
    inRaidWarn: '出撃中のためDBに保存され、帰還後に反映されます。',
    onlineHint: 'オンライン（ロビー）：変更はリアルタイムに反映されます。',
    offlineHint: 'オフライン：次回ログイン時に反映されます。',
    grantTitle: 'Darkovアイテム付与',
    grantHint: 'EsItemData 全カタログから検索し、倉庫・バッグ・安全ボックス・アタッチメント庫・通貨へ付与',
    categoryLabel: 'カテゴリ',
    catAll: 'すべて',
    catAmmo: '弾薬 (307)',
    catArmor: '防具 / ヘルメット / バッグ (305)',
    catMod: '武器アタッチメント (306)',
    catMed: '回復 / 注射器 / 冷却 (313)',
    catGrenade: '投擲物 (301)',
    catPlate: '防具プレート (316)',
    catMat: '素材 / 戦利品 (302)',
    catCurrency: '通貨 / チケット (304)',
    catKey: '鍵 (308)',
    catSpecial: '戦術ユニット / 設計図 / 拡張 / その他',
    searchLabel: 'アイテム名または ID 検索',
    searchPlaceholder: '名称または EsItemData ID…',
    targetLabel: '付与先',
    targetAuto: '自動（通貨→ウォレット / アタッチメント→専用庫 / その他→倉庫）',
    targetStash: '倉庫 (Stash)',
    targetBag: 'バッグ (Bag)',
    targetSafeBox: '安全ボックス (SafeBox)',
    targetAttachments: 'アタッチメント庫',
    qtyLabel: '数量',
    grantBtn: 'Darkovへ付与',
    selectedNone: '上のリストからDarkovアイテムを選択してください',
    catalogCount: '{shown} / {total} 件表示',
    catalogEmpty: '一致するアイテムがありません（先にサーバー接続してください）',
    profileTitle: 'Darkovプロフィール・通貨・補給キット',
    profileHint: '6種類の通貨・探索深度・経験値・枠数を編集、または最強装備キットを一括付与',
    statLevel: '閲歴Lv',
    statDepth: '深度',
    statStash: '倉庫',
    statBag: 'バッグ',
    statSafe: '安全枠',
    statAtt: 'アタッチメント',
    currenciesTitle: 'Darkov通貨・チケット',
    worldLevelLabel: '探索深度 (1–6)',
    expLabel: '閲歴経験値 (Exp)',
    stashSlotsLabel: '基本倉庫枠 (50–350)',
    safeSlotsLabel: '安全ボックス枠 (1–9)',
    extraBagLabel: '恒久バッグ拡張 (0–40)',
    saveProfileBtn: 'プロフィールと通貨を保存',
    quickKitsTitle: 'ワンクリック補給キット',
    kitCurrenciesBtn: '6種類の通貨を最大補給',
    kitTopGearBtn: '最上位装備キット付与（Lv.6防具/ヘルメット/バッグ + 王牌徹甲弾 + 回復）',
    kitConfirm: 'アカウント {uid} にこのDarkovキットを付与しますか？',
    invTitle: 'Darkovインベントリ閲覧・編集',
    invHint: '倉庫・バッグ・安全ボックス・装備欄・アタッチメント庫を確認し、数量変更・修理・削除が可能',
    tabStash: '倉庫',
    tabBag: 'バッグ',
    tabSafeBox: '安全枠',
    tabEquip: '装備欄',
    tabAttachments: 'アタッチメント庫',
    invFilterPlaceholder: 'コンテナ内のアイテム名またはIDで絞り込み…',
    clearContainerBtn: 'コンテナを空にする',
    clearConfirm: 'アカウント {uid} の【{container}】をすべて空にしますか？UID {uid} を入力してください：',
    slotCol: '枠 #{n}',
    durLabel: '耐久 {cur}/{max}',
    applyCountBtn: '数量変更',
    repairBtn: '全修理',
    deleteBtn: '削除',
    invEmpty: 'コンテナが空か、まだデータを読み込んでいません。',
    uidInvalid: '有効なアカウント UID を入力してください。',
    selectItemErr: '先にDarkovアイテムを選択してください。',
    qtyInvalid: '有効な正の数量を入力してください。',
    loadedNotice: 'UID {uid} のDarkovデータを読み込みました（深度 {wl}、Lv.{lv}）。',
    grantedNotice: '{name} ×{count} を付与しました。',
    profileSavedNotice: 'Darkovプロフィールと通貨を保存しました。',
    kitDoneNotice: 'Darkov補給キットを付与しました。',
    slotUpdatedNotice: '枠 #{slot} を更新しました。',
    slotRemovedNotice: '枠 #{slot} を削除しました。',
    containerClearedNotice: '{count} 枠を削除しました。',
  },
} as const;

const RANK_COLORS: Record<number, string> = {
  1: 'border-white/15 text-ice-300 bg-white/[0.04]',
  2: 'border-emerald-400/30 text-emerald-300 bg-emerald-400/10',
  3: 'border-sky-400/35 text-sky-300 bg-sky-400/10',
  4: 'border-purple-400/40 text-purple-300 bg-purple-400/10',
  5: 'border-amber-400/45 text-amber-300 bg-amber-400/10',
  6: 'border-rose-400/50 text-rose-300 bg-rose-400/12',
};

const CURRENCY_FALLBACK_NAMES: Record<number, string> = {
  3041006: '新克朗',
  3041001: '空白密钥',
  3041002: '制造加急凭证',
  3041003: '赛季库扩容凭证',
  3041004: '遗失物回收信标',
  3041005: '深域交换筹码',
};

export default function DarkovOpsPanel(props: {
  language: Language;
  connected: boolean;
  busy: boolean;
  initialUid?: string;
  request: <T = unknown>(method: 'GET' | 'POST' | 'DELETE', path: string, body?: unknown) => Promise<T>;
  notify: (msg: string, error?: boolean) => void;
  setLastAction: (msg: string) => void;
}) {
  const t = (k: keyof typeof text.zh, params?: Record<string, string | number>) => {
    let s: string = text[props.language][k] ?? text.en[k];
    if (params) for (const [name, val] of Object.entries(params)) s = s.replaceAll(`{${name}}`, String(val));
    return s;
  };

  const [uid, setUid] = createSignal(props.initialUid || '');
  const [catalog, setCatalog] = createSignal<DarkovCatalogItem[]>([]);
  const [catalogLoading, setCatalogLoading] = createSignal(false);
  const [profile, setProfile] = createSignal<DarkovProfileResponse | null>(null);
  const [working, setWorking] = createSignal(false);

  // Grant item form
  const [category, setCategory] = createSignal<string>('all');
  const [search, setSearch] = createSignal('');
  const [selectedItemId, setSelectedItemId] = createSignal<number>(0);
  const [grantCount, setGrantCount] = createSignal('1');
  const [grantTarget, setGrantTarget] = createSignal('auto');

  // Profile & currencies draft
  const [draftWorldLevel, setDraftWorldLevel] = createSignal('1');
  const [draftExp, setDraftExp] = createSignal('0');
  const [draftStashSlots, setDraftStashSlots] = createSignal('50');
  const [draftSafeSlots, setDraftSafeSlots] = createSignal('1');
  const [draftExtraBag, setDraftExtraBag] = createSignal('0');
  const [draftCurrencies, setDraftCurrencies] = createSignal<Record<number, string>>({});

  // Container inspector
  const [activeContainer, setActiveContainer] = createSignal<ContainerKey>('stash');
  const [invSearch, setInvSearch] = createSignal('');
  const [slotCountDrafts, setSlotCountDrafts] = createSignal<Record<string, string>>({});

  const catalogById = createMemo(() => new Map(catalog().map((c) => [c.id, c])));
  const itemName = (cfg: number) => catalogById().get(cfg)?.name || CURRENCY_FALLBACK_NAMES[cfg] || `#${cfg}`;

  async function loadCatalog(silent = false) {
    if (!props.connected) return;
    setCatalogLoading(true);
    try {
      const res = await props.request<{ items?: DarkovCatalogItem[] }>('GET', 'darkov/catalog');
      setCatalog(Array.isArray(res?.items) ? res.items : []);
    } catch (e) {
      if (!silent) props.notify(String(e), true);
    } finally {
      setCatalogLoading(false);
    }
  }

  createEffect(() => {
    if (props.connected && catalog().length === 0) {
      void loadCatalog(true);
    }
  });

  function syncDraftsFromProfile(p: DarkovProfileResponse) {
    setDraftWorldLevel(String(p.worldLevel || 1));
    setDraftExp(String(p.exp || 0));
    setDraftStashSlots(String(p.baseStashSlots || 50));
    setDraftSafeSlots(String(p.safeBoxSlots || 1));
    setDraftExtraBag(String(p.extraBagSlots || 0));
    const curMap: Record<number, string> = {};
    for (const c of p.currencies) curMap[c.id] = String(c.count);
    setDraftCurrencies(curMap);
    setSlotCountDrafts({});
  }

  async function loadProfile(silent = false) {
    const nUid = Number(uid());
    if (!Number.isInteger(nUid) || nUid <= 0) return props.notify(t('uidInvalid'), true);
    setWorking(true);
    try {
      if (catalog().length === 0) await loadCatalog(true);
      const data = await props.request<DarkovProfileResponse>('GET', `accounts/${nUid}/darkov`);
      setProfile(data);
      syncDraftsFromProfile(data);
      props.setLastAction(`Darkov #${nUid} · Lv.${data.level}`);
      if (!silent) props.notify(t('loadedNotice', { uid: nUid, wl: data.worldLevel, lv: data.level }));
    } catch (e) {
      props.notify(String(e), true);
    } finally {
      setWorking(false);
    }
  }

  const filteredCatalog = createMemo(() => {
    const cat = category();
    const q = search().trim().toLowerCase();
    return catalog()
      .filter((it) => {
        if (cat === 'all') return true;
        if (cat === 'special') return ![301, 302, 304, 305, 306, 307, 308, 313, 316].includes(it.itemType);
        return String(it.itemType) === cat;
      })
      .filter((it) => !q || it.name.toLowerCase().includes(q) || String(it.id).includes(q))
      .slice(0, 250);
  });

  const selectedItem = createMemo(() => catalogById().get(selectedItemId()));

  async function grantDarkovItem(e: SubmitEvent) {
    e.preventDefault();
    const nUid = Number(uid());
    const item = selectedItem();
    const cnt = Number(grantCount());
    if (!Number.isInteger(nUid) || nUid <= 0) return props.notify(t('uidInvalid'), true);
    if (!item) return props.notify(t('selectItemErr'), true);
    if (!Number.isInteger(cnt) || cnt < 1 || cnt > 10_000_000) return props.notify(t('qtyInvalid'), true);
    setWorking(true);
    try {
      const res = await props.request<{ countAdded?: number }>('POST', `accounts/${nUid}/darkov/items`, {
        itemId: item.id,
        count: cnt,
        target: grantTarget(),
      });
      const added = res?.countAdded ?? cnt;
      props.setLastAction(`Darkov +${item.name} ×${added}`);
      props.notify(t('grantedNotice', { name: item.name, count: added }));
      await loadProfile(true);
    } catch (err) {
      props.notify(String(err), true);
    } finally {
      setWorking(false);
    }
  }

  async function saveDarkovProfile(e: SubmitEvent) {
    e.preventDefault();
    const nUid = Number(uid());
    if (!Number.isInteger(nUid) || nUid <= 0) return props.notify(t('uidInvalid'), true);
    const currencies: Record<string, number> = {};
    for (const [k, v] of Object.entries(draftCurrencies())) {
      const parsed = Number(v);
      if (Number.isFinite(parsed) && parsed >= 0) currencies[k] = Math.floor(parsed);
    }
    setWorking(true);
    try {
      await props.request('POST', `accounts/${nUid}/darkov/profile`, {
        worldLevel: Number(draftWorldLevel()) || 1,
        exp: Math.max(0, Number(draftExp()) || 0),
        stashSlots: Number(draftStashSlots()) || 50,
        safeBoxSlots: Number(draftSafeSlots()) || 1,
        extraBagSlots: Math.max(0, Number(draftExtraBag()) || 0),
        currencies,
      });
      props.setLastAction(`Darkov profile #${nUid} saved`);
      props.notify(t('profileSavedNotice'));
      await loadProfile(true);
    } catch (err) {
      props.notify(String(err), true);
    } finally {
      setWorking(false);
    }
  }

  async function runKit(kit: 'currencies' | 'top_gear') {
    const nUid = Number(uid());
    if (!Number.isInteger(nUid) || nUid <= 0) return props.notify(t('uidInvalid'), true);
    if (!window.confirm(t('kitConfirm', { uid: nUid }))) return;
    setWorking(true);
    try {
      await props.request('POST', `accounts/${nUid}/darkov/kit`, { kit });
      props.setLastAction(`Darkov kit:${kit} -> #${nUid}`);
      props.notify(t('kitDoneNotice'));
      await loadProfile(true);
    } catch (err) {
      props.notify(String(err), true);
    } finally {
      setWorking(false);
    }
  }

  const currentContainerItems = createMemo<DarkovSlotItem[]>(() => {
    const p = profile();
    if (!p) return [];
    const raw = activeContainer() === 'stash'
      ? p.stash
      : activeContainer() === 'bag'
        ? p.bag
        : activeContainer() === 'safebox'
          ? p.safeBox
          : activeContainer() === 'equip'
            ? p.equip
            : p.attachmentStorage;
    const q = invSearch().trim().toLowerCase();
    if (!q) return raw;
    return raw.filter((s) => itemName(s.cfg).toLowerCase().includes(q) || String(s.cfg).includes(q) || String(s.slot) === q);
  });

  async function updateSlot(slotItem: DarkovSlotItem, opts: { count?: number; repair?: boolean }) {
    const nUid = Number(uid());
    if (!Number.isInteger(nUid) || nUid <= 0) return;
    setWorking(true);
    try {
      await props.request('POST', `accounts/${nUid}/darkov/items/update`, {
        container: activeContainer(),
        slot: slotItem.slot,
        count: opts.count,
        repair: opts.repair,
      });
      props.notify(t('slotUpdatedNotice', { slot: slotItem.slot }));
      await loadProfile(true);
    } catch (err) {
      props.notify(String(err), true);
    } finally {
      setWorking(false);
    }
  }

  async function removeSlot(slot: number) {
    const nUid = Number(uid());
    if (!Number.isInteger(nUid) || nUid <= 0) return;
    setWorking(true);
    try {
      await props.request('POST', `accounts/${nUid}/darkov/items/remove`, {
        container: activeContainer(),
        slot,
      });
      props.notify(t('slotRemovedNotice', { slot }));
      await loadProfile(true);
    } catch (err) {
      props.notify(String(err), true);
    } finally {
      setWorking(false);
    }
  }

  async function clearContainer() {
    const nUid = Number(uid());
    if (!Number.isInteger(nUid) || nUid <= 0) return props.notify(t('uidInvalid'), true);
    const labelMap: Record<ContainerKey, string> = {
      stash: t('tabStash'),
      bag: t('tabBag'),
      safebox: t('tabSafeBox'),
      equip: t('tabEquip'),
      attachments: t('tabAttachments'),
    };
    const typed = window.prompt(t('clearConfirm', { uid: nUid, container: labelMap[activeContainer()] }));
    if (typed !== String(nUid)) return;
    setWorking(true);
    try {
      const res = await props.request<{ removedSlots?: number }>('POST', `accounts/${nUid}/darkov/items/remove`, {
        container: activeContainer(),
        slot: -1,
        confirmUid: nUid,
      });
      props.notify(t('containerClearedNotice', { count: res?.removedSlots ?? 0 }));
      await loadProfile(true);
    } catch (err) {
      props.notify(String(err), true);
    } finally {
      setWorking(false);
    }
  }

  const slotDraftKey = (slot: number) => `${activeContainer()}:${slot}`;

  return (
    <div class="flex flex-col gap-4">
      {/* Shared Target Account Bar */}
      <section class="surface-card p-5">
        <div class="flex flex-wrap items-end justify-between gap-4">
          <div class="min-w-[260px] flex-1">
            <h3 class="card-title flex items-center gap-2"><Shield size={15} class="text-aqua-300"/> {t('accountBarTitle')}</h3>
            <p class="card-caption">{t('accountBarHint')}</p>
          </div>
          <form class="flex items-end gap-2" onSubmit={(e) => { e.preventDefault(); void loadProfile(false); }}>
            <label class="field-label !mb-0 w-36">
              {t('uidLabel')}
              <input class="input-field" inputmode="numeric" placeholder="2" value={uid()} onInput={(e) => setUid(e.currentTarget.value)}/>
            </label>
            <button type="submit" class="primary-button" disabled={!props.connected || props.busy || working()}>
              {working() ? <LoaderCircle class="animate-spin" size={14}/> : <RefreshCw size={14}/>} {t('loadProfile')}
            </button>
            <button type="button" class="quiet-button h-[39px]" disabled={!props.connected || catalogLoading()} onClick={() => void loadCatalog(false)}>
              {catalogLoading() ? <LoaderCircle class="animate-spin" size={14}/> : <Boxes size={14}/>} {t('reloadCatalog')} ({catalog().length})
            </button>
          </form>
        </div>

        <Show when={profile()}>{(p) => (
          <>
            <div class="mt-4 grid grid-cols-6 gap-2">
              <div class="metric-tile"><span>{t('statLevel')}</span><b>Lv.{p().level}</b></div>
              <div class="metric-tile"><span>{t('statDepth')}</span><b>{p().worldLevel}</b></div>
              <div class="metric-tile"><span>{t('statStash')}</span><b>{p().stash.length}/{p().stashSlots}</b></div>
              <div class="metric-tile"><span>{t('statBag')}</span><b>{p().bag.length}/{p().bagSlots}</b></div>
              <div class="metric-tile"><span>{t('statSafe')}</span><b>{p().safeBox.length}/{p().safeBoxSlots}</b></div>
              <div class="metric-tile"><span>{t('statAtt')}</span><b>{p().attachmentStorage.length}/{p().attachmentSlots}</b></div>
            </div>
            <div class={`mt-3 rounded-lg border px-3 py-2 text-[11px] ${p().inRaid ? 'border-amber-400/35 bg-amber-500/10 text-amber-200' : p().online ? 'border-emerald-400/25 bg-emerald-500/10 text-emerald-200' : 'border-white/[0.08] bg-white/[0.03] text-ice-300'}`}>
              {p().inRaid ? t('inRaidWarn') : p().online ? t('onlineHint') : t('offlineHint')}
            </div>
          </>
        )}</Show>
      </section>

      <div class="grid grid-cols-2 gap-4">
        {/* Card 01: Grant Darkov Item */}
        <form class="surface-card operation-card" onSubmit={grantDarkovItem}>
          <div class="operation-heading">
            <span class="operation-icon aqua"><Gift size={18}/></span>
            <div><h3>{t('grantTitle')}</h3><p>{t('grantHint')}</p></div>
            <span class="operation-number">D1</span>
          </div>

          <div class="grid grid-cols-2 gap-3">
            <label class="field-label">
              {t('categoryLabel')}
              <select class="input-field" value={category()} onChange={(e) => setCategory(e.currentTarget.value)}>
                <option value="all">{t('catAll')}</option>
                <option value="307">{t('catAmmo')}</option>
                <option value="305">{t('catArmor')}</option>
                <option value="306">{t('catMod')}</option>
                <option value="313">{t('catMed')}</option>
                <option value="301">{t('catGrenade')}</option>
                <option value="316">{t('catPlate')}</option>
                <option value="302">{t('catMat')}</option>
                <option value="304">{t('catCurrency')}</option>
                <option value="308">{t('catKey')}</option>
                <option value="special">{t('catSpecial')}</option>
              </select>
            </label>

            <label class="field-label">
              {t('searchLabel')}
              <div class="search-field">
                <Search size={14}/>
                <input placeholder={t('searchPlaceholder')} value={search()} onInput={(e) => setSearch(e.currentTarget.value)}/>
              </div>
            </label>
          </div>

          <div class="mb-2 flex items-center justify-between text-[10px] text-ice-500">
            <span>{t('catalogCount', { shown: filteredCatalog().length, total: catalog().length })}</span>
          </div>

          <div class="max-h-[260px] overflow-y-auto rounded-lg border border-white/[0.08] bg-[#131618] p-1.5">
            <Show when={filteredCatalog().length > 0} fallback={<div class="catalog-empty">{t('catalogEmpty')}</div>}>
              <For each={filteredCatalog()}>{(item) => {
                const active = () => selectedItemId() === item.id;
                const badgeClass = RANK_COLORS[item.rank] ?? RANK_COLORS[1];
                return (
                  <button
                    type="button"
                    class={`mb-1 flex w-full items-center gap-2 rounded-lg border px-2.5 py-2 text-left transition ${active() ? 'border-aqua-400 bg-aqua-400/15 text-white' : 'border-transparent bg-transparent text-ice-200 hover:bg-white/[0.05]'}`}
                    onClick={() => {
                      setSelectedItemId(item.id);
                      if (item.isCurrency) setGrantCount('10000');
                      else if (item.durMax > 0 || item.isAttachment || item.stackMax <= 1) setGrantCount('1');
                      else setGrantCount(String(item.stackMax));
                    }}
                  >
                    <span class={`rounded border px-1.5 py-0.5 text-[9px] font-bold ${badgeClass}`}>★{item.rank}</span>
                    <span class="min-w-0 flex-1 truncate text-[12px] font-semibold">{item.name}</span>
                    <span class="text-[10px] text-ice-500">
                      {item.isCurrency ? '💰' : item.durMax > 0 ? `🛡${item.durMax}` : `×${item.stackMax}`}
                    </span>
                    <code class="text-[10px] text-ice-500">#{item.id}</code>
                  </button>
                );
              }}</For>
            </Show>
          </div>

          <div class="selection-summary">
            <Show when={selectedItem()} fallback={<span>{t('selectedNone')}</span>}>{(item) => (
              <span>
                <b class="text-aqua-300">{item().name}</b> <small>#{item().id} · ★{item().rank}{item().durMax > 0 ? ` · Dur ${item().durMax}` : ` · Max ×${item().stackMax}`}</small>
              </span>
            )}</Show>
          </div>

          <div class="grid grid-cols-[1.35fr_.65fr] gap-3">
            <label class="field-label">
              {t('targetLabel')}
              <select class="input-field" value={grantTarget()} onChange={(e) => setGrantTarget(e.currentTarget.value)}>
                <option value="auto">{t('targetAuto')}</option>
                <option value="stash">{t('targetStash')}</option>
                <option value="bag">{t('targetBag')}</option>
                <option value="safebox">{t('targetSafeBox')}</option>
                <option value="attachments">{t('targetAttachments')}</option>
              </select>
            </label>
            <label class="field-label">
              {t('qtyLabel')}
              <input class="input-field" type="number" min="1" max="10000000" value={grantCount()} onInput={(e) => setGrantCount(e.currentTarget.value)}/>
            </label>
          </div>

          <div class="mb-3 flex flex-wrap gap-1.5">
            <For each={[1, 10, 60, 300, 10000]}>{(n) => (
              <button type="button" class="quiet-button !min-h-[26px] !px-2.5 !text-[10px]" onClick={() => setGrantCount(String(n))}>×{n.toLocaleString()}</button>
            )}</For>
          </div>

          <button type="submit" class="primary-button w-full" disabled={!props.connected || props.busy || working() || !selectedItem()}>
            <Plus size={15}/> {t('grantBtn')}
          </button>
        </form>

        {/* Card 02: Profile, Currencies & Quick Supply Kits */}
        <div class="surface-card operation-card flex flex-col justify-between">
          <div>
            <div class="operation-heading">
              <span class="operation-icon amber"><Coins size={18}/></span>
              <div><h3>{t('profileTitle')}</h3><p>{t('profileHint')}</p></div>
              <span class="operation-number">D2</span>
            </div>

            <form onSubmit={saveDarkovProfile}>
              <div class="mb-2 text-[10px] font-bold uppercase tracking-wider text-aqua-300">{t('currenciesTitle')}</div>
              <div class="mb-3 grid grid-cols-2 gap-2">
                <For each={[3041006, 3041001, 3041002, 3041003, 3041004, 3041005]}>{(cid) => (
                  <label class="field-label !mb-0">
                    <span class="truncate">{itemName(cid)} <span class="opacity-60">#{cid}</span></span>
                    <input
                      class="input-field"
                      type="number"
                      min="0"
                      value={draftCurrencies()[cid] ?? '0'}
                      onInput={(e) => setDraftCurrencies((prev) => ({ ...prev, [cid]: e.currentTarget.value }))}
                    />
                  </label>
                )}</For>
              </div>

              <div class="grid grid-cols-2 gap-2.5">
                <label class="field-label !mb-0">
                  {t('worldLevelLabel')}
                  <input class="input-field" type="number" min="1" max="6" value={draftWorldLevel()} onInput={(e) => setDraftWorldLevel(e.currentTarget.value)}/>
                </label>
                <label class="field-label !mb-0">
                  {t('expLabel')}
                  <input class="input-field" type="number" min="0" max="50000000" value={draftExp()} onInput={(e) => setDraftExp(e.currentTarget.value)}/>
                </label>
                <label class="field-label !mb-0">
                  {t('stashSlotsLabel')}
                  <input class="input-field" type="number" min="50" max="350" value={draftStashSlots()} onInput={(e) => setDraftStashSlots(e.currentTarget.value)}/>
                </label>
                <label class="field-label !mb-0">
                  {t('safeSlotsLabel')}
                  <input class="input-field" type="number" min="1" max="9" value={draftSafeSlots()} onInput={(e) => setDraftSafeSlots(e.currentTarget.value)}/>
                </label>
              </div>
              <label class="field-label mt-2.5">
                {t('extraBagLabel')}
                <input class="input-field" type="number" min="0" max="40" value={draftExtraBag()} onInput={(e) => setDraftExtraBag(e.currentTarget.value)}/>
              </label>

              <button type="submit" class="primary-button mt-2 w-full" disabled={!props.connected || props.busy || working()}>
                <Check size={15}/> {t('saveProfileBtn')}
              </button>
            </form>
          </div>

          <div class="mt-4 rounded-lg border border-aqua-400/20 bg-aqua-400/[0.05] p-3">
            <div class="mb-2 flex items-center gap-1.5 text-[11px] font-bold uppercase tracking-wider text-aqua-300">
              <Sparkles size={13}/> {t('quickKitsTitle')}
            </div>
            <div class="flex flex-col gap-2">
              <button type="button" class="secondary-button w-full" disabled={!props.connected || props.busy || working()} onClick={() => void runKit('currencies')}>
                <Coins size={14}/> {t('kitCurrenciesBtn')}
              </button>
              <button type="button" class="secondary-button w-full" disabled={!props.connected || props.busy || working()} onClick={() => void runKit('top_gear')}>
                <Zap size={14}/> {t('kitTopGearBtn')}
              </button>
            </div>
          </div>
        </div>

        {/* Card 03 (full width): Live Container Inspector & Editor */}
        <section class="surface-card operation-card col-span-2">
          <div class="operation-heading">
            <span class="operation-icon violet"><Package size={18}/></span>
            <div><h3>{t('invTitle')}</h3><p>{t('invHint')}</p></div>
            <span class="operation-number">D3</span>
          </div>

          <div class="mb-3 flex flex-wrap items-center gap-2">
            <div class="inv-tabs !m-0">
              <For each={[
                ['stash', t('tabStash'), profile()?.stash.length ?? 0],
                ['bag', t('tabBag'), profile()?.bag.length ?? 0],
                ['safebox', t('tabSafeBox'), profile()?.safeBox.length ?? 0],
                ['equip', t('tabEquip'), profile()?.equip.length ?? 0],
                ['attachments', t('tabAttachments'), profile()?.attachmentStorage.length ?? 0],
              ] as const}>{([key, label, cnt]) => (
                <button type="button" class={activeContainer() === key ? 'active' : ''} onClick={() => setActiveContainer(key)}>
                  {label} <b>{cnt}</b>
                </button>
              )}</For>
            </div>
            <div class="search-field min-w-[200px] flex-1 !min-h-[34px]">
              <Search size={14}/>
              <input placeholder={t('invFilterPlaceholder')} value={invSearch()} onInput={(e) => setInvSearch(e.currentTarget.value)}/>
            </div>
            <button type="button" class="danger-button !min-h-[34px] !px-3 !text-[11px]" disabled={!props.connected || props.busy || working() || !profile()} onClick={() => void clearContainer()}>
              <Trash2 size={13}/> {t('clearContainerBtn')}
            </button>
          </div>

          <div class="max-h-[420px] overflow-y-auto rounded-lg border border-white/[0.08] bg-[#131618] p-2">
            <Show when={currentContainerItems().length > 0} fallback={<div class="empty-log">{t('invEmpty')}</div>}>
              <div class="grid grid-cols-2 gap-2">
                <For each={currentContainerItems()}>{(slotItem) => {
                  const meta = () => catalogById().get(slotItem.cfg);
                  const badgeClass = () => RANK_COLORS[meta()?.rank ?? 1] ?? RANK_COLORS[1];
                  const draftVal = () => slotCountDrafts()[slotDraftKey(slotItem.slot)] ?? String(slotItem.count);
                  return (
                    <div class="flex items-center gap-2 rounded-lg border border-white/[0.07] bg-[#191d20] px-3 py-2">
                      <span class="w-11 shrink-0 font-mono text-[10px] text-ice-500">{t('slotCol', { n: slotItem.slot })}</span>
                      <span class={`rounded border px-1.5 py-0.5 text-[9px] font-bold ${badgeClass()}`}>★{meta()?.rank ?? 1}</span>
                      <div class="min-w-0 flex-1">
                        <div class="truncate text-[12px] font-semibold text-ice-100">{itemName(slotItem.cfg)}</div>
                        <div class="text-[10px] text-ice-500">
                          #{slotItem.cfg}
                          <Show when={slotItem.durMax > 0}> · {t('durLabel', { cur: slotItem.durCur, max: slotItem.durMax })}</Show>
                        </div>
                      </div>
                      <Show when={slotItem.durMax === 0} fallback={
                        <button
                          type="button"
                          class="quiet-button !min-h-[28px] !px-2 !text-[10px]"
                          disabled={working() || slotItem.durCur >= slotItem.durMax}
                          onClick={() => void updateSlot(slotItem, { repair: true })}
                        >
                          <Wrench size={11}/> {t('repairBtn')}
                        </button>
                      }>
                        <input
                          class="input-field !min-h-[28px] w-16 !px-1.5 text-center !text-[11px]"
                          type="number"
                          min="1"
                          max="9999"
                          value={draftVal()}
                          onInput={(e) => setSlotCountDrafts((prev) => ({ ...prev, [slotDraftKey(slotItem.slot)]: e.currentTarget.value }))}
                        />
                        <button
                          type="button"
                          class="quiet-button !min-h-[28px] !px-2 !text-[10px]"
                          disabled={working() || Number(draftVal()) === slotItem.count}
                          onClick={() => void updateSlot(slotItem, { count: Math.max(1, Number(draftVal()) || 1) })}
                        >
                          {t('applyCountBtn')}
                        </button>
                      </Show>
                      <button
                        type="button"
                        class="icon-button !size-7"
                        title={t('deleteBtn')}
                        disabled={working()}
                        onClick={() => void removeSlot(slotItem.slot)}
                      >
                        <Trash2 size={12}/>
                      </button>
                    </div>
                  );
                }}</For>
              </div>
            </Show>
          </div>
        </section>
      </div>
    </div>
  );
}
