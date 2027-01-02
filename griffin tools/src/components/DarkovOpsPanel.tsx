import DarkovStoryControl from './DarkovStoryControl';
import DarkovQuestChainControl from './DarkovQuestChainControl';
import { For, Show, createEffect, createMemo, createSignal, on, onCleanup } from 'solid-js';
import {
  Boxes, Check, Coins, Gift, LoaderCircle, Package, PanelsTopLeft, Plus, RefreshCw, Search, Shield, Sparkles, Trash2, Wrench, Zap,
} from 'lucide-solid';
import { createInventoryViewer, slots, type ContainerKey, type Edit } from './inventorySession';
import DarkovCatalog, { DarkovArt, darkovItemType } from './DarkovCatalog';
import { catalogName, type LocalCatalog } from './localCatalog';
import { matches, normalize } from './localOpsModel';
import '../styles/darkov.css';
import type { Language } from '../i18n';

export type DarkovCatalogItem = {
  id: number;
  name: string;
  itemType: number;
  rank: number;
  stackMax: number;
  durMax: number;
  isCurrency: boolean;
};

export type DarkovSlotItem = {
  slot: number;
  uid: string;
  cfg: number;
  count: number;
  durCur: number;
  durMax: number;
  isModDur: boolean;
};

type DarkovCurrencyEntry = { id: number; count: number };

