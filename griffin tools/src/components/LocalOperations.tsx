import { batch, For, Show, createEffect, createMemo, createSignal, on, onCleanup } from 'solid-js';
import {
  ArrowRight,
  Check,
  ChevronLeft,
  ChevronRight,
  CircleAlert,
  Crosshair,
  Gift,
  Layers,
  LoaderCircle,
  Package,
  Paintbrush,
  Radar,
  RefreshCw,
  Search,
  ShieldCheck,
  Shirt,
  Trash2,
  Users,
  X,
  Zap,
  RotateCcw,
  SlidersHorizontal,
  Settings2,
  LayoutGrid,
} from 'lucide-solid';
import type { Language, TranslationKey } from '../i18n';
import DarkovOpsPanel from './DarkovOpsPanel';
import { catalogName, portraitFrame, type CatalogEntry, type LocalCatalog } from './localCatalog';
import {
  accountIndex,
  hasInventory,
  buildChange,
  countLimits,
  matches,
  normalize,
  validUid,
  dollDefaults,
  planDoll,
  rewardLimit,
  signatureUpgrade,
  type DollOptions,
  type AccountSnapshot,
  type PlanStep,
  type WeaponList,
  defaultGrant,
  planQuick,
  trainDolls,
  trainWeapons,
  type Job,
  type Kind,
} from './localOpsModel';
import { groupName, rewardText } from './DollRewards';
import DollEditor, { PresetNumber } from './DollEditor';
import { BannerDialog, DollCard, RosterFilters, RosterRank, RosterSort } from './DollDirectory';
import { accepts, compareDolls, roster, type Order, type Region, type FacetChoice } from './localRoster';
import {
  DateSwitch,
  GearFilters,
  GearSort,
  WardrobeFilters,
  directoryText,
  type DateVisibility,
  type CatalogOrder,
} from './CatalogFilters';
import { WeaponCaption, WeaponInfo } from './EquipmentInfo';
import { byRelease, OutfitCard, OutfitInfo } from './OutfitInfo';
import { MissingSkin, SkinCard, SkinFilters, SkinInfo, skinName, skinText } from './SkinDirectory';
import { catalogLabel } from './catalogLabels';
import { ItemHeading, ItemOverview, ItemPicker, ItemFilters, categoryName } from './ItemDirectory';
import QuickHome, { quickTitle, GrantControls, grantSummary } from './QuickHome';
import AttachmentPanel, { createAttachmentWorkspace } from './AttachmentPanel';
import { createLoadoutWorkspace } from './LoadoutWorkspace';
import { isLoadoutStep, liveSteps, type LiveReview, type LoadoutResult, type LoadoutSnapshot } from './loadoutApi';
import type { LoadoutReview } from './loadoutSession';
import { attachmentText } from './attachmentText';
import { groupOf, groupItems, itemTabs, type ItemGroup } from './localItems';
import {
  acceptsOutfit,
  acceptsWeapon,
  compareEquipment,
  equipmentKeywords,
  weapons,
  outfits,
  matchingModels,
  dollExtras,
  signatures,
  acceptsSkin,
  skinOwners,
  type SkinChoice,
  type GearChoice,
  type OutfitChoice,
  type EquipmentOrder,
} from './localEquipment';
import '../styles/local-operations.css';
import '../styles/armory-items.css';

type Props = {
  offlinePreview?: boolean;
  language: Language;
  t: (key: TranslationKey) => string;
  catalog: LocalCatalog;
  connected: boolean;
  local: boolean;
  busy: boolean;
  initialUid: string;
  onApplying: (active: boolean) => void;
  request: <T>(method: 'GET' | 'POST' | 'DELETE', path: string, body?: unknown) => Promise<T>;
  notify: (text: string, error?: boolean) => void;
  setLastAction: (text: string) => void;
};

type Standalone = 'quick' | 'darkov' | 'attachments';
type Section = Kind | 'bulk' | Standalone;
const standalone = (key: Section | Job): key is Standalone =>
  key === 'quick' || key === 'darkov' || key === 'attachments';
const defaultWeaponOrder: EquipmentOrder = 'rarity';
const sections: { id: Section; key: TranslationKey | 'bulk' | 'quick' | 'attachments'; icon: typeof Users }[] = [
  { id: 'quick', key: 'quick', icon: LayoutGrid },
  { id: 'characters', key: 'characters', icon: Users },
  { id: 'weapons', key: 'weapons', icon: Crosshair },
  { id: 'attachments', key: 'attachments', icon: Settings2 },
  { id: 'items', key: 'objects', icon: Package },
  { id: 'costumes', key: 'grantCostume', icon: Shirt },
  { id: 'weaponSkins', key: 'grantWeaponSkin', icon: Paintbrush },
  { id: 'darkov', key: 'opsModeDarkov', icon: Radar },
  { id: 'bulk', key: 'bulk', icon: Layers },
];
const bulkActions = [
  { id: 'bulkDolls', key: 'giveAllDolls', icon: Users },
  { id: 'bulkItems', key: 'giveAllItems', icon: Gift },
  { id: 'bulkWeapons', key: 'giveAllWeapons', icon: Crosshair },
  { id: 'bulkSkins', key: 'giveAllWeaponSkins', icon: Paintbrush },
  { id: 'bulkHelix', key: 'helixTitle', icon: Zap },
  { id: 'cleanItems', key: 'allItems', icon: Trash2 },
  { id: 'cleanResources', key: 'resources', icon: Trash2 },
] as const;
type Bulk = (typeof bulkActions)[number]['id'];
const labels = {
  zh: {
    bulk: '批量操作',
    offline: '离线浏览',
    local: '仅支持本地服务器',
    load: '读取账号',
    loadFirst: '读取账号后可操作',
    all: '全部',
    owned: '已持有',
    missing: '未持有',
    keep: '保持原锥体',
    bond: '契合度',
    helix: '神经螺旋',
    preview: '核对操作',
    confirm: '确认执行',
    cancel: '取消',
    warning: '确认后将写入该账号的存档。多项操作依次执行，中途失败时，已完成的更改会保留。',
    batchWarning: '此操作影响整个账号，无法一键撤销。请重新输入目标 UID。',
    done: '操作已完成',
    failed: '请重新读取账号，核对结果后再操作。',
    vow: '9 级将缔结誓约，降至 9 级以下会解除誓约。',
    page: '页码',
    related: '关联外观',
    relatedWeapon: '关联涂装',
    noData: '暂无图鉴数据',
    current: '当前',
    oneHelix: '解锁所选人形的全部神经螺旋节点并发放钥匙。',
  },
  en: {
    bulk: 'Batch',
    offline: 'Browse offline',
    local: 'Local server only',
    load: 'Load account',
    loadFirst: 'Load an account to edit',
    all: 'All',
    owned: 'Owned',
    missing: 'Missing',
    keep: 'Keep current',
    bond: 'Affinity',
    helix: 'Helix',
    preview: 'Review',
    confirm: 'Confirm',
    cancel: 'Cancel',
    warning: 'This changes your save. If a later step fails, completed changes remain.',
    batchWarning: 'This affects the entire account and cannot be undone in one step. Retype the target UID.',
    done: 'Applied',
    failed: 'Reload the account and check the result before trying again.',
    vow: 'Level 9 creates a vow. Lowering it below 9 removes it.',
    page: 'Page',
    related: 'Outfits',
    relatedWeapon: 'Weapon skins',
    noData: 'No catalog available',
    current: 'Current',
    oneHelix: 'Unlock all Neural Helix nodes and keys for this doll.',
  },
  es: {
    bulk: 'En lote',
    offline: 'Vista sin conexión',
    local: 'Solo servidor local',
    load: 'Cargar cuenta',
    loadFirst: 'Carga una cuenta para editar',
    all: 'Todo',
    owned: 'En posesión',
    missing: 'Sin obtener',
    keep: 'Conservar',
    bond: 'Afinidad',
    helix: 'Hélice neural',
    preview: 'Revisar',
    confirm: 'Confirmar',
    cancel: 'Cancelar',
    warning: 'Al confirmar se guardarán los cambios en esta cuenta. Las acciones se ejecutan en orden. Si alguna falla, se conservarán los cambios anteriores.',
    batchWarning: 'Esta acción afecta a toda la cuenta y no se puede deshacer de una sola vez. Vuelve a escribir el UID de destino.',
    done: 'Aplicado',
    failed: 'Recarga la cuenta y comprueba el resultado antes de repetir.',
    vow: 'Al alcanzar el nivel 9 de afinidad se formaliza el juramento. Si bajas del nivel 9, se anula.',
    page: 'Página',
    related: 'Atuendos',
    relatedWeapon: 'Aspectos',
    noData: 'Catálogo no disponible',
    current: 'Actual',
    oneHelix: 'Desbloquea todos los nodos de la hélice neural y entrega las teclas de este personaje.',
  },
  ko: {
    bulk: '일괄 작업',
    offline: '오프라인 탐색',
    local: '로컬 서버 전용',
    load: '계정 불러오기',
    loadFirst: '계정을 불러온 후 편집 가능',
    all: '전체',
    owned: '보유',
    missing: '미보유',
    keep: '현재 값 유지',
    bond: '호감도',
    helix: '신경 나선',
    preview: '변경 검토',
    confirm: '확인',
    cancel: '취소',
    warning: '저장 데이터가 변경됩니다. 이후 단계가 실패해도 이미 적용된 내용은 유지됩니다.',
    batchWarning: '계정 전체에 적용되며 한 번에 되돌릴 수 없습니다. 대상 UID를 다시 입력하세요.',
    done: '적용 완료',
    failed: '다시 시도하기 전에 계정을 다시 불러와 결과를 확인하세요.',
    vow: '9레벨에 도달하면 서약을 맺습니다. 9 미만으로 내리면 서약이 해제됩니다.',
    page: '페이지',
    related: '인형 의상',
    relatedWeapon: '무기 스킨',
    noData: '사용 가능한 목록 없음',
    current: '현재',
    oneHelix: '이 인형의 신경 나선 노드와 키를 모두 해금합니다.',
  },
  ja: {
    bulk: '一括操作',
    offline: 'オフライン閲覧',
    local: 'ローカルサーバーのみ',
    load: '読み込み',
    loadFirst: 'アカウントを読み込んでください',
    all: 'すべて',
    owned: '所持',
    missing: '未所持',
    keep: '変更しない',
    bond: '好感度',
    helix: '螺旋',
    preview: '内容を確認',
    confirm: '実行',
    cancel: 'キャンセル',
    warning: 'このアカウントのセーブデータを変更します。途中で失敗しても完了した変更は残ります。',
    batchWarning: 'アカウント全体に影響し、一括で元に戻せません。対象 UID を再入力してください。',
    done: '完了',
    failed: 'アカウントを再読み込みして結果を確認してください。',
    vow: 'レベル9で誓約を結び、9未満に下げると解除されます。',
    page: 'ページ',
    related: '衣装',
    relatedWeapon: '武器スキン',
    noData: 'カタログがありません',
    current: '現在',
    oneHelix: '選択した人形の全ノードを解放し、鍵を付与します。',
  },
};