export type DarkovProfileResponse = {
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

const viewerText = {
  zh: ['库存悬浮窗', '读取账号后可在桌面版打开置顶库存'],
  en: ['Floating inventory', 'Load an account in the desktop app to pin the inventory'],
  es: ['Inventario flotante', 'Carga una cuenta en la aplicación de escritorio para fijar el inventario'],
  ko: ['보관함을 항상 위에 표시', '데스크톱 앱에서 계정을 먼저 불러오세요'],
  ja: ['在庫を最前面に表示', 'デスクトップ版でアカウントを読み込んでください'],
};

const text = {
  zh: {
    profileHeading: '档案与补给',
    inventoryHeading: '库存与编辑',
    accountBarTitle: '危区探遗 · 目标账号',
    accountBarHint: '输入 UID 并加载存档以关联目标账号。',
    uidLabel: '账号 UID',
    loadProfile: '加载存档',
    reloadCatalog: '刷新道具目录',
    inRaidWarn: '战斗中可随时切换剧情测试。存档修改将在撤离回到大厅后生效。',
    onlineHint: '在线（大厅）：修改后将实时同步到游戏内。',
    offlineHint: '账号离线，保存的修改将在下次登录时生效。',
    grantTitle: '发放危区探遗道具',
    grantHint: '自动分配时，货币进钱包，协算单元进协算单元库。武器配件等道具优先进仓库，仓库满后进背包。',
    categoryLabel: '物品分类',
    catAll: '全部分类',
    catWeapons: '危区武器',
    catUnits: '协算单元',
    catExpansion: '扩容模块',
    catAmmo: '弹药 (307)',
    catArmor: '防具 / 头盔 / 背包 (305)',
    catMod: '武器配件 (306)',
    catMed: '医疗 / 防护 / 散热 (313)',
    catGrenade: '投掷物 / 手雷 (301)',
    catPlate: '护甲组件 (316)',
    catMat: '物资 / 材料 / 珍品 (302)',
    catCurrency: '危区货币 / 凭证 (304)',
    catKey: '门禁钥匙 (308)',
    catSpecial: '蓝图与其他',
    searchLabel: '搜索道具名称或 ID',
    searchPlaceholder: '输入道具名称或 ID',
    targetLabel: '发放位置',
    targetAuto: '自动分配',
    targetStash: '仓库',
    targetBag: '背包',
    targetSafeBox: '保险箱',
    targetAttachments: '协算单元库',
    qtyLabel: '数量',
    grantBtn: '发放到危区探遗',
    selectedNone: '请从上方列表点选一个危区探遗道具',
    catalogCount: '共 {shown} / {total} 项',
    catalogEmpty: '没有匹配的危区探遗道具（请先连接服务器）',
    profileTitle: '危区档案、货币与快捷补给',
    profileHint: '修改货币、阅历和容量后点击保存。下方的快捷补给可单独发放。',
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
    invTitle: '危区库存查看与编辑',
    invHint: '可改数量、修复耐久或删除。战斗中显示最近保存的库存。',
    tabStash: '仓库',
    tabBag: '背包',
    tabSafeBox: '保险箱',
    tabEquip: '装备栏',
    tabAttachments: '协算单元库',
    invFilterPlaceholder: '搜索库存名称或 ID',
    clearContainerBtn: '清空当前容器',
    clearConfirm: '确定清空账号 {uid} 的【{container}】全部物品吗？请输入完整 UID {uid} 确认：',
    slotCol: '格 #{n}',
    durLabel: '耐久 {cur}/{max}',
    durMax: '耐久 {n}',
    stackMax: '堆叠上限 ×{n}',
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
    profileHeading: 'Profile & supplies',
    inventoryHeading: 'Inventory',
    accountBarTitle: 'Darkov (Extraction) Target Account',
    accountBarHint: 'Enter a UID and load its Darkov profile to edit items, currencies, capacities and containers (pushes live when in lobby).',
    uidLabel: 'Account UID',
    loadProfile: 'Load profile',
    reloadCatalog: 'Reload catalog',
    inRaidWarn: 'Story switches work during raids. Profile edits take effect on return to the lobby.',
    onlineHint: 'Online (Lobby): changes sync live to the client.',
    offlineHint: 'Offline: changes are persisted for next login.',
    grantTitle: 'Grant Darkov item',
    grantHint: 'Auto sends currency to the wallet and co-compute units to unit storage. Weapon mods and other gear go to the stash, then the bag if the stash is full.',
    categoryLabel: 'Category',
    catAll: 'All categories',
    catWeapons: 'Darkov weapons',
    catUnits: 'Co-compute units',
    catExpansion: 'Storage expansions',
    catAmmo: 'Ammo (307)',
    catArmor: 'Armor / Helmets / Bags (305)',
    catMod: 'Weapon Attachments (306)',
    catMed: 'Medical / Stims / Radiators (313)',
    catGrenade: 'Grenades (301)',
    catPlate: 'Armor Plates / Plugins (316)',
    catMat: 'Materials / Loot (302)',
    catCurrency: 'Currencies / Vouchers (304)',
    catKey: 'Keys (308)',
    catSpecial: 'Blueprints and other items',
    searchLabel: 'Search item name or ID',
    searchPlaceholder: 'Item name or ID',
    targetLabel: 'Destination',
    targetAuto: 'Auto',
    targetStash: 'Stash',
    targetBag: 'Bag',
    targetSafeBox: 'SafeBox',
    targetAttachments: 'Unit storage',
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
    statAtt: 'Unit storage',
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
    invHint: 'Change quantities, repair or delete items. During a raid, the inventory shows the last saved state.',
    tabStash: 'Stash',
    tabBag: 'Bag',
    tabSafeBox: 'SafeBox',
    tabEquip: 'Equip',
    tabAttachments: 'Unit storage',
    invFilterPlaceholder: 'Item name or ID',
    clearContainerBtn: 'Clear container',
    clearConfirm: 'Clear ALL items in {container} for account {uid}? Type exact UID {uid} to confirm:',
    slotCol: 'Slot #{n}',
    durLabel: 'Dur {cur}/{max}',
    durMax: 'Durability {n}',
    stackMax: 'Stack limit ×{n}',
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
    profileHeading: 'Perfil y suministros',
    inventoryHeading: 'Inventario',
    accountBarTitle: 'Darkov · Cuenta de destino',
    accountBarHint: 'Indica el UID y carga el perfil de Darkov para editar objetos, monedas e inventario.',
    uidLabel: 'UID de la cuenta',
    loadProfile: 'Cargar perfil',
    reloadCatalog: 'Recargar catálogo',
    inRaidWarn: 'Los controles de prueba funcionan durante la incursión. Los cambios del perfil se aplican al volver a la sala.',
    onlineHint: 'En línea, en la sala. Los cambios se sincronizan al instante.',
    offlineHint: 'Sin conexión. Los cambios se aplicarán al iniciar sesión.',
    grantTitle: 'Entregar objeto de Darkov',
    grantHint: 'En modo automático, las monedas van al monedero y las unidades de cálculo a su depósito. Los accesorios de arma y demás objetos van al almacén y, si se llena, a la mochila.',
    categoryLabel: 'Categoría',
    catAll: 'Todas',
    catWeapons: 'Armas de Darkov',
    catUnits: 'Unidades de cálculo',
    catExpansion: 'Ampliaciones',
    catAmmo: 'Munición (307)',
    catArmor: 'Armaduras, cascos y mochilas (305)',
    catMod: 'Accesorios de arma (306)',
    catMed: 'Medicina, protección y refrigeración (313)',
    catGrenade: 'Objetos arrojadizos y granadas (301)',
    catPlate: 'Componentes de blindaje (316)',
    catMat: 'Suministros, materiales y objetos de valor (302)',
    catCurrency: 'Monedas y vales (304)',
    catKey: 'Llaves de acceso (308)',
    catSpecial: 'Planos y otros',
    searchLabel: 'Buscar por nombre o ID',
    searchPlaceholder: 'Nombre o ID',
    targetLabel: 'Destino',
    targetAuto: 'Automático',
    targetStash: 'Almacén',
    targetBag: 'Mochila',
    targetSafeBox: 'Caja fuerte',
    targetAttachments: 'Depósito de unidades',
    qtyLabel: 'Cantidad',
    grantBtn: 'Entregar en Darkov',
    selectedNone: 'Selecciona un objeto de la lista superior.',
    catalogCount: '{shown} de {total}',
    catalogEmpty: 'Conéctate al servidor para cargar el catálogo de Darkov.',
    profileTitle: 'Perfil, monedas y suministros de Darkov',
    profileHint: 'Guarda los cambios de monedas, experiencia y capacidad. Los kits se entregan por separado.',
    statLevel: 'Nivel',
    statDepth: 'Profundidad',
    statStash: 'Almacén',
    statBag: 'Mochila',
    statSafe: 'Caja fuerte',
    statAtt: 'Unidades',
    currenciesTitle: 'Monedas y vales de Darkov',
    worldLevelLabel: 'Profundidad (1–6)',
    expLabel: 'Experiencia de Darkov',
    stashSlotsLabel: 'Espacios base del almacén (50–350)',
    safeSlotsLabel: 'Espacios de la caja fuerte (1–9)',
    extraBagLabel: 'Ampliación permanente de la mochila (0–40)',
    saveProfileBtn: 'Guardar perfil y monedas',
    quickKitsTitle: 'Kits rápidos de suministro',
    kitCurrenciesBtn: 'Completar las seis monedas de Darkov',
    kitTopGearBtn: 'Kit de élite (armadura, casco y mochila de nv. 6, munición perforante e inyecciones)',
    kitConfirm: '¿Entregar este kit de Darkov a la cuenta {uid}?',
    invTitle: 'Inventario de Darkov',
    invHint: 'Ajusta cantidades, repara o elimina objetos. Durante la incursión se muestra el último inventario guardado.',
    tabStash: 'Almacén',
    tabBag: 'Mochila',
    tabSafeBox: 'Caja fuerte',
    tabEquip: 'Equipo',
    tabAttachments: 'Unidades',
    invFilterPlaceholder: 'Nombre o ID',
    clearContainerBtn: 'Vaciar contenedor',
    clearConfirm: '¿Vaciar todo el contenido de {container} en la cuenta {uid}? Para confirmar, escribe el UID {uid}.',
    slotCol: 'Espacio #{n}',
    durLabel: 'Durab. {cur}/{max}',
    durMax: 'Durabilidad {n}',
    stackMax: 'Máx. por pila ×{n}',
    applyCountBtn: 'Fijar',
    repairBtn: 'Reparar',
    deleteBtn: 'Eliminar',
    invEmpty: 'Contenedor vacío o perfil aún no cargado.',
    uidInvalid: 'Escribe un UID válido primero.',
    selectItemErr: 'Selecciona primero un objeto de Darkov.',
    qtyInvalid: 'Introduce un número entero positivo.',
    loadedNotice: 'Perfil de Darkov de la cuenta {uid} cargado (profundidad {wl}, nivel {lv}).',
    grantedNotice: 'Se ha entregado {name} ×{count}.',
    profileSavedNotice: 'Perfil y monedas de Darkov guardados.',
    kitDoneNotice: 'Kit de suministros de Darkov entregado.',
    slotUpdatedNotice: 'Espacio #{slot} actualizado.',
    slotRemovedNotice: 'Se eliminó el objeto del espacio #{slot}.',
    containerClearedNotice: 'Se vaciaron {count} espacios.',
  },
  ko: {
    profileHeading: '프로필 및 보급',
    inventoryHeading: '보관함 편집',
    accountBarTitle: '위험 구역 탐사 · 대상 계정',
    accountBarHint: 'UID를 입력하고 탐사 정보를 불러오면 아이템, 화폐, 용량과 보관함을 편집할 수 있습니다. 로비에서는 실시간으로 반영됩니다.',
    uidLabel: '계정 UID',
    loadProfile: '프로필 불러오기',
    reloadCatalog: '목록 새로고침',
    inRaidWarn: '탐사 중에도 스토리 테스트를 켜고 끌 수 있습니다. 프로필 변경 사항은 로비 복귀 후 적용됩니다.',
    onlineHint: '접속 중(로비) · 변경 사항이 즉시 반영됩니다.',
    offlineHint: '오프라인 · 저장한 내용은 다음 로그인 시 반영됩니다.',
    grantTitle: '탐사 아이템 지급',
    grantHint: '자동 분배 시 화폐는 지갑에, 연산 지원 유닛은 전용 보관함에 들어갑니다. 무기 부착물 등은 창고에 넣고, 창고가 가득 차면 가방에 넣습니다.',
    categoryLabel: '분류',
    catAll: '전체 분류',
    catWeapons: '탐사 무기',
    catUnits: '연산 지원 유닛',
    catExpansion: '보관함 확장',
    catAmmo: '탄약 (307)',
    catArmor: '방어구 / 헬멧 / 가방 (305)',
    catMod: '무기 부착물 (306)',
    catMed: '의료 / 주사제 / 방열기 (313)',
    catGrenade: '투척물 (301)',
    catPlate: '장갑판 / 모듈 (316)',
    catMat: '물자 / 전리품 (302)',
    catCurrency: '화폐 / 교환권 (304)',
    catKey: '열쇠 (308)',
    catSpecial: '설계도 및 기타',
    searchLabel: '아이템 이름 또는 ID 검색',
    searchPlaceholder: '아이템 이름 또는 ID',
    targetLabel: '지급 위치',
    targetAuto: '자동 분배',
    targetStash: '창고',
    targetBag: '가방',
    targetSafeBox: '금고',
    targetAttachments: '유닛 보관함',
    qtyLabel: '수량',
    grantBtn: '탐사 아이템 지급',
    selectedNone: '위 목록에서 탐사 아이템을 선택하세요',
    catalogCount: '{shown} / {total}개',
    catalogEmpty: '일치하는 아이템이 없습니다. 먼저 서버에 연결하세요.',
    profileTitle: '탐사 프로필, 화폐 및 빠른 보급',
    profileHint: '탐사 화폐, 심도, 경험치와 보관함 용량을 편집하거나 보급 세트를 지급합니다.',
    statLevel: '탐사 레벨',
    statDepth: '심도',
    statStash: '창고',
    statBag: '가방',
    statSafe: '금고',
    statAtt: '유닛 보관함',
    currenciesTitle: '탐사 화폐 및 교환권',
    worldLevelLabel: '탐사 심도 (1–6)',
    expLabel: '탐사 경험치',
    stashSlotsLabel: '기본 창고 칸 (50–350)',
    safeSlotsLabel: '금고 칸 (1–9)',
    extraBagLabel: '영구 가방 확장 (0–40)',
    saveProfileBtn: '프로필 및 화폐 저장',
    quickKitsTitle: '빠른 보급 세트',
    kitCurrenciesBtn: '탐사 화폐 6종 모두 채우기',
    kitTopGearBtn: '최고급 장비 지급(6급 방어구, 헬멧, 가방, 에이스 철갑탄 및 주사제)',
    kitConfirm: '계정 {uid}에 이 보급 세트를 지급하시겠습니까?',
    invTitle: '탐사 보관함 조회 및 편집',
    invHint: '수량 변경, 수리, 삭제가 가능합니다. 전투 중에는 마지막으로 저장된 보관함이 표시됩니다.',
    tabStash: '창고',
    tabBag: '가방',
    tabSafeBox: '금고',
    tabEquip: '장비',
    tabAttachments: '유닛 보관함',
    invFilterPlaceholder: '아이템 이름 또는 ID',
    clearContainerBtn: '보관함 비우기',
    clearConfirm: '계정 {uid}의 {container}에 있는 모든 아이템을 삭제하시겠습니까? 확인하려면 UID {uid}를 정확히 입력하세요.',
    slotCol: '슬롯 #{n}',
    durLabel: '내구도 {cur}/{max}',
    durMax: '내구도 {n}',
    stackMax: '중첩 한도 ×{n}',
    applyCountBtn: '수량 설정',
    repairBtn: '수리',
    deleteBtn: '삭제',
    invEmpty: '보관함이 비어 있거나 프로필을 불러오지 않았습니다.',
    uidInvalid: '올바른 계정 UID를 먼저 입력하세요.',
    selectItemErr: '먼저 목록에서 탐사 아이템을 선택하세요.',
    qtyInvalid: '양의 정수로 수량을 입력하세요.',
    loadedNotice: 'UID {uid}의 탐사 프로필을 불러왔습니다(심도 {wl}, Lv.{lv}).',
    grantedNotice: '{name} ×{count} 지급 완료.',
    profileSavedNotice: '탐사 프로필과 화폐를 저장했습니다.',
    kitDoneNotice: '탐사 보급 세트를 지급했습니다.',
    slotUpdatedNotice: '슬롯 #{slot}을 수정했습니다.',
    slotRemovedNotice: '슬롯 #{slot}의 아이템을 삭제했습니다.',
    containerClearedNotice: '슬롯 {count}개를 비웠습니다.',
  },
  ja: {
    profileHeading: '記録・補給',
    inventoryHeading: '在庫編集',
    accountBarTitle: 'Darkov（危区探遺）対象アカウント',
    accountBarHint: 'UIDを入力してDarkovデータを読み込むと、アイテム付与・通貨・倉庫編集が即時反映されます。',
    uidLabel: 'アカウント UID',
    loadProfile: 'データ読込',
    reloadCatalog: 'カタログ更新',
    inRaidWarn: '出撃中もストーリーテストの切り替えが可能です。プロフィールの変更はロビーに戻ると反映されます。',
    onlineHint: 'オンライン（ロビー）：変更はリアルタイムに反映されます。',
    offlineHint: 'オフライン：次回ログイン時に反映されます。',
    grantTitle: 'Darkovアイテム付与',
    grantHint: '自動では通貨は財布に、協同演算ユニットは専用庫に入ります。武器アタッチメントなどは倉庫に入り、満杯の場合はバッグに入ります。',
    categoryLabel: 'カテゴリ',
    catAll: 'すべて',
    catWeapons: '危区武器',
    catUnits: '協同演算ユニット',
    catExpansion: '拡張モジュール',
    catAmmo: '弾薬 (307)',
    catArmor: '防具 / ヘルメット / バッグ (305)',
    catMod: '武器アタッチメント (306)',
    catMed: '回復 / 注射器 / 冷却 (313)',
    catGrenade: '投擲物 (301)',
    catPlate: '防具プレート (316)',
    catMat: '素材 / 戦利品 (302)',
    catCurrency: '通貨 / チケット (304)',
    catKey: '鍵 (308)',
    catSpecial: '設計図・その他',
    searchLabel: 'アイテム名または ID 検索',
    searchPlaceholder: 'アイテム名またはID',
    targetLabel: '付与先',
    targetAuto: '自動',
    targetStash: '倉庫',
    targetBag: 'バッグ',
    targetSafeBox: '安全ボックス',
    targetAttachments: 'ユニット庫',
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
    statAtt: 'ユニット庫',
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
    invHint: '数量の変更、修理、削除ができます。戦闘中は最後に保存した在庫が表示されます。',
    tabStash: '倉庫',
    tabBag: 'バッグ',
    tabSafeBox: '安全枠',
    tabEquip: '装備欄',
    tabAttachments: 'ユニット庫',
    invFilterPlaceholder: 'アイテム名またはID',
    clearContainerBtn: 'コンテナを空にする',
    clearConfirm: 'アカウント {uid} の【{container}】をすべて空にしますか？UID {uid} を入力してください：',
    slotCol: '枠 #{n}',
    durLabel: '耐久 {cur}/{max}',
    durMax: '耐久 {n}',
    stackMax: 'スタック上限 ×{n}',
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

export type DarkovLabel = (key: keyof typeof text.zh, params?: Record<string, string | number>) => string;

const RANK_COLORS: Record<number, string> = {
  1: 'border-white/15 text-ice-300 bg-white/[0.04]',
  2: 'border-emerald-400/30 text-emerald-300 bg-emerald-400/10',
  3: 'border-sky-400/35 text-sky-300 bg-sky-400/10',
  4: 'border-purple-400/40 text-purple-300 bg-purple-400/10',
  5: 'border-amber-400/45 text-amber-300 bg-amber-400/10',
  6: 'border-rose-400/50 text-rose-300 bg-rose-400/12',
};

const currencyIds = [3041006, 3041001, 3041002, 3041003, 3041004, 3041005] as const;
const CURRENCY_FALLBACK_NAMES: Record<number, string> = {
  3041006: '新克朗',
  3041001: '空白密钥',
  3041002: '制造加急凭证',
  3041003: '赛季库扩容凭证',
  3041004: '遗失物回收信标',
  3041005: '深域交换筹码',
};

export default function DarkovOpsPanel(props: {
  local: boolean;
  language: Language;
  localCatalog: LocalCatalog;
  connected: boolean;
  busy: boolean;
  initialUid?: string;
  workspace?: { uid?: number; setApplying: (active: boolean) => void };
  request: <T = unknown>(method: 'GET' | 'POST' | 'DELETE', path: string, body?: unknown) => Promise<T>;
  notify: (msg: string, error?: boolean) => void;
  setLastAction: (msg: string) => void;
}) {
  const t = (k: keyof typeof text.zh, params?: Record<string, string | number>) => {
    let s: string = text[props.language][k] ?? text.en[k];
    if (params) for (const [name, val] of Object.entries(params)) s = s.replaceAll(`{${name}}`, String(val));
    return s;
  };

  const [manualUid, setUid] = createSignal(props.initialUid || '');
  const uid = () => props.workspace ? String(props.workspace.uid ?? '') : manualUid();
  const [catalog, setCatalog] = createSignal<DarkovCatalogItem[]>([]);
  const [catalogLoading, setCatalogLoading] = createSignal(false);
  const [profile, setProfile] = createSignal<DarkovProfileResponse | null>(null);
  const [working, setWorking] = createSignal(false);

  // Grant item form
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
  const localById = createMemo(() => new Map(props.localCatalog.items.map(item => [item.id, item])));
  // Several Darkov weapon variants share an asset identifier with the
  // regular weapon catalog but have distinct item IDs and display names.
  const weaponArt = createMemo(() => {
    const art = new Map<string, string>();
    for (const weapon of props.localCatalog.weapons) {
      if (!weapon.image) continue;
      for (const alias of weapon.aliases ?? []) if (alias.startsWith('Weapon_')) art.set(alias, weapon.image);
    }
    return art;
  });
  const image = (id: number) => {
    const item = localById().get(id);
    if (item?.image) return item.image;
    const alias = item?.aliases?.find(key => weaponArt().has(key));
    return alias && weaponArt().get(alias);
  };
  const itemName = (cfg: number) => {
    const item = localById().get(cfg);
    const serverName = catalogById().get(cfg)?.name;
    if (props.language !== 'zh' && item?.names) return catalogName(item, props.language);
    return serverName || item?.displayName || item?.name || CURRENCY_FALLBACK_NAMES[cfg] || '#' + cfg;
  };
  const matchesItem = (id: number, query: string) => {
    const local = localById().get(id);
    return (local && matches(local, query)) || String(id).includes(query) ||
      normalize(catalogById().get(id)?.name || itemName(id)).includes(query);
  };

  let catalogRevision = 0;
  let accountRevision = 0;
  const canWrite = () => props.connected && !props.busy && !working()
    && (!props.workspace || (!!props.workspace.uid && profile()?.uid === props.workspace.uid));

  async function loadCatalog(silent = false) {
    if (!props.connected || catalogLoading()) return;
    const revision = ++catalogRevision;
    setCatalogLoading(true);
    try {
      const res = await props.request<{ items?: DarkovCatalogItem[] }>('GET', 'darkov/catalog');
      if (revision !== catalogRevision) return;
      setCatalog(Array.isArray(res?.items) ? res.items.map(item => ({
        ...item, itemType: darkovItemType(item.id, item.itemType),
      })) : []);
    } catch (e) {
      if (!silent && revision === catalogRevision) props.notify(String(e), true);
    } finally {
      if (revision === catalogRevision) setCatalogLoading(false);
    }
  }

  // Subscribe to connection changes only. An empty catalog is a valid response.
  createEffect(on(() => props.connected, (connected) => {
    catalogRevision++;
    setCatalogLoading(false);
    setCatalog([]);
    if (connected) void loadCatalog(!props.workspace);
  }));

  function syncProfile(data: DarkovProfileResponse | null) {
    setProfile(data);
    setDraftWorldLevel(String(data?.worldLevel ?? 1));
    setDraftExp(String(data?.exp ?? 0));
    setDraftStashSlots(String(data?.baseStashSlots ?? 50));
    setDraftSafeSlots(String(data?.safeBoxSlots ?? 1));
    setDraftExtraBag(String(data?.extraBagSlots ?? 0));
    const currencies: Record<number, string> = {};
    for (const c of data?.currencies ?? []) currencies[c.id] = String(c.count);
    setDraftCurrencies(currencies);
    setSlotCountDrafts({});
  }

  // The embedded panel follows the verified account in the shared toolbar.
  // Discard responses from a previous UID, connection or unmounted panel.
  createEffect(on([() => props.connected, uid, () => props.local], ([connected, target]) => {
    accountRevision++;
    syncProfile(null);
    setWorking(false);
    setGrantCount('1');
    setGrantTarget('auto');
    setSelectedItemId(0);
    setActiveContainer('stash');
    setInvSearch('');
    if (props.workspace && connected && target) void loadProfile(true);
  }));
  onCleanup(() => {
    accountRevision++;
    catalogRevision++;
  });

  async function loadProfile(silent = false, slotsOnly = false) {
    const nUid = Number(uid());
    if (!props.connected) return;
    if (!Number.isInteger(nUid) || nUid <= 0) return props.notify(t('uidInvalid'), true);
    const revision = accountRevision;
    setWorking(true);
    try {
      const data = await props.request<DarkovProfileResponse>('GET', `accounts/${nUid}/darkov`);
      if (revision !== accountRevision) return;
      if (data?.uid !== nUid ||
          ![data.currencies, data.stash, data.bag, data.safeBox, data.equip, data.attachmentStorage].every(Array.isArray)) {
        throw Error(t('uidInvalid'));
      }
      if (slotsOnly) {
        // Viewer updates touch slots only. Keep unsaved profile and currency drafts.
        setProfile(data);
        setSlotCountDrafts({});
      } else syncProfile(data);
      if (!silent) {
        const notice = t('loadedNotice', { uid: nUid, wl: data.worldLevel, lv: data.level });
        props.setLastAction(notice);
        props.notify(notice);
      }
    } catch (e) {
      if (revision !== accountRevision) return;
      syncProfile(null);
      props.notify(String(e), true);
    } finally {
      if (revision === accountRevision) setWorking(false);
    }
  }

  async function write(action: () => Promise<void>, slotsOnly = false) {
    if (!canWrite()) return;
    const revision = accountRevision;
    const setApplying = props.workspace?.setApplying;
    setWorking(true);
    setApplying?.(true);
    try {
      await action();
      if (revision === accountRevision) await loadProfile(true, slotsOnly);
    } catch (e) {
      if (revision === accountRevision) props.notify(String(e), true);
    } finally {
      if (revision === accountRevision) setWorking(false);
      setApplying?.(false);
    }
  }

  function selectItem(id: number) {
    setSelectedItemId(id);
    const item = catalogById().get(id);
    if (!item) return;
    if (item.isCurrency) setGrantCount('10000');
    else if (item.durMax > 0 || item.itemType === 306 || item.itemType === 319 || item.stackMax <= 1) setGrantCount('1');
    else setGrantCount(String(item.stackMax));
  }

  const selectedItem = createMemo(() => catalogById().get(selectedItemId()));

  async function grantDarkovItem(e: SubmitEvent) {
    e.preventDefault();
    const nUid = Number(uid());
    const item = selectedItem();
    const cnt = Number(grantCount());
    if (!Number.isInteger(nUid) || nUid <= 0) return props.notify(t('uidInvalid'), true);
    if (!item) return props.notify(t('selectItemErr'), true);
    if (!Number.isInteger(cnt) || cnt < 1 || cnt > 10_000_000) return props.notify(t('qtyInvalid'), true);
    await write(async () => {
      const res = await props.request<{ countAdded?: number }>('POST', `accounts/${nUid}/darkov/items`, {
        itemId: item.id,
        count: cnt,
        target: grantTarget(),
      });
      const added = res?.countAdded ?? cnt;
      const notice = t('grantedNotice', { name: itemName(item.id), count: added });
      props.setLastAction(notice);
      props.notify(notice);
    });
  }

  async function saveDarkovProfile(e: SubmitEvent) {
    e.preventDefault();
    const nUid = Number(uid());
    if (!Number.isInteger(nUid) || nUid <= 0) return props.notify(t('uidInvalid'), true);
    const currencies: Record<string, number> = {};
    // The server also returns balances outside the six editable fields.
    for (const id of currencyIds) {
      const value = draftCurrencies()[id];
      if (value && Number(value) !== profile()?.currencies.find(c => c.id === id)?.count) {
        currencies[id] = Number(value);
      }
    }
    await write(async () => {
      await props.request('POST', `accounts/${nUid}/darkov/profile`, {
        worldLevel: Number(draftWorldLevel()) || 1,
        exp: Math.max(0, Number(draftExp()) || 0),
        stashSlots: Number(draftStashSlots()) || 50,
        safeBoxSlots: Number(draftSafeSlots()) || 1,
        extraBagSlots: Math.max(0, Number(draftExtraBag()) || 0),
        currencies,
      });
      props.setLastAction(t('profileSavedNotice') + ' #' + nUid);
      props.notify(t('profileSavedNotice'));
    });
  }

  async function runKit(kit: 'currencies' | 'top_gear') {
    const nUid = Number(uid());
    if (!Number.isInteger(nUid) || nUid <= 0) return props.notify(t('uidInvalid'), true);
    if (!window.confirm(t('kitConfirm', { uid: nUid }))) return;
    await write(async () => {
      await props.request('POST', `accounts/${nUid}/darkov/kit`, { kit });
      props.setLastAction(t('kitDoneNotice') + ' #' + nUid);
      props.notify(t('kitDoneNotice'));
    });
  }

  const currentContainerItems = createMemo<DarkovSlotItem[]>(() => {
    const p = profile();
    if (!p) return [];
    const raw = slots(p, activeContainer());
    const q = normalize(invSearch().replace(/^#/, ''));
    if (!q) return raw;
    return raw.filter((s) => matchesItem(s.cfg, q) || String(s.slot) === q);
  });

  async function editFromViewer(edit: Edit, current: () => boolean) {
    let saved = false;
    await write(async () => {
      // A slot may have been reused since the last poll. Never act on a
      // replaced item, a stale count or a different account.
      const fresh = await props.request<DarkovProfileResponse>('GET', `accounts/${edit.account}/darkov`);
      if (!current() || fresh.uid !== edit.account || fresh.inRaid) return;
      const row = slots(fresh, edit.container).find(s => s.slot === edit.row.slot);
      if (!row || row.uid !== edit.row.uid || row.cfg !== edit.row.cfg || row.count !== edit.row.count ||
          row.durCur !== edit.row.durCur || row.durMax !== edit.row.durMax) return;
      if (edit.type === 'repair') {
        if (row.durMax <= row.durCur) return;
      } else if (row.durMax || !edit.count || !Number.isInteger(edit.count) || edit.count < 1 || edit.count > 9999) return;
      await props.request('POST', `accounts/${edit.account}/darkov/items/update`, {
        container: edit.container, slot: row.slot,
        ...(edit.type === 'repair' ? { repair: true } : { count: edit.count }),
      });
      saved = true;
      props.notify(t('slotUpdatedNotice', { slot: row.slot }));
    }, true);
    return saved;
  }

  const openViewer = createInventoryViewer({
    profile, active: activeContainer, language: () => props.language,
    available: canWrite, image, name: itemName, label: t,
    get: id => props.request<DarkovProfileResponse>('GET', `accounts/${id}/darkov`),
    edit: editFromViewer, notify: error => props.notify(error, true),
  });

  async function updateSlot(slotItem: DarkovSlotItem, opts: { count?: number; repair?: boolean }) {
    const nUid = Number(uid());
    if (!Number.isInteger(nUid) || nUid <= 0) return;
    await write(async () => {
      await props.request('POST', `accounts/${nUid}/darkov/items/update`, {
        container: activeContainer(),
        slot: slotItem.slot,
        ...opts,
      });
      props.notify(t('slotUpdatedNotice', { slot: slotItem.slot }));
    });
  }

  async function removeSlot(slot: number) {
    const nUid = Number(uid());
    if (!Number.isInteger(nUid) || nUid <= 0) return;
    await write(async () => {
      await props.request('POST', `accounts/${nUid}/darkov/items/remove`, {
        container: activeContainer(),
        slot,
      });
      props.notify(t('slotRemovedNotice', { slot }));
    });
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
    await write(async () => {
      const res = await props.request<{ removedSlots?: number }>('POST', `accounts/${nUid}/darkov/items/remove`, {
        container: activeContainer(),
        slot: -1,
        confirmUid: nUid,
      });
      props.notify(t('containerClearedNotice', { count: res?.removedSlots ?? 0 }));
    });
  }

  const slotDraftKey = (slot: number) => `${activeContainer()}:${slot}`;

  return (
    <div class="dv-root" classList={{ 'lo-darkov': !!props.workspace }}>
      <div class="darkov-panels">
        <DarkovStoryControl language={props.language} local={props.local} connected={props.connected}
          target={uid()} loadedUid={profile()?.uid}/>
        <DarkovQuestChainControl language={props.language} connected={props.connected} busy={props.busy || working()}
          target={uid()} loadedUid={profile()?.uid} inRaid={profile()?.inRaid}
          request={props.request} notify={props.notify} setLastAction={props.setLastAction}
          onApplied={() => loadProfile(true)}/>
        <section class="surface-card dv-account" aria-busy={working()}>
          <form class="dv-top-actions" onSubmit={(e) => { e.preventDefault(); void loadProfile(false); }}>
            <h3 class="card-title">
              <Shield size={16}/> {t('accountBarTitle')}
              <Show when={props.workspace?.uid}>{(id) => <code>#{id()}</code>}</Show>
            </h3>
            <Show when={!props.workspace}>
              <label class="field-label w-36">
                {t('uidLabel')}
                <input class="input-field" inputmode="numeric" placeholder="UID" disabled={working()} value={uid()} onInput={(e) => setUid(e.currentTarget.value)}/>
              </label>
            </Show>
            <button type="submit" class="primary-button" disabled={!props.connected || props.busy || working() || !uid()}>
              {working() ? <LoaderCircle class="animate-spin" size={14}/> : <RefreshCw size={14}/>} {t('loadProfile')}
            </button>
          </form>
          <Show when={!props.workspace}><p class="card-caption">{t('accountBarHint')}</p></Show>
          <Show when={profile()}>{(p) => (
            <>
              <div class="dv-metrics">
                <div class="metric-tile"><span>{t('statLevel')}</span><b>Lv.{p().level}</b></div>
                <div class="metric-tile"><span>{t('statDepth')}</span><b>{p().worldLevel}</b></div>
                <div class="metric-tile"><span>{t('statStash')}</span><b>{p().stash.length}/{p().stashSlots}</b></div>
                <div class="metric-tile"><span>{t('statBag')}</span><b>{p().bag.length}/{p().bagSlots}</b></div>
                <div class="metric-tile"><span>{t('statSafe')}</span><b>{p().safeBox.length}/{p().safeBoxSlots}</b></div>
                <div class="metric-tile"><span>{t('statAtt')}</span><b>{p().attachmentStorage.length}/{p().attachmentSlots}</b></div>
              </div>
              <p class="dv-status" data-state={p().inRaid ? 'raid' : p().online ? 'online' : 'offline'}>
                {p().inRaid ? t('inRaidWarn') : p().online ? t('onlineHint') : t('offlineHint')}
              </p>
            </>
          )}</Show>
        </section>

        <form class="surface-card operation-card dv-grant" onSubmit={grantDarkovItem}>
          <div class="operation-heading">
            <span class="operation-icon aqua"><Gift size={18}/></span>
            <div><h3>{t('grantTitle')}</h3><p>{t('grantHint')}</p></div>
            <button type="button" class="quiet-button dv-refresh" title={t('reloadCatalog')} aria-label={t('reloadCatalog')}
              disabled={!props.connected || catalogLoading()} onClick={() => void loadCatalog(false)}>
              {catalogLoading() ? <LoaderCircle class="animate-spin" size={15}/> : <Boxes size={15}/>}
              <span>{t('reloadCatalog')}</span>
            </button>
          </div>

          <DarkovCatalog language={props.language} t={t} catalog={catalog()} items={props.localCatalog.items}
            offline={!props.connected} image={image} itemName={itemName} matches={matchesItem} selected={selectedItemId()} select={selectItem}/>

          <div class="dv-footer">
            <div class="selection-summary dv-pick">
              <Show when={selectedItemId()}>
                <DarkovArt src={image(selectedItemId())} type={selectedItem()?.itemType}/>
              </Show>
              <Show when={selectedItem()} fallback={<span>{selectedItemId() && !props.connected ? itemName(selectedItemId()) + ' · #' + selectedItemId() : t('selectedNone')}</span>}>{(item) => (
                <span>
                  <b class="text-aqua-300">{itemName(item().id)}</b> <small>#{item().id} · ★{item().rank}{item().durMax > 0 ? ` · ${t('durMax', { n: item().durMax })}` : ` · ${t('stackMax', { n: item().stackMax })}`}</small>
                </span>
              )}</Show>
            </div>

            <div class="dv-grant-controls">
              <div class="dv-destination">
                <label class="field-label">
                  {t('targetLabel')}
                  <select class="input-field" title={grantTarget() === 'auto' ? t('grantHint') : undefined} value={grantTarget()} onChange={(e) => setGrantTarget(e.currentTarget.value)}>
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
              <div class="dv-presets" role="group" aria-label={t('qtyLabel')}>
                <For each={[1, 10, 60, 300, 10000]}>{(n) => (
                  <button type="button" class="quiet-button" aria-pressed={Number(grantCount()) === n} onClick={() => setGrantCount(String(n))}>×{n.toLocaleString()}</button>
                )}</For>
              </div>
              <button type="submit" class="primary-button" disabled={!canWrite() || !selectedItem()}>
                <Plus size={15}/> {t('grantBtn')}
              </button>
            </div>
          </div>
        </form>

        <aside class="dv-side">
          <section class="surface-card dv-profile">
            <h3 class="dv-heading" title={t('profileTitle')}><Coins size={17}/> {t('profileHeading')}</h3>
            <form onSubmit={saveDarkovProfile} inert={!!props.workspace && !canWrite()}>
              <h4 class="dv-label" title={t('profileHint')}>{t('currenciesTitle')}</h4>
              <div class="dv-balances">
                <For each={currencyIds}>{(cid) => (
                  <label class="field-label">
                    <span class="dv-currency" title={itemName(cid) + ' · #' + cid}>
                      <DarkovArt src={image(cid)} type={304}/><span>{itemName(cid)}</span>
                    </span>
                    <input
                      class="input-field"
                      type="number"
                      required min="0" max={0xffff_ffff}
                      value={draftCurrencies()[cid] ?? '0'}
                      onInput={(e) => setDraftCurrencies((prev) => ({ ...prev, [cid]: e.currentTarget.value }))}
                    />
                  </label>
                )}</For>
              </div>

              <div class="dv-settings">
                <label class="field-label">
                  {t('worldLevelLabel')}
                  <input class="input-field" type="number" required min="1" max="6" value={draftWorldLevel()} onInput={(e) => setDraftWorldLevel(e.currentTarget.value)}/>
                </label>
                <label class="field-label">
                  {t('expLabel')}
                  <input class="input-field" type="number" required min="0" max="50000000" value={draftExp()} onInput={(e) => setDraftExp(e.currentTarget.value)}/>
                </label>
                <label class="field-label">
                  {t('stashSlotsLabel')}
                  <input class="input-field" type="number" required min="50" max="350" value={draftStashSlots()} onInput={(e) => setDraftStashSlots(e.currentTarget.value)}/>
                </label>
                <label class="field-label">
                  {t('safeSlotsLabel')}
                  <input class="input-field" type="number" required min="1" max="9" value={draftSafeSlots()} onInput={(e) => setDraftSafeSlots(e.currentTarget.value)}/>
                </label>
                <label class="field-label">
                  {t('extraBagLabel')}
                  <input class="input-field" type="number" required min="0" max="40" value={draftExtraBag()} onInput={(e) => setDraftExtraBag(e.currentTarget.value)}/>
                </label>
                <button type="submit" class="primary-button" disabled={!canWrite()}>
                  <Check size={15}/> {t('saveProfileBtn')}
                </button>
              </div>
            </form>
            <div class="dv-kits">
              <h4 class="dv-label"><Sparkles size={14}/> {t('quickKitsTitle')}</h4>
              <button type="button" class="secondary-button w-full" disabled={!canWrite()} onClick={() => void runKit('currencies')}>
                <Coins size={14}/> {t('kitCurrenciesBtn')}
              </button>
              <button type="button" class="secondary-button w-full" disabled={!canWrite()} onClick={() => void runKit('top_gear')}>
                <Zap size={14}/> {t('kitTopGearBtn')}
              </button>
            </div>
          </section>

          <section class="surface-card dv-inspector">
            <div class="dv-inv-intro">
              <h3 class="dv-heading" title={t('invTitle')}><Package size={17}/> {t('inventoryHeading')}</h3>
              <button type="button" class="dv-pin" disabled={!profile() || !canWrite()}
                title={viewerText[props.language][profile() ? 0 : 1]} onClick={openViewer}>
                <PanelsTopLeft size={16}/>{viewerText[props.language][0]}
              </button>
            </div>
            <p class="dv-inv-hint">{t('invHint')}</p>
            <div class="dv-inv-tools">
              <div class="inv-tabs">
                <For each={[
                  ['stash', t('tabStash'), profile()?.stash.length ?? 0],
                  ['bag', t('tabBag'), profile()?.bag.length ?? 0],
                  ['safebox', t('tabSafeBox'), profile()?.safeBox.length ?? 0],
                  ['equip', t('tabEquip'), profile()?.equip.length ?? 0],
                  ['attachments', t('tabAttachments'), profile()?.attachmentStorage.length ?? 0],
                ] as const}>{([key, label, cnt]) => (
                  <button type="button" aria-pressed={activeContainer() === key} class={activeContainer() === key ? 'active' : ''} onClick={() => setActiveContainer(key)}>
                    {label} <b>{cnt}</b>
                  </button>
                )}</For>
              </div>
              <div class="search-field">
                <Search size={14}/>
                <input type="search" aria-label={t('invFilterPlaceholder')} placeholder={t('invFilterPlaceholder')} value={invSearch()} onInput={(e) => setInvSearch(e.currentTarget.value)}/>
              </div>
              <button type="button" class="danger-button" disabled={!canWrite() || !profile()} onClick={() => void clearContainer()}>
                <Trash2 size={13}/> {t('clearContainerBtn')}
              </button>
            </div>

            <div class="darkov-slots">
              <Show when={currentContainerItems().length > 0} fallback={<div class="empty-log">{t('invEmpty')}</div>}>
                <div class="grid gap-2">
                  <For each={currentContainerItems()}>{(slotItem) => {
                    const meta = () => catalogById().get(slotItem.cfg);
                    const badgeClass = () => RANK_COLORS[meta()?.rank ?? 1] ?? RANK_COLORS[1];
                    const draftVal = () => slotCountDrafts()[slotDraftKey(slotItem.slot)] ?? String(slotItem.count);
                    return (
                      <div class="dv-slot">
                        <DarkovArt src={image(slotItem.cfg)} type={meta()?.itemType}/>
                        <div class="dv-slot-info">
                          <strong title={itemName(slotItem.cfg)}><span class={`rounded border px-1.5 py-0.5 text-[9px] font-bold ${badgeClass()}`}>★{meta()?.rank ?? 1}</span> {itemName(slotItem.cfg)}</strong>
                          <div>
                            {t('slotCol', { n: slotItem.slot })} · #{slotItem.cfg}
                            <Show when={slotItem.durMax > 0}> · {t('durLabel', { cur: slotItem.durCur, max: slotItem.durMax })}</Show>
                          </div>
                        </div>
                        <Show when={slotItem.durMax === 0} fallback={
                          <button
                            type="button"
                            class="quiet-button"
                            disabled={!canWrite() || slotItem.durCur >= slotItem.durMax}
                            onClick={() => void updateSlot(slotItem, { repair: true })}
                          >
                            <Wrench size={11}/> {t('repairBtn')}
                          </button>
                        }>
                          <input
                            class="input-field" aria-label={t('qtyLabel')}
                            type="number"
                            min="1"
                            max="9999"
                            value={draftVal()}
                            onInput={(e) => setSlotCountDrafts((prev) => ({ ...prev, [slotDraftKey(slotItem.slot)]: e.currentTarget.value }))}
                          />
                          <button
                            type="button"
                            class="quiet-button"
                            disabled={!canWrite() || Number(draftVal()) === slotItem.count}
                            onClick={() => void updateSlot(slotItem, { count: Math.max(1, Number(draftVal()) || 1) })}
                          >
                            {t('applyCountBtn')}
                          </button>
                        </Show>
                        <button
                          type="button"
                          class="icon-button"
                          title={t('deleteBtn')}
                          disabled={!canWrite()}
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
        </aside>
      </div>
    </div>
  );
}