export default function LocalOperations(props: Props) {
  const t = props.t;
  const simulate = props.offlinePreview === true;
  const at = (key: Parameters<typeof attachmentText>[1]) => attachmentText(props.language,key);
  const l = () => labels[props.language];
  const words = () => directoryText[props.language];
  const [dates, setDates] = createSignal<DateVisibility>({ cn: false, en: false, squad: false });
  const [outfitDates, setOutfitDates] = createSignal<DateVisibility>({ cn: false, en: false, squad: false });
  const [gear, setGear] = createSignal<GearChoice>({});
  const [category, setCategory] = createSignal<ItemGroup | ''>('');
  const [subtype, setSubtype] = createSignal('');
  const byId = createMemo(() => new Map(props.catalog.characters.map((d) => [d.id, d])));
  const subgroups = createMemo(() => {
    const key = category();
    const entries = key ? props.catalog.items.filter((e) => groupOf(e.id) === key) : [];
    return itemTabs(
      key,
      entries,
      (id) => weapons.get(id)?.type,
      (id) => byId().has(id)
    );
  });
  const overview = () => kind() === 'items' && !category();
  const [looks, setLooks] = createSignal<OutfitChoice>({});
  const [skins, setSkins] = createSignal<SkinChoice>({});
  const [armOrder, setArmOrder] = createSignal<EquipmentOrder>(defaultWeaponOrder);
  const [lookOrder, setLookOrder] = createSignal<CatalogOrder>('cnLatest');
  const [expanded, setExpanded] = createSignal(true);
  const [uid, setUid] = createSignal(props.initialUid);
  const [account, setAccount] = createSignal<AccountSnapshot>();
  const [working, setWorking] = createSignal(false);
  const [kind, setKind] = createSignal<Section>('quick');
  const attachments = createAttachmentWorkspace();
  const loadout = createLoadoutWorkspace(attachments, props, entry => <Art entry={entry}/>, setAccount);
  const [bulk, setBulk] = createSignal<Bulk>('bulkDolls');
  const [query, setQuery] = createSignal('');
  const [filter, setFilter] = createSignal<'all' | 'owned' | 'missing'>('all');
  const [page, setPage] = createSignal(0);
  const [selectedId, setSelectedId] = createSignal(0);
  const [sort, setSort] = createSignal<Order>('desc');
  const [facets, setFacets] = createSignal<FacetChoice>({});
  const [history, setHistory] = createSignal<{ id: number; region: Region }>();
  const [draft, setDraft] = createSignal(dollDefaults());
  const [count, setCount] = createSignal('1');
  const [grant, setGrant] = createSignal(defaultGrant);
  const [progress, setProgress] = createSignal('');
  const [repeatUid, setRepeatUid] = createSignal('');
  const [pending, setPending] = createSignal<{
    uid: string;
    steps: PlanStep[];
    summary: string;
    batch: boolean;
    loadout?: LoadoutReview;
    revision: number;
  }>();
  let modal!: HTMLDialogElement;
  let grid: HTMLDivElement | undefined;
  let revision = 0;
  const connected = () => props.connected && props.local;
  const locked = () => working() || props.busy;
  const index = createMemo(() => account() && accountIndex(account()!));
  const loaded = () => (simulate || connected()) && String(account()?.account.uid) === uid();
  const canFit = () => simulate || loadout.snapshot()?.uid === Number(uid());
  const showGear = () => !loaded() || canFit();
  const job = (): Job | Standalone => {
    const k = kind();
    return k === 'bulk' ? bulk() : k;
  };
  const quantityLimit = () => {
    const key = job();
    return standalone(key) ? undefined : countLimits[key];
  };
  const danger = () => job().startsWith('clean');
  const name = (entry: CatalogEntry) => catalogName(entry, props.language);
  const cards = () => ['characters', 'weapons', 'costumes', 'weaponSkins'].includes(kind());
  const sectionName = ({ key }: (typeof sections)[number]) =>
    key === 'attachments' ? attachmentText(props.language, 'title') :
    key === 'quick' ? quickTitle(props.language) : key === 'bulk' ? l().bulk : t(key);
  const searchLabel = () =>
    kind() === 'weapons'
      ? words().findArm
      : kind() === 'costumes'
        ? words().findOutfit
        : kind() === 'weaponSkins'
          ? skinText[props.language].search
          : t('inventorySearch');
  const dollName = (id: number) => {
    const d = byId().get(id);
    return d ? name(d) : '#' + id;
  };
  const weaponNames = createMemo(() => new Map(props.catalog.weapons.map((w) => [w.id, name(w)])));
  function pairedModel(d: CatalogEntry) {
    const w = weaponNames().get(matchingModels.get(d.id) ?? 0);
    return w && w !== d.name + 'SR' ? w : '';
  }
  function matchesDirectory(entry: CatalogEntry, q: string) {
    if (matches(entry, q)) return true;
    const section = kind();
    const ownerMatches = (id: number) => {
      const owner = byId().get(id);
      return !!owner && matches(owner, q);
    };
    const terms = equipmentKeywords(section, entry.id);
    if (section === 'characters') {
      const doll = roster.get(entry.id);
      terms.push(pairedModel(entry));
      if (doll) terms.push(doll.role, doll.weapon, doll.element, doll.squad, ...doll.roles);
    }
    if (terms.some((v) => normalize(v).includes(q) || normalize(catalogLabel(v, props.language)).includes(q)))
      return true;
    if (section === 'costumes') return !!entry.gunId && ownerMatches(entry.gunId);
    if (section === 'weaponSkins') {
      if (entry.weaponId && String(entry.weaponId).includes(q)) return true;
      return skinOwners(entry).some(ownerMatches);
    }
    return section === 'weapons' && !!weapons.get(entry.id)?.links.some((link) => ownerMatches(link.doll));
  }
  const isPortrait = () => kind() === 'characters' || kind() === 'costumes';
  const owned = (id: number) => {
    const k = kind(),
      inv = index();
    if (!inv || k === 'bulk' || standalone(k)) return false;
    return k === 'items' ? (inv.items.get(id) ?? 0) > 0 : inv[k].has(id);
  };
  const amount = (id: number) => {
    const inv = index();
    if (!inv) return '';
    if (kind() === 'characters' && owned(id)) return 'Lv. ' + inv.characters.get(id)!.level;
    if (kind() === 'weapons') return '× ' + (inv.weapons.get(id) ?? 0);
    if (kind() === 'items') return inv.items.has(id) ? '× ' + inv.items.get(id)!.toLocaleString() : '—';
    return owned(id) ? l().owned : l().missing;
  };
  const itemSections = createMemo(() => {
    if (kind() !== 'items') return [];
    const q = normalize(query()),
      f = filter();
    return groupItems(
      props.catalog.items.filter(
        (entry) => matches(entry, q) && (f === 'all' || owned(entry.id) === (f === 'owned'))
      ),
      q
    );
  });
  const filtered = createMemo(() => {
    const k = kind(),
      q = normalize(query()),
      f = filter();
    if (k === 'bulk' || standalone(k)) return [];
    if (k === 'items') {
      if (!category()) return itemSections().flatMap((s) => s.entries);
      const rows = itemSections().find((s) => s.key === category())?.entries ?? [];
      return subtype() ? rows.filter((e) => subgroups().ids.get(e.id) === subtype()) : rows;
    }
    const entries = props.catalog[k].filter(
      (entry) =>
        matchesDirectory(entry, q) &&
        (f === 'all' || owned(entry.id) === (f === 'owned')) &&
        (k !== 'characters' || accepts(entry.id, facets())) &&
        (k !== 'weapons' || acceptsWeapon(entry.id, gear())) &&
        (k !== 'weaponSkins' || acceptsSkin(entry, skins())) &&
        (k !== 'costumes' || acceptsOutfit(entry.id, looks()))
    );
    if (k === 'weapons' || k === 'costumes') {
      const order = k === 'weapons' ? armOrder() : lookOrder();
      if (k === 'costumes' && order === 'catalog')
        entries.sort((a, b) => Number(outfits.has(b.id)) - Number(outfits.has(a.id)));
      if (order === 'cnLatest' || order === 'globalLatest')
        entries.sort(byRelease(order === 'cnLatest' ? 'cn' : 'en'));
      else if (order !== 'catalog') entries.sort((a, b) => compareEquipment(a, b, order));
    }
    if (k === 'characters') {
      const order = sort();
      if (order === 'name') {
        const collator = new Intl.Collator(props.language, { numeric: true });
        entries.sort((a, b) => collator.compare(name(a), name(b)) || b.id - a.id);
      } else entries.sort((a, b) => compareDolls(a, b, order));
    }
    if (q) entries.sort((a, b) => Number(String(b.id) === q) - Number(String(a.id) === q));
    return entries;
  });
  const pageSize = 72;
  const paginated = () => kind() === 'weapons' || kind() === 'characters';
  const pages = () => (paginated() ? Math.max(1, Math.ceil(filtered().length / pageSize)) : 1);
  const current = () => Math.min(page(), pages() - 1);
  const shown = createMemo(() =>
    pages() === 1 ? filtered() : filtered().slice(current() * pageSize, (current() + 1) * pageSize)
  );
  const selection = createMemo(() => shown().find((e) => e.id === selectedId()) ?? shown()[0]);
  const gun = () => (kind() === 'characters' ? index()?.characters.get(selection()?.id) : undefined);
  const related = createMemo(() => {
    const id = selection()?.id;
    if (kind() === 'characters') return props.catalog.costumes.filter((e) => e.gunId === id);
    if (kind() === 'weapons') return props.catalog.weaponSkins.filter((e) => e.weaponId === id);
    return [];
  });
  const itemLookup = createMemo(() => new Map(props.catalog.items.map((entry) => [entry.id, entry])));
  const options = createMemo<DollOptions>(() => {
    const id = selection()?.id;
    if (!id || kind() !== 'characters') return { id: 0, groups: [] };
    const inv = index();
    const signature = props.catalog.weapons.find((w) => w.id === signatures.get(id));
    const links = dollExtras.get(id) ?? {};
    const first = [
      'avatar',
      'frame',
      'title',
      'card',
      'furniture',
      'skin',
      'attachment',
      'core',
      'gift',
      'souvenir',
      'key',
    ];
    const keys = [...first, ...Object.keys(links).filter((k) => !first.includes(k))];
    const groups = keys.flatMap((key) => {
      const max = rewardLimit(key);
      const rows = (links[key] ?? []).flatMap((itemId) => {
        const entry =
          key === 'skin' ? props.catalog.weaponSkins.find((x) => x.id === itemId) : itemLookup().get(itemId);
        if (!entry) return [];
        const owned =
          !!inv &&
          max === 1 &&
          (key === 'skin'
            ? inv.weaponSkins.has(itemId)
            : key === 'attachment'
              ? inv.weaponModSkins.has(itemId)
              : (inv.items.get(itemId) ?? 0) > 0);
        return [{ entry, max, owned }];
      });
      return rows.length ? [{ key, rows }] : [];
    });
    return { id, signature, groups };
  });
  const title = () =>
    kind() === 'bulk'
      ? (danger() ? t('resetAmounts') + ' · ' : '') + t(bulkActions.find((action) => action.id === bulk())!.key)
      : selection()
        ? name(selection())
        : '';
  const dollPlan = createMemo(() => loaded() && kind() === 'characters' && selection()
    ? planDoll(Number(uid()), selection().id, draft(), gun(), related(), index()!.costumes, options())
    : undefined);
  const changes = createMemo<PlanStep[]>(() => {
    const action = job();
    if (!loaded() || standalone(action)) return [];
    const id = selection()?.id ?? 0;
    if (kind() === 'characters') {
      return dollPlan() ?? [];
    }
    if ((kind() === 'costumes' || kind() === 'weaponSkins') && owned(id)) return [];
    if (action === 'bulkDolls' || action === 'bulkWeapons')
      return planQuick(Number(uid()), action, 1, Number(count()), grant());
    const change = buildChange(action, Number(uid()), id, { count: Number(count()) });
    return change ? [change] : [];
  });
  const allowed = () => {
    if (!loaded() || locked()) return false;
    if (kind() === 'attachments') return canFit() && !loadout.invalid();
    if (!simulate && kind() !== 'characters') return changes().length > 0;
    return kind() === 'characters' && !!dollPlan() && !!selection() &&
      (changes().length > 0 || loadout.includeFor(selection().id));
  };

  function resetList() {
    setPage(0);
    setSelectedId(0);
    grid?.scrollTo(0, 0);
  }
  const hasFilters = () =>
    !!query() ||
    filter() !== 'all' ||
    (kind() === 'items' && !!category()) ||
    (kind() === 'characters' && (sort() !== 'desc' || Object.values(facets()).some((v) => v.length))) ||
    (kind() === 'weapons' && (armOrder() !== defaultWeaponOrder || Object.values(gear()).some(Boolean))) ||
    (kind() === 'weaponSkins' && Object.values(skins()).some(Boolean)) ||
    (kind() === 'costumes' && (lookOrder() !== 'cnLatest' || Object.values(looks()).some(Boolean)));
  function keepSelection(change: () => void) {
    const id = selection()?.id;
    batch(() => {
      change();
      setSelectedId(id ?? 0);
      setPage(
        pages() === 1 ? 0 : Math.max(0, Math.floor(filtered().findIndex((entry) => entry.id === id) / pageSize))
      );
    });
    const picked = grid?.querySelector<HTMLElement>('.lo-tile[aria-pressed=true]');
    const anchor = picked?.closest('.lo-item-section') ?? picked;
    if (grid)
      grid.scrollTop = anchor
        ? grid.scrollTop + anchor.getBoundingClientRect().top - grid.getBoundingClientRect().top
        : 0;
  }
  function clearFilters() {
    keepSelection(() => {
      setQuery('');
      setFilter('all');
      if (kind() === 'characters') {
        setFacets({});
        setSort('desc');
      }
      if (kind() === 'items') {
        setCategory('');
        setSubtype('');
      }
      if (kind() === 'weapons') {
        setGear({});
        setArmOrder(defaultWeaponOrder);
      }
      if (kind() === 'weaponSkins') setSkins({});
      if (kind() === 'costumes') {
        setLooks({});
        setLookOrder('cnLatest');
      }
    });
  }
  function changeVisibility(next: DateVisibility) {
    if (next.squad && !dates().squad) setExpanded(true);
    if (!next.squad && facets().squad?.length) {
      keepSelection(() => setFacets((current) => ({ ...current, squad: [] })));
    }
    setDates(next);
  }
  function changeFacets(next: FacetChoice) {
    setFacets(next);
    resetList();
  }
  function equipmentFilters(toolbar: boolean) {
    return (
      <>
        <Show when={kind() === 'weapons'}>
          <GearFilters language={props.language} toolbar={toolbar} choices={gear()}
            change={(v) => { setGear(v); resetList(); }} />
        </Show>
        <Show when={kind() === 'costumes'}>
          <WardrobeFilters language={props.language} toolbar={toolbar} choices={looks()}
            change={(v) => { setLooks(v); resetList(); }} />
        </Show>
        <Show when={kind() === 'weaponSkins'}>
          <SkinFilters language={props.language} toolbar={toolbar} choices={skins()}
            change={(v) => { setSkins(v); resetList(); }} />
        </Show>
      </>
    );
  }
  function chooseCategory(key: ItemGroup | '') {
    keepSelection(() => {
      setSubtype('');
      setCategory(key);
    });
  }
  function switchSection(next: Section, target?: CatalogEntry) {
    if (target && next === 'weaponSkins') setSkins({});
    setKind(next);
    setQuery(target ? String(target.id) : '');
    setFilter('all');
    resetList();
  }
  createEffect(
    on([job, selection, account], () => {
      setDraft(dollDefaults(gun()));
      setCount('1');
      setGrant(defaultGrant);
    })
  );
  createEffect(on([job, selection,uid], () => loadout.clearDoll(), {defer:true}));
  function invalidate() {
    revision++;
    if (simulate) loadout.selectAccount('');
    else loadout.sync();
    setAccount(undefined);
    setFilter('all');
    setPending(undefined);
    modal?.close();
  }
  createEffect(on(connected, invalidate, { defer: true }));
  onCleanup(() => {
    revision++;
  });

  async function readAccount(target: string) {
    const result = await props.request<AccountSnapshot>('GET', 'accounts/' + target);
    if (!hasInventory(result, Number(target))) throw Error(t('uidInvalid'));
    return result;
  }

  async function refresh(target: string, token: number) {
    const result = await readAccount(target);
    if (token !== revision) return;
    let inventory: LoadoutSnapshot | undefined;
    if (result.loadoutApi === 1) {
      const snapshot = await props.request<LoadoutSnapshot>('GET', 'accounts/' + target + '/loadouts');
      if (snapshot?.uid !== Number(target) || !snapshot.version || !Array.isArray(snapshot.weapons) ||
          !snapshot.starters || !Number.isInteger(snapshot.pending)) throw Error(t('uidInvalid'));
      inventory = snapshot;
    }
    if (token !== revision) return;
    loadout.sync(inventory);
    setAccount(result);
  }

  async function load() {
    if ((!simulate && !connected()) || locked() || !validUid(uid())) return;
    if (simulate) {
      revision++;
      setPending(undefined);
      setAccount(loadout.selectAccount(uid()));
      return;
    }
    invalidate();
    const token = revision;
    setWorking(true);
    try {
      await refresh(uid(), token);
    } catch (error) {
      if (token === revision) props.notify(String(error), true);
    } finally {
      setWorking(false);
    }
  }

  function review() {
    if (!allowed()) return;
    if (kind() === 'attachments') {
      openReview([], '', false, loadout.reviewEditor());
      return;
    }
    const lines = [title() + (kind() === 'bulk' ? '' : '  #' + selection().id)];
    if (quantityLimit() && job() !== 'bulkWeapons') lines.push(t('quantity') + '  × ' + count());
    if (kind() === 'characters') {
      const d = draft();
      if (!gun() || Number(d.level) !== gun()?.level || d.segment !== '') {
        lines.push(
          'Lv. ' +
            d.level +
            '  /  ' +
            (d.segment === ''
              ? l().keep
              : props.language === 'zh'
                ? d.segment + ' 锥'
                : t('segment') + '  ' + d.segment)
        );
      }
      for (const entry of related().filter((e) => d.skins.includes(e.id) && !index()?.costumes.has(e.id))) {
        lines.push(t('grantCostume') + ' · ' + name(entry) + '  #' + entry.id);
      }
      if (d.changeBond)
        lines.push(l().bond + '  ' + (gun()?.loveLevel ?? '—') + ' → ' + d.bond, t('bondConfirm'), l().vow);
      if (d.helix) lines.push(l().oneHelix);
      const { signature, groups } = options();
      const terms = rewardText[props.language];
      if (d.tier && signature && !loadout.includeFor(selection().id))
        lines.push(
          terms.signature +
            ' · ' +
            name(signature) +
            '  #' +
            signature.id +
            '  ·  ' +
            terms.newWeapon +
            '  Lv. ' +
            d.weaponLevel +
            '  ' +
            terms.tier +
            d.tier
        );
      for (const group of groups) {
        for (const { entry } of group.rows) {
          const value = d.rewards[entry.id];
          if (value)
            lines.push(
              groupName(props.language, group.key) + ' · ' + name(entry) + '  #' + entry.id + '  × ' + value
            );
        }
      }
    }
    const group = job();
    if (group === 'bulkDolls' || group === 'bulkWeapons') {
      lines.splice(0, lines.length, ...grantSummary(props.language, group, grant(), count()));
    }
    if (job() === 'bulkItems') lines.push(t('giveAllCountItemsHint'));
    const gear = canFit() && kind() === 'characters' ? loadout.reviewDoll(selection().id, draft()) : undefined;
    openReview(changes(), lines.join('\n'), kind() === 'bulk', gear);
  }

  function openReview(steps: PlanStep[], summary: string, batch: boolean, gear?: LoadoutReview | LiveReview) {
    if (!loaded() || locked() || (!steps.length && !gear)) return;
    const preview = gear && 'armory' in gear ? gear : undefined;
    if (simulate ? !preview || !loadout.valid(preview) : !!preview) return;
    if (gear && 'payload' in gear) {
      if (simulate || gear.source !== loadout.snapshot() || !canFit()) return;
      steps = liveSteps(Number(uid()), steps, gear);
    }
    const message = [summary,gear?.summary].filter(Boolean).join('\n');
    setPending({ uid: uid(), steps, summary:message, batch, loadout:preview, revision });
    setRepeatUid('');
    modal.showModal();
  }

  const canConfirm = () => {
    const plan = pending();
    return (
      !!plan &&
      plan.uid === uid() &&
      plan.revision === revision &&
      (!simulate || (!!plan.loadout && loadout.valid(plan.loadout))) &&
      loaded() &&
      !locked() &&
      (kind() === 'quick' || allowed()) &&
      (!plan.batch || repeatUid() === plan.uid)
    );
  };
  function setApplying(active: boolean) {
    setWorking(active);
    props.onApplying(active);
  }

  async function apply() {
    const plan = pending();
    if (!plan || !canConfirm()) return;
    // Offline reviews never fall through to the account request loop.
    if (simulate) {
      if (!plan.loadout) return;
      modal.close();
      setPending(undefined);
      setAccount(loadout.confirm(plan.loadout, plan.steps));
      if (kind() === 'characters') loadout.clearDoll();
      if (kind() === 'attachments' && !attachments.useDraft()) attachments.maximize();
      // The preview inventory already shows the result. A second toast covers the footer.
      if (plan.loadout.armory === plan.loadout.before.armory) {
        props.notify(at('offline') + ' · UID ' + plan.uid + ' · ' + l().done);
      }
      return;
    }
    if (plan.loadout) return;
    const token = revision;
    setApplying(true);
    let completed = 0;
    let pendingTier = false;
    let issued: LoadoutResult | undefined;
    try {
      modal.close();
      setPending(undefined);
      const checkAccount = () => {
        if (token !== revision || !loaded() || uid() !== plan.uid) throw Error(l().failed);
      };
      for (const step of plan.steps) {
        checkAccount();
        if (plan.steps.length > 1) setProgress((completed + 1) + ' / ' + plan.steps.length);
        if ('train' in step) {
          const id = Number(plan.uid);
          const changes =
            step.train === 'dolls'
              ? trainDolls(id, step, await readAccount(plan.uid))
              : trainWeapons(id, step, await props.request<WeaponList>('GET', 'accounts/' + id + '/weapon-mods'));
          if (!changes) throw Error(l().failed);
          const label = step.train === 'dolls' ? t('characters') : t('weapons');
          const report = (successes: number) => setProgress(label + ' · ' + successes + ' / ' + changes.length);
          report(0);
          for (const [n, change] of changes.entries()) {
            checkAccount();
            await props.request('POST', change.path, change.body);
            report(n + 1);
          }
          setProgress('');
          completed++;
          continue;
        }
        const upgrade = step.signature && step.signature.tier > 1 ? step.signature : undefined;
        const before = upgrade ? await readAccount(plan.uid) : undefined;
        checkAccount();
        if (isLoadoutStep(step)) {
          issued = await props.request<LoadoutResult>('POST', step.path, step.body);
        } else {
          await props.request('POST', step.path, step.body);
        }
        if (before && upgrade) {
          pendingTier = true;
          checkAccount();
          const after = await readAccount(plan.uid);
          const stats = signatureUpgrade(Number(plan.uid), upgrade, before, after);
          if (!stats) throw Error(rewardText[props.language].uncertain);
          checkAccount();
          await props.request('POST', stats.path, stats.body);
          pendingTier = false;
        }
        completed++;
      }
      props.setLastAction('UID ' + plan.uid + ' · ' + plan.summary.split('\n')[0]);
      if (token !== revision) return;
      setProgress(t('refresh'));
      await refresh(plan.uid, token);
      if (token !== revision) return;
      const receipt = [l().done, 'UID ' + plan.uid];
      if (issued) {
        if (kind() === 'attachments' && !attachments.useDraft()) attachments.maximize();
        if (issued.createdWeapons) receipt.push(at('newWeapons') + ' × ' + issued.createdWeapons);
        if (issued.createdParts) receipt.push(at('newParts') + ' × ' + issued.createdParts);
        if (issued.upgradedParts) receipt.push(at('upgraded') + ' × ' + issued.upgradedParts);
        if (issued.returnedParts) receipt.push(at('oldParts') + ' × ' + issued.returnedParts);
      }
      props.notify(receipt.join(' · '));
    } catch (error) {
      if (token === revision) invalidate();
      // A failed response can follow a successful write. Never resend a partially applied plan.
      const status = l().done + ' ' + completed + '/' + plan.steps.length + (progress() ? ' · ' + progress() : '');
      props.setLastAction('UID ' + plan.uid + ' · ' + status);
      const warning = pendingTier ? rewardText[props.language].partial : '';
      props.notify(
        status + ' · ' + warning + (String(error).includes(l().failed) ? '' : String(error) + ' · ') + l().failed,
        true
      );
    } finally {
      setProgress('');
      setApplying(false);
    }
  }

  // Only allow bundled, relative catalog art. Merged server rows may have no image.
  function Art(p: { entry?: CatalogEntry }) {
    const src = () => p.entry?.image;
    const frame = createMemo(() => portraitFrame(src()));
    return (
      <Show
        when={/^\/catalog\/[\w-]+\/[\w.-]+\.(webp|png|jpg)$/i.test(src() ?? '')}
        fallback={
          kind() === 'weaponSkins' ? (
            <MissingSkin language={props.language} />
          ) : (
            <span class="lo-placeholder">
              <Package size={27} />
              <code>#{p.entry?.id}</code>
            </span>
          )
        }
      >
        <img
          src={src()}
          alt=""
          loading="lazy"
          draggable={false}
          data-icon={frame()?.icon}
          style={frame()?.style}
        />
      </Show>
    );
  }

  function itemTile(entry: CatalogEntry) {
    return (
      <button
        type="button"
        class="lo-tile lo-item-tile"
        aria-pressed={selection()?.id === entry.id}
        title={name(entry) + ' · #' + entry.id}
        onClick={() => setSelectedId(entry.id)}
      >
        <span class="lo-art">
          <Show when={entry.image} fallback={<Package size={27} />}>
            <Art entry={entry} />
          </Show>
        </span>
        <Show when={owned(entry.id)}>
          <span class="lo-have">
            <Check size={11} />
            {amount(entry.id)}
          </span>
        </Show>
        <span class="lo-tile-name">{name(entry)}</span>
        <code>#{entry.id}</code>
        <Show when={selection()?.id === entry.id}>
          <i>
            <Check size={11} />
          </i>
        </Show>
      </button>
    );
  }

  function weaponTitle(entry: CatalogEntry) {
    const links = weapons.get(entry.id)?.links ?? [];
    return [
      name(entry) + ' · #' + entry.id,
      ...links.map((link) => catalogLabel(link.relation, props.language) + ' · ' + dollName(link.doll)),
    ].join(' / ');
  }

  function lookOwner(entry: CatalogEntry) {
    const doll = entry.gunId && byId().get(entry.gunId);
    return doll ? name(doll) : undefined;
  }

  return (
    <div class="local-ops" lang={props.language}>
      <div class="lo-target">
        <div class="lo-local">
          <span class="lo-mark">
            <ShieldCheck size={19} />
          </span>
          <div>
            <small>GRIFFIN / LOCAL</small>
            <b>{t('accountUid')}</b>
          </div>
        </div>
        <form
          onSubmit={(e) => {
            e.preventDefault();
            void load();
          }}
        >
          <input
            aria-label={t('accountUid')}
            placeholder="UID"
            inputmode="numeric"
            autocomplete="off"
            disabled={working()}
            value={uid()}
            onInput={(e) => {
              invalidate();
              setUid(e.currentTarget.value.trim());
            }}
          />
          <button disabled={(!simulate && !connected()) || locked() || !validUid(uid())}>
            {working() ? <LoaderCircle class="animate-spin" size={14} /> : <RefreshCw size={14} />}
            {loaded() ? t('refresh') : l().load}
          </button>
        </form>
        <Show when={progress()}>
          <strong class="lo-bulk-progress" role="status">
            {progress()}
          </strong>
        </Show>
        <div class="lo-identity" aria-live="polite">
          <Show
            when={loaded() && account()}
            fallback={<span>{simulate ? at('readHint') : !props.local ? l().local : !connected() ? l().offline : l().loadFirst}</span>}
          >
            {(a) => (
              <>
                <b>{simulate ? at('mockAccount') + ' · ' + uid() : a().account.email || t('guestAccount')}</b>
                <Show when={!canFit() && ['quick','characters','attachments'].includes(kind())}>
                  <span>{at('serverUpdate')}</span>
                </Show>
                <Show when={a().commander}>{(c) => <span>Lv. {c().level}</span>}</Show>
                <span>
                  {t('characters')} {a().inventory.guns.length}
                </span>
                <span>
                  {t('weapons')} {a().inventory.weapons.length}
                </span>
              </>
            )}
          </Show>
        </div>
      </div>
      <div class="lo-sections" inert={working()} role="group" aria-label={t('navLocalOps')}>
        <For each={sections}>
          {(s) => (
            <button type="button" aria-pressed={kind() === s.id} onClick={() => switchSection(s.id)}>
              <s.icon size={19} strokeWidth={2.1} />
              {sectionName(s)}
            </button>
          )}
        </For>
      </div>

      <div
        class="lo-layout"
        data-page={kind()}
        classList={{ 'lo-dolls': kind() === 'characters' }}
        inert={working()}
      >
        <loadout.Dialogs />
        <Show when={kind() === 'quick'}>
          <QuickHome
            offlinePreview={simulate}
            loadout={showGear() ? args => <loadout.Quick {...args}/> : undefined}
            pendingParts={loadout.pendingCount()}
            ownedWeapons={loadout.held()}
            starterWeapons={loadout.starterCount()}
            language={props.language}
            t={t}
            items={itemLookup()}
            art={(e) => <Art entry={e} />}
            name={name}
            inventory={index()?.items}
            uid={Number(uid())}
            loaded={loaded()}
            busy={locked()}
            review={(steps,summary,batch,gear) => openReview(steps,summary,batch,
              gear && canFit() && (simulate || gear.copies || gear.refine || gear.weaponLevel || gear.parts || gear.ownedParts)
                ? loadout.reviewBatch(gear) : undefined)}
            preview={l().preview}
            loadFirst={l().loadFirst}
            warning={simulate ? at('retype') : l().batchWarning}
            openItems={() => {
              setCategory('');
              setSubtype('');
              switchSection('items');
            }}
          />
        </Show>
        <Show when={kind() === 'attachments'}>
          <AttachmentPanel
            offlinePreview={simulate}
            loadout={<loadout.Bar/>}
            stock={<loadout.StockButton/>}
            submit={<button class="lo-apply wl-submit" disabled={!allowed()} onClick={review}>
              {!loaded() ? l().loadFirst : canFit() ? at('reviewGrant') : at('serverUpdate')}<ArrowRight size={15}/>
            </button>}
            workspace={attachments}
            language={props.language}
            entry={(id) => byId().get(id)}
            art={(entry) => <Art entry={entry} />}
          />
        </Show>
        <Show when={kind() === 'darkov'}>
          <DarkovOpsPanel
            local={props.local}
            language={props.language}
            connected={connected()}
            busy={props.busy}
            localCatalog={props.catalog}
            workspace={{ uid: loaded() ? Number(uid()) : undefined, setApplying }}
            request={props.request}
            notify={props.notify}
            setLastAction={props.setLastAction}
          />
        </Show>
        <Show when={!standalone(kind())}>
          <section class="lo-library">
            <Show
              when={kind() !== 'bulk'}
              fallback={
                <div class="lo-batch">
                  <h3>{l().bulk}</h3>
                  <For each={bulkActions}>
                    {(a) => (
                      <button
                        type="button"
                        classList={{ 'lo-risk': a.id.startsWith('clean') }}
                        aria-pressed={a.id === bulk()}
                        onClick={() => setBulk(a.id)}
                      >
                        <a.icon size={16} />
                        {a.id.startsWith('clean') ? t('resetAmounts') + ' · ' : ''}
                        {t(a.key)}
                        <ChevronRight size={16} />
                      </button>
                    )}
                  </For>
                </div>
              }
            >
              <div class="lo-toolbar">
                <Show when={kind() === 'items' && category()}>
                  <ItemHeading language={props.language} back={() => chooseCategory('')} />
                </Show>
                <div class="lo-search">
                  <Search size={16} />
                  <input
                    title={searchLabel()}
                    aria-label={searchLabel()}
                    placeholder={searchLabel()}
                    value={query()}
                    onInput={(e) => {
                      setQuery(e.currentTarget.value);
                      resetList();
                    }}
                  />
                  <Show when={query()}>
                    <button
                      aria-label={t('clearSelection')}
                      onClick={() => {
                        setQuery('');
                        resetList();
                      }}
                    >
                      <X size={15} />
                    </button>
                  </Show>
                </div>
                <Show when={expanded() && cards() && kind() !== 'characters'}>
                  <div class="lo-inline-filters lo-catalog-filters" lang={props.language}>
                    {equipmentFilters(true)}
                  </div>
                </Show>
                <Show when={kind() === 'characters'}>
                  <div class="lo-roster-tools">
                    <RosterRank language={props.language} choices={facets()} change={changeFacets} />
                    <DateSwitch language={props.language} dates={dates()} change={changeVisibility} showSquad />
                  </div>
                  <RosterSort
                    language={props.language}
                    order={sort()}
                    change={(v) => {
                      setSort(v);
                      resetList();
                    }}
                  />
                </Show>
                <Show when={kind() === 'costumes'}>
                  <DateSwitch language={props.language} dates={outfitDates()} change={setOutfitDates} />
                </Show>
                <Show when={kind() === 'weapons' || kind() === 'costumes'}>
                  <GearSort
                    arm={kind() === 'weapons'}
                    language={props.language}
                    order={kind() === 'weapons' ? armOrder() : lookOrder()}
                    change={(v) => {
                      if (kind() === 'weapons' && v !== 'cnLatest' && v !== 'globalLatest') setArmOrder(v);
                      else setLookOrder(v);
                      resetList();
                    }}
                  />
                </Show>
                <Show when={kind() === 'items'}>
                  <ItemFilters
                    language={props.language}
                    tabs={subgroups().tabs}
                    value={subtype()}
                    all={l().all}
                    change={(next) => {
                      setSubtype(next);
                      resetList();
                    }}
                  />
                  <ItemPicker
                    language={props.language}
                    value={category()}
                    sections={itemSections()}
                    pick={chooseCategory}
                  />
                </Show>
                <Show when={loaded()}>
                  <select
                    aria-label={t('group')}
                    value={filter()}
                    onChange={(e) => {
                      setFilter(e.currentTarget.value as ReturnType<typeof filter>);
                      resetList();
                    }}
                  >
                    <For each={['all', 'owned', 'missing'] as const}>
                      {(f) => <option value={f}>{l()[f]}</option>}
                    </For>
                  </select>
                </Show>
                <span>
                  {filtered().length.toLocaleString()} {t('results')}
                </span>
                <Show when={cards()}>
                  <button
                    class="lo-filter-toggle"
                    title={words().filters}
                    aria-label={words().filters}
                    aria-expanded={expanded()}
                    onClick={() => setExpanded((v) => !v)}
                  >
                    <SlidersHorizontal size={16} />
                  </button>
                </Show>
                <button
                  class="lo-clear"
                  classList={{ 'lo-active': hasFilters() }}
                  aria-label={words().reset}
                  title={words().reset}
                  onClick={clearFilters}
                >
                  <RotateCcw size={17} />
                </button>
              </div>
              <Show when={expanded() && cards()}>
                <div class="lo-facets">
                  <Show when={kind() === 'characters'}>
                    <RosterFilters
                      language={props.language}
                      choices={facets()}
                      change={changeFacets}
                      showSquad={dates().squad}
                    />
                  </Show>
                  {equipmentFilters(false)}
                </div>
              </Show>
              <div
                ref={grid}
                class="lo-grid"
                classList={{
                  'lo-portrait': isPortrait(),
                  'lo-goods': kind() === 'items',
                  'lo-item-overview': overview(),
                }}
              >
                <Show when={overview() && itemSections().length}>
                  <ItemOverview
                    language={props.language}
                    sections={itemSections()}
                    pick={chooseCategory}
                    selected={selection()?.id}
                    tile={itemTile}
                  />
                </Show>
                <Show when={!overview() || !itemSections().length}>
                  <For
                    each={shown()}
                    fallback={
                      <div class="lo-empty">
                        <Search size={28} />
                        {t('noMatches')}
                      </div>
                    }
                  >
                    {(entry) =>
                      kind() === 'characters' ? (
                        <DollCard
                          dates={dates()}
                          id={entry.id}
                          name={name(entry)}
                          language={props.language}
                          selected={entry.id === selection()?.id}
                          amount={owned(entry.id) ? amount(entry.id) : ''}
                          pick={() => setSelectedId(entry.id)}
                          showHistory={(region) => setHistory({ id: entry.id, region })}
                        >
                          <Art entry={entry} />
                        </DollCard>
                      ) : kind() === 'items' ? (
                        itemTile(entry)
                      ) : kind() === 'costumes' ? (
                        <OutfitCard
                          entry={entry}
                          language={props.language}
                          name={name(entry)}
                          owner={lookOwner(entry)}
                          held={owned(entry.id) ? amount(entry.id) : ''}
                          dates={outfitDates()}
                          selected={entry.id === selection()?.id}
                          pick={() => setSelectedId(entry.id)}
                        >
                          <Art entry={entry} />
                        </OutfitCard>
                      ) : kind() === 'weapons' ? (
                        <button
                          type="button"
                          class="lo-tile lo-weapon-tile"
                          aria-pressed={entry.id === selection()?.id}
                          title={weaponTitle(entry)}
                          onClick={() => setSelectedId(entry.id)}
                        >
                          <span class="lo-art">
                            <Art entry={entry} />
                          </span>
                          <Show when={owned(entry.id)}>
                            <span class="lo-have">
                              <Check size={11} />
                              {amount(entry.id)}
                            </span>
                          </Show>
                          <WeaponCaption
                            id={entry.id}
                            name={name(entry)}
                            language={props.language}
                            doll={dollName}
                          />
                        </button>
                      ) : (
                        <SkinCard
                          entry={entry}
                          language={props.language}
                          name={name(entry)}
                          doll={dollName}
                          held={owned(entry.id) ? amount(entry.id) : ''}
                          selected={entry.id === selection()?.id}
                          pick={() => setSelectedId(entry.id)}
                        >
                          <Art entry={entry} />
                        </SkinCard>
                      )
                    }
                  </For>
                </Show>
              </div>
              <Show when={pages() > 1}>
                <div class="lo-pager">
                  <span>
                    {filtered().length ? current() * pageSize + 1 : 0}–{current() * pageSize + shown().length} /{' '}
                    {filtered().length.toLocaleString()}
                  </span>
                  <button
                    aria-label={l().page + ' −1'}
                    disabled={!current()}
                    onClick={() => {
                      setPage(current() - 1);
                      grid?.scrollTo(0, 0);
                    }}
                  >
                    <ChevronLeft size={16} />
                  </button>
                  <input
                    type="number"
                    min="1"
                    max={pages()}
                    aria-label={l().page}
                    value={current() + 1}
                    onChange={(e) => {
                      const n = Math.floor(e.currentTarget.valueAsNumber);
                      if (Number.isFinite(n)) setPage(Math.max(0, Math.min(pages() - 1, n - 1)));
                      e.currentTarget.value = String(current() + 1);
                      grid?.scrollTo(0, 0);
                    }}
                  />
                  <span>/ {pages()}</span>
                  <button
                    aria-label={l().page + ' +1'}
                    disabled={current() + 1 >= pages()}
                    onClick={() => {
                      setPage(current() + 1);
                      grid?.scrollTo(0, 0);
                    }}
                  >
                    <ChevronRight size={16} />
                  </button>
                </div>
              </Show>
            </Show>
          </section>

          <aside class="lo-detail" classList={{ 'lo-risk': danger() }}>
            <Show
              when={selection() || kind() === 'bulk'}
              fallback={
                <div class="lo-empty">
                  <Layers size={32} />
                  {l().noData}
                </div>
              }
            >
              <div class="lo-hero" classList={{ 'lo-portrait': isPortrait(), 'lo-bulk-hero': kind() === 'bulk' }}>
                <div class="lo-hero-art">
                  <Show when={kind() !== 'bulk'} fallback={danger() ? <Trash2 size={72} /> : <Layers size={72} />}>
                    <Art entry={selection()} />
                  </Show>
                </div>
                <div class="lo-hero-info">
                  <small>
                    <i />
                    {sectionName(sections.find((s) => s.id === kind())!).toUpperCase()}{' '}
                    {selection() ? ' / ' + selection().id : ''}
                  </small>
                  <h2>{kind() === 'weaponSkins' ? skinName(title()) : title()}</h2>
                  <Show when={selection()?.names?.en && name(selection()) !== selection().names?.en}>
                    <p>{selection().names?.en}</p>
                  </Show>
                  <Show when={loaded() && selection()}>
                    <span>
                      {l().current} · {amount(selection().id)}
                    </span>
                  </Show>
                </div>
              </div>
              <div class="lo-edit">
                <Show when={kind() === 'characters' && selection()?.id} keyed>
                  {(_id) => (
                    <DollEditor
                      loadout={showGear() && <loadout.DollShortcut id={_id} tier={draft().tier} weaponLevel={draft().weaponLevel} />}
                      options={options()}
                      language={props.language}
                      draft={draft()}
                      hasGun={!!gun()}
                      text={l()}
                      update={(patch) => setDraft((old) => ({ ...old, ...patch }))}
                      level={t('level')}
                      segment={t('segment')}
                      warning={t('bondConfirm')}
                      costumes={related()}
                      owned={(skinId) => !!index()?.costumes.has(skinId)}
                      name={name}
                      art={(entry) => <Art entry={entry} />}
                    />
                  )}
                </Show>
                <Show when={kind() === 'weapons' && selection()?.id} keyed>
                  {(_id) => (
                    <>
                      <WeaponInfo
                        id={selection().id}
                        doll={dollName}
                        language={props.language}
                        portrait={(id) => <Art entry={byId().get(id)} />}
                      />
                      <section class="lo-weapon-quantity">
                        <h3>
                          <Layers size={17} />
                          {t('copies')} <code>1–50</code>
                        </h3>
                        <PresetNumber
                          language={props.language}
                          label={t('copies')}
                          value={count()}
                          max={50}
                          change={setCount}
                          weapon
                        />
                      </section>
                    </>
                  )}
                </Show>
                <Show when={kind() === 'items'}>
                  <h3 class="lo-item-kind">
                    <Package size={17} />
                    {categoryName(groupOf(selection().id), props.language)}
                  </h3>
                </Show>
                <Show when={kind() !== 'weapons' && job() !== 'bulkWeapons' && quantityLimit()}>
                  {(limit) => (
                    <div class="lo-quantity">
                      <label>
                        {t('quantity')} (1–{limit().toLocaleString()})
                        <input
                          type="number"
                          min="1"
                          max={limit()}
                          value={count()}
                          onInput={(e) => setCount(e.currentTarget.value)}
                        />
                      </label>
                      <div>
                        <For each={[1, 5, 10, 50, 100, 1000].filter((n) => n <= limit())}>
                          {(n) => (
                            <button aria-pressed={count() === String(n)} onClick={() => setCount(String(n))}>
                              ×{n}
                            </button>
                          )}
                        </For>
                      </div>
                    </div>
                  )}
                </Show>
                <Show when={kind() === 'weaponSkins' && selection()} keyed>
                  {(entry) => (
                    <SkinInfo
                      entry={entry}
                      language={props.language}
                      doll={dollName}
                      weapon={weaponNames().get(entry.weaponId ?? 0)}
                      portrait={(id) => <Art entry={byId().get(id)} />}
                    />
                  )}
                </Show>
                <Show when={kind() === 'costumes'}>
                  <OutfitInfo
                    entry={selection()}
                    language={props.language}
                    dates={outfitDates()}
                    owner={lookOwner(selection())}
                    portrait={<Art entry={byId().get(selection().gunId ?? 0)} />}
                  />
                </Show>
                <Show when={kind() === 'bulk'}>
                  <Show when={bulk() === 'bulkDolls' || bulk() === 'bulkWeapons'}>
                    <GrantControls
                      language={props.language}
                      group={bulk() === 'bulkDolls' ? 'bulkDolls' : 'bulkWeapons'}
                      options={grant()}
                      change={setGrant}
                      copies={count()}
                      setCopies={setCount}
                    />
                  </Show>
                  <Show when={bulk() === 'bulkItems'}>
                    <p>{t('giveAllCountItemsHint')}</p>
                  </Show>
                  <Show when={bulk() === 'bulkHelix'}>
                    <p>{t('helixHint')}</p>
                  </Show>
                  <Show when={danger()}>
                    <p>{t('resetHint')}</p>
                  </Show>
                  <p class="lo-warning">
                    <CircleAlert size={16} />
                    {l().batchWarning}
                  </p>
                </Show>
                <Show when={kind() === 'weapons' && related().length > 0}>
                  <div class="lo-related">
                    <h3>
                      <Paintbrush size={17} />
                      {l().relatedWeapon} <code>{related().length}</code>
                    </h3>
                    <div>
                      <For each={related()}>
                        {(e) => (
                          <button title={name(e) + ' · #' + e.id} onClick={() => switchSection('weaponSkins', e)}>
                            <span class="lo-art">
                              <Art entry={e} />
                            </span>
                            <span>{name(e)}</span>
                          </button>
                        )}
                      </For>
                    </div>
                  </div>
                </Show>
                <button class="lo-apply" disabled={!allowed()} onClick={review}>
                  {loaded()
                    ? ['costumes', 'weaponSkins'].includes(job()) && owned(selection()?.id)
                      ? l().owned
                      : l().preview
                    : l().loadFirst}
                  <Show when={changes().length > 1}> · {changes().length}</Show>
                  <ArrowRight size={16} />
                </button>
              </div>
            </Show>
          </aside>
        </Show>
      </div>
      <Show when={history()} keyed>
        {(record) => (
          <BannerDialog
            language={props.language}
            id={record.id}
            initialRegion={record.region}
            close={() => setHistory(undefined)}
            name={(key) => {
              const item = props.catalog.characters.find((entry) => entry.id === key);
              return item ? name(item) : '#' + key;
            }}
          />
        )}
      </Show>
      <dialog
        class="lo-dialog"
        classList={{'wl-review': simulate || !!pending()?.steps.some(isLoadoutStep)}}
        aria-labelledby="lo-review-title"
        ref={modal}
        onClose={() => { if (!modal.open) setPending(undefined); }}
      >
        <Show when={pending()}>
          {(plan) => (
            <>
              <h3 id="lo-review-title">
                {l().preview} · UID {plan().uid}
              </h3>
              <div>{plan().summary}</div>
              <Show when={!simulate && plan().steps.some(isLoadoutStep)}>
                <p>{at('liveHint')}</p>
              </Show>
              <p>{simulate ? at('reviewHint') + (plan().batch ? ' ' + at('retype') : '') : plan().batch ? l().batchWarning : l().warning}</p>
              <Show when={plan().batch}>
                <input
                  aria-label={t('accountUid')}
                  placeholder="UID"
                  autocomplete="off"
                  inputmode="numeric"
                  value={repeatUid()}
                  onInput={(e) => setRepeatUid(e.currentTarget.value)}
                />
              </Show>
              <footer>
                <button onClick={() => modal.close()}>{l().cancel}</button>
                <button class="lo-apply" disabled={!canConfirm()} onClick={() => void apply()}>
                  {l().confirm}
                </button>
              </footer>
            </>
          )}
        </Show>
      </dialog>
    </div>
  );
}
