import { For, Show, Suspense, lazy, createEffect, createMemo, createSignal, on, onCleanup, onMount, type JSX } from 'solid-js';
import { invoke } from '@tauri-apps/api/core';
import {
  Activity, CalendarDays, ArrowRight, Boxes, Check, CircleHelp, Command, Database,
  Gauge, Gift, KeyRound, LayoutDashboard, LoaderCircle, LogOut, Monitor, Package, PanelsTopLeft, Pencil, Plus, RefreshCw,
  Search, Server, ShieldCheck, TerminalSquare, Trash2, Users, Wifi, X, Zap, Wrench, Smartphone, Snowflake, Sparkles,
} from 'lucide-solid';
import { copy, isLanguage, languages, type Language, type TranslationKey } from '../i18n';
import gmCatalogUrl from '../data/gm-catalog.json?url';
import traitMapping from '../data/trait_mapping.json';
import { catalogName, type CatalogEntry, type LocalCatalog } from './localCatalog';
import '../styles/tech-theme.css';
import ServerPanel from './ServerPanel';
import ApkPatcherPanel from './ApkPatcherPanel';
import DarkovOpsPanel from './DarkovOpsPanel';
import ControlRoomOpsCard from './ControlRoomOpsCard';
import { Lights, SantaHat, Snow, SnowDrift, celebrate, createChristmas } from './Christmas';

const LocalOperations = lazy(() => import('./LocalOperations'));

type TraitMeta = {
  name: string; category: string; type?: number; group?: number;
  maxLevel?: number; levels?: string[]; description?: string;
  element?: string; stat?: string; scaling?: string; dps?: boolean;
};
const traitMap = traitMapping as unknown as Record<string, TraitMeta>;
const CATEGORY_NAMES = ['', 'Bulwark', 'Vanguard', 'Support', 'Sentinel'];
// trait_mapping.json is keyed by group id; full entry ids encode group * 100 + level
const mappedTrait = (id: number): TraitMeta | undefined =>
  traitMap[String(id)] ?? traitMap[String(Math.floor(id / 100))];

type Tab = 'server' | 'apk' | 'overview' | 'accounts' | 'operations' | 'events' | 'commands' | 'localOps';
type GameEvent = { id: number; type: number; name: string; icon: string; officialOpen: number; officialClose: number; open: number | null; close: number | null; nameEn?: string; nameEs?: string };
type Account = { uid: number; email: string; isGuest: boolean; timeLastLogin: string; selected?: boolean };
type ServerStatus = { uptimeSeconds: number; database: string; accounts: number | null; online: number };
type GameCommand = { name: string; description: string; usage: string };
type TraitEntry = { id: number; name: string; type: number; group: number; level: number; value: number; };
type SlotData = { slot: number; coreId: number | null; stcId?: number | null; type?: number | null; pluginId: string | null; editable: boolean; traits: { id: number; level: number; name?: string }[] };
type WeaponModAffixOption = { property: number; kind: number; min: number; max: number; step: number; tiers: number[] };
type WeaponModAffixSlot = { slot: number; enabled: boolean; property: number; value: number; kind: number; calibrationPermille: number; options: WeaponModAffixOption[] };
type WeaponModDataItem = { modId: number; modUid: string; weaponModId: number; rank: number; level: number; locked: boolean; powerId: number; effectId: number; availablePowers: number[]; affixes: WeaponModAffixSlot[] };
type WeaponSlotItem = { slot: number; mod: WeaponModDataItem | null };
type AccountWeaponModsItem = { weaponInstanceId: number; weaponId: number; level: number; breakTimes: number; gunId: number; hasAttachments: boolean; slots: WeaponSlotItem[] };
type AffixDraft = { slot: number; enabled: boolean; property: number; value: number; kind: number; calibrationPermille: number; options: WeaponModAffixOption[] };

const DEVELOP_PROPERTY_NAMES: Record<Language, Record<number, string>> = {
  en: {
    1: 'Attack (ATK)',
    2: 'Life (HP)',
    3: 'Defense (DEF)',
    4: 'Defense (DEF)',
    5: 'Attack %',
    6: 'Defense %',
    9: 'Crit Rate / Riot %',
    10: 'Crit DMG / Assault %',
    29: 'Attack Boost %',
    30: 'Health Boost %',
    31: 'Defense Boost %',
    32: 'Crit Rate Boost %',
    33: 'Defense Boost %',
  },
  es: {
    1: 'Ataque (ATQ)',
    2: 'Vida (PV)',
    3: 'Defensa (DEF)',
    4: 'Defensa (DEF)',
    5: 'Bonif. de ATQ %',
    6: 'Bonif. de DEF %',
    9: 'Prob. de crítico %',
    10: 'Daño crítico %',
    29: 'Bonif. de ATQ %',
    30: 'Bonif. de PV %',
    31: 'Bonif. de DEF %',
    32: 'Bonif. de crítico %',
    33: 'Bonif. de DEF %',
  },
  zh: {
    1: '攻击',
    2: '生命',
    3: '防御',
    4: '防御',
    5: '攻击加成 %',
    6: '防御加成 %',
    9: '暴击率 %',
    10: '暴击伤害 %',
    29: '攻击加成 %',
    30: '生命加成 %',
    31: '防御加成 %',
    32: '暴击加成 %',
    33: '防御加成 %',
  },
  ko: {
    1: '공격력 (ATK)',
    2: '체력 (HP)',
    3: '방어력 (DEF)',
    4: '방어력 (DEF)',
    5: '공격력 %',
    6: '방어력 %',
    9: '치명타 확률 %',
    10: '치명타 피해 %',
    29: '공격력 증가 %',
    30: '체력 증가 %',
    31: '방어력 증가 %',
    32: '치명타 확률 증가 %',
    33: '방어력 증가 %',
  },
  ja: {
    1: '攻撃力',
    2: 'HP',
    3: '防御力',
    4: '防御力',
    5: '攻撃力 %',
    6: '防御力 %',
    9: '会心率 %',
    10: '会心ダメージ %',
    29: '攻撃力上昇 %',
    30: 'HP上昇 %',
    31: '防御力上昇 %',
    32: '会心率上昇 %',
    33: '防御力上昇 %',
  },
};

const MOD_POWER_NAMES: Record<Language, Record<number, string>> = {
  en: {
    17: 'Ultimate Pursuit',
    18: 'Double Strategy',
    19: 'Phase Strike',
    20: 'Phase Resonance',
    21: 'Emergency Repair',
    22: 'Allay Support',
    23: 'Physical Boost',
    24: 'Burn Boost',
    25: 'Freeze Boost',
    26: 'Corrosion Boost',
    27: 'Electric Boost',
    28: 'Hydro Boost',
    29: 'Tactical Calculus',
    30: 'Shielded Recovery',
    31: 'Close Assault',
    32: 'Summon Boost',
  },
  es: {
    17: 'Persecución definitiva',
    18: 'Estrategia doble',
    19: 'Golpe de fase',
    20: 'Resonancia de fase',
    21: 'Reparación de emergencia',
    22: 'Apoyo de alivio',
    23: 'Impulso físico',
    24: 'Impulso de quemadura',
    25: 'Impulso de congelación',
    26: 'Impulso de corrosión',
    27: 'Impulso eléctrico',
    28: 'Impulso hidro',
    29: 'Cálculo táctico',
    30: 'Recuperación blindada',
    31: 'Asalto cercano',
    32: 'Impulso de invocación',
  },
  zh: {
    17: '制胜追进',
    18: '双重对策',
    19: '异位打击',
    20: '异位提振',
    21: '应急修复',
    22: '减伤支援',
    23: '实弹增幅',
    24: '灼热增幅',
    25: '冰点增幅',
    26: '强蚀增幅',
    27: '电场增幅',
    28: '激流增幅',
    29: '战术演算',
    30: '护盾守愈',
    31: '迫近强攻',
    32: '巅峰召唤',
  },
  ko: {
    17: '극한 추격',
    18: '이중 전략',
    19: '위상 타격',
    20: '위상 공명',
    21: '긴급 수리',
    22: '아군 지원',
    23: '물리 강화',
    24: '연소 강화',
    25: '빙결 강화',
    26: '부식 강화',
    27: '전도 강화',
    28: '탁류 강화',
    29: '전술 연산',
    30: '방패 회복',
    31: '근접 강습',
    32: '소환 강화',
  },
  ja: {
    17: '制勝追進',
    18: '二重対策',
    19: '位相打撃',
    20: '位相共鳴',
    21: '応急修復',
    22: '軽減支援',
    23: '実弾増幅',
    24: '燃焼増幅',
    25: '氷結増幅',
    26: '酸蝕増幅',
    27: '電導増幅',
    28: '濁流増幅',
    29: '戦術演算',
    30: 'シールド回復',
    31: '近接強襲',
    32: '召喚増幅',
  },
};

const PERCENT_PROPERTIES = new Set([5, 6, 9, 10, 29, 30, 31, 32, 33]);
const isPercentProperty = (prop: number, kind?: number) => kind === 2 || PERCENT_PROPERTIES.has(prop);
const formatAffixValue = (val: number, prop: number, kind?: number) =>
  isPercentProperty(prop, kind) ? `${(val / 10).toFixed(1)}%` : String(val);
const effectiveAffixValue = (val: number, permille: number) => Math.ceil((val * (1000 + permille)) / 1000);

const routeDefs: { id: Tab; key: TranslationKey; icon: typeof LayoutDashboard }[] = [
  { id: 'server', key: 'navServer', icon: Server },
  { id: 'apk', key: 'navApk', icon: Smartphone },
  { id: 'overview', key: 'navOverview', icon: LayoutDashboard },
  { id: 'accounts', key: 'navAccounts', icon: Users },
  { id: 'operations', key: 'navOperations', icon: Boxes },
  { id: 'localOps', key: 'navLocalOps', icon: PanelsTopLeft },
  { id: 'events', key: 'navEvents', icon: CalendarDays },
  { id: 'commands', key: 'navCommands', icon: TerminalSquare },
];
const emptyCatalog: LocalCatalog = { characters: [], weapons: [], items: [], costumes: [], weaponSkins: [] };

export default function GMApp() {
  // The theme follows the user across pages for this session only.
  const [appVersion, setAppVersion] = createSignal('');
  const [applying, setApplying] = createSignal(false);
  const [theme, chooseTheme] = createSignal<'classic' | 'tech'>('classic');
  const [language, setLanguage] = createSignal<Language>('es');
  const t = (key: TranslationKey, params?: Record<string, string | number>) => {
    let text = copy[language()][key] ?? copy.en[key] ?? key;
    if (params) for (const [name, value] of Object.entries(params)) text = text.replaceAll(`{${name}}`, String(value));
    return text;
  };
  const [tab, setTab] = createSignal<Tab>('server');
  const [opsMode, setOpsMode] = createSignal<'normal' | 'darkov'>('normal');
  const [address, setAddress] = createSignal((typeof localStorage !== 'undefined' && localStorage.getItem('gm.address')) || 'https://127.0.0.1');
  const [token, setToken] = createSignal('');
  const [connected, setConnected] = createSignal(false);
  const [busy, setBusy] = createSignal(false);
  const [status, setStatus] = createSignal<ServerStatus>();
  const [localCatalog, setLocalCatalog] = createSignal<LocalCatalog>(emptyCatalog);
  const [giveUid, setGiveUid] = createSignal('');
  const [giveKind, setGiveKind] = createSignal<'dolls' | 'items' | 'weapons' | 'weaponSkins'>('dolls');
  const [giveCount, setGiveCount] = createSignal('9999');
  const [giveMaxed, setGiveMaxed] = createSignal(true);
  const [helixUid, setHelixUid] = createSignal('');
  const [helixGun, setHelixGun] = createSignal('');
  const [accounts, setAccounts] = createSignal<Account[]>([]);
  const [accountQuery, setAccountQuery] = createSignal('');
  const [accountDetail, setAccountDetail] = createSignal<Record<string, unknown>>();
  const [commanderLevel, setCommanderLevel] = createSignal('60');
  const [bondLevel, setBondLevel] = createSignal('8');
  const [coreLevel, setCoreLevel] = createSignal('60');
  const [commands, setCommands] = createSignal<GameCommand[]>([]);
  const [commandText, setCommandText] = createSignal('');
  const [commandResult, setCommandResult] = createSignal('');
  const [notice, setNotice] = createSignal<{ text: string; error?: boolean }>();
  const [lastAction, setLastAction] = createSignal('');
  const [itemUid, setItemUid] = createSignal('');
  const [itemId, setItemId] = createSignal('');
  const [itemSearch, setItemSearch] = createSignal('');
  const [itemCount, setItemCount] = createSignal('1');
  const [gunUid, setGunUid] = createSignal('');
  const [gunId, setGunId] = createSignal('');
  const [gunSearch, setGunSearch] = createSignal('');
  const [gunLevel, setGunLevel] = createSignal('60');
  const [gunSegment, setGunSegment] = createSignal('6');
  const [weaponUid, setWeaponUid] = createSignal('');
  const [weaponId, setWeaponId] = createSignal('');
  const [weaponSearch, setWeaponSearch] = createSignal('');
  const [weaponCount, setWeaponCount] = createSignal('1');
  const [chosenCostumes, setChosenCostumes] = createSignal<number[]>([]);
  const [chosenSkins, setChosenSkins] = createSignal<number[]>([]);
  const [cleanUid, setCleanUid] = createSignal('');
  const [events, setEvents] = createSignal<GameEvent[]>([]);
  const [slotsUid, setSlotsUid] = createSignal('');
  const [slotsCharacters, setSlotsCharacters] = createSignal<{ id: number; level: number; coreLevel?: number }[]>([]);
  const [selectedCharacterId, setSelectedCharacterId] = createSignal(0);
  const [slotsLoading, setSlotsLoading] = createSignal(false);
  const [slotsData, setSlotsData] = createSignal<SlotData[]>([]);
  const [slotsCatalog, setSlotsCatalog] = createSignal<TraitEntry[]>([]);
  const [wmUid, setWmUid] = createSignal('');
  const [wmLoading, setWmLoading] = createSignal(false);
  const [wmSavingWeapon, setWmSavingWeapon] = createSignal(false);
  const [wmSavingMod, setWmSavingMod] = createSignal(false);
  const [wmWeapons, setWmWeapons] = createSignal<AccountWeaponModsItem[]>([]);
  const [wmSearch, setWmSearch] = createSignal('');
  const [wmSelectedWeaponId, setWmSelectedWeaponId] = createSignal(0);
  const [wmWeaponLevel, setWmWeaponLevel] = createSignal('1');
  const [wmWeaponBreak, setWmWeaponBreak] = createSignal('1');
  const [wmSelectedSlot, setWmSelectedSlot] = createSignal(1);
  const [wmDraftAffixes, setWmDraftAffixes] = createSignal<AffixDraft[]>([]);
  const [wmDraftPowerId, setWmDraftPowerId] = createSignal(0);
  const [eventQuery, setEventQuery] = createSignal('');
  const [eventOnlyOpen, setEventOnlyOpen] = createSignal(false);
  const [eventDays, setEventDays] = createSignal('14');
  const shownEvents = createMemo(() => {
    const q = eventQuery().trim().toLowerCase();
    return events()
      .filter((e) => !eventOnlyOpen() || e.open !== null)
      .filter((e) => !q || [e.name, e.nameEn ?? '', e.nameEs ?? ''].some((n) => n.toLowerCase().includes(q)) || String(e.id) === q)
      .slice()
      .reverse()
      .slice(0, 200);
  });
  // the name in the language of the app (English/Spanish come from the global client), the Chinese one as a hint
  const eventTitle = (e: GameEvent) => (language() === 'es' ? e.nameEs || e.nameEn : language() !== 'zh' ? e.nameEn || e.nameEs : '') || e.name || '—';
  const day = (seconds: number) => (seconds ? new Date(seconds * 1000).toISOString().slice(0, 10) : '—');
  const [cleanType, setCleanType] = createSignal('items');
  let poller: number | undefined;
  let noticeTimer: number | undefined;

  const filteredCharacters = createMemo(() => {
    const query = normalizeCatalogQuery(gunSearch());
    return localCatalog().characters.filter((entry) => !query || normalizeCatalogQuery(catalogSearchText(entry)).includes(query));
  });
  const filteredWeapons = createMemo(() => {
    const query = normalizeCatalogQuery(weaponSearch());
    return localCatalog().weapons.filter((entry) => !query || normalizeCatalogQuery(catalogSearchText(entry)).includes(query));
  });
  const filteredItems = createMemo(() => {
    const query = normalizeCatalogQuery(itemSearch());
    const found = localCatalog().items.filter((entry) => !query || normalizeCatalogQuery(catalogSearchText(entry)).includes(query));
    // Items with an icon (the real, obtainable ones) first; the table also holds many retired rows.
    return [...found.filter((entry) => entry.image), ...found.filter((entry) => !entry.image)].slice(0, 600);
  });
  const costumesOfSelected = createMemo(() => localCatalog().costumes.filter((entry) => entry.gunId === Number(gunId())));
  const skinsOfSelected = createMemo(() => localCatalog().weaponSkins.filter((entry) => entry.weaponId === Number(weaponId())));
  const toggleIn = (list: () => number[], set: (value: number[]) => void, id: number) => set(list().includes(id) ? list().filter((x) => x !== id) : [...list(), id]);
  const selectedItem = createMemo(() => localCatalog().items.find((entry) => entry.id === Number(itemId())));
  const selectedCharacter = createMemo(() => localCatalog().characters.find((entry) => entry.id === Number(gunId())));
  const selectedWeapon = createMemo(() => localCatalog().weapons.find((entry) => entry.id === Number(weaponId())));

  // a remote Griffin (the Pixel behind the VPS) is trusted by the SHA-256 of its certificate, saved per address the first time (pinning)
  const isLocalAddress = (url: string) => /^https:\/\/(127\.0\.0\.1|\[::1\]|localhost)(:\d+)?\/?$/i.test(url.trim());
  const pins = (): Record<string, string> => (typeof localStorage === 'undefined' ? {} : JSON.parse(localStorage.getItem('gm.pins') ?? '{}'));
  const pinOf = (url: string) => pins()[url.trim().replace(/\/$/, '')];

  async function request<T = unknown>(method: 'GET' | 'POST' | 'DELETE', path: string, body?: unknown): Promise<T> {
    return await invoke<T>('gm_request', { baseUrl: address().trim(), method, path, token: token(), body: body ?? null, pin: pinOf(address()) ?? null });
  }

  /** The first connection to a remote server shows its certificate's fingerprint; only once the user accepts it is the token ever sent. */
  async function trustRemote(): Promise<boolean> {
    const url = address().trim().replace(/\/$/, '');
    if (isLocalAddress(url) || pinOf(url)) return true;
    const fingerprint = await invoke<string>('gm_server_fingerprint', { baseUrl: url });
    const pretty = fingerprint.match(/.{1,2}/g)?.join(':') ?? fingerprint;
    if (!window.confirm(`${t('trustCertificate')}\n\n${url}\n\nSHA-256:\n${pretty}`)) return false;
    localStorage.setItem('gm.pins', JSON.stringify({ ...pins(), [url]: fingerprint }));
    return true;
  }

  const christmas = createChristmas();
  function notify(text: string, error = false) {
    setNotice({ text, error });
    if (noticeTimer) window.clearTimeout(noticeTimer);
    noticeTimer = window.setTimeout(() => setNotice(undefined), 4600);
  }

  // Tauri rejects with a plain string; native errors are Error objects. Never render "undefined".
  function errorMessage(e: unknown): string {
    if (e instanceof Error) return e.message;
    if (typeof e === 'string') return e;
    if (e && typeof e === 'object' && 'message' in e && typeof (e as { message: unknown }).message === 'string') return (e as { message: string }).message;
    try { return JSON.stringify(e); } catch { return String(e); }
  }

  async function loadEvents() {
    setBusy(true);
    try { setEvents(await request<GameEvent[]>('GET', 'events')); }
    catch (error) { notify(String(error), true); }
    finally { setBusy(false); }
  }

  async function toggleEvent(event: GameEvent) {
    setBusy(true);
    try {
      if (event.open !== null) {
        await request('DELETE', `events/${event.id}`);
        notify(`${t('eventsClosed')}: ${event.id}`);
      } else {
        const days = Math.min(3650, Math.max(1, Number.parseInt(eventDays(), 10) || 14));
        await request('POST', `events/${event.id}`, { days });
        notify(`${t('eventsOpened')}: ${event.id}`);
      }
      setLastAction(`${event.id} · ${event.name}`);
      setEvents(await request<GameEvent[]>('GET', 'events'));
    } catch (error) { notify(String(error), true); }
    finally { setBusy(false); }
  }

  async function refreshStatus() {
    const next = await request<ServerStatus>('GET', 'status');
    setStatus(next);
    setConnected(true);
  }

  async function connect() {
    if (token().trim().length < 24) return notify(t('tokenShort'), true);
    setToken(token().trim());
    setBusy(true);
    try {
      if (!(await trustRemote())) { setBusy(false); return; }
      localStorage.setItem('gm.address', address().trim());
      const [nextStatus, commandList] = await Promise.all([
        request<ServerStatus>('GET', 'status'),
        request<GameCommand[]>('GET', 'commands'),
      ]);
      setStatus(nextStatus);
      setCommands(commandList);
      setConnected(true);
      void mergeServerCatalog();
      setLastAction(t('connectionVerified'));
      try {
        await invoke('save_gm_token', { token: token().trim(), address: address().trim() });
        notify(t('connectedMessage'));
      } catch {
        notify(t('tokenSaveFailed'), true);
      }
      if (poller) window.clearInterval(poller);
      poller = window.setInterval(() => void refreshStatus().catch((e: Error) => {
        setConnected(false); setLastAction(e.message);
      }), 5000);
    } catch (e) { setConnected(false); notify(errorMessage(e), true); }
    finally { setBusy(false); }
  }

  function disconnect() {
    if (poller) window.clearInterval(poller);
    setConnected(false); setStatus(undefined);
    setAccounts([]); setAccountDetail(undefined); setCommands([]); setLastAction(t('sessionClosed'));
  }

  async function searchAccounts() {
    setBusy(true);
    try {
      const query = encodeURIComponent(accountQuery().trim());
      const data = await request<Account[]>('GET', `accounts?q=${query}`);
      setAccounts(data); setAccountDetail(undefined);
      setLastAction(`${t('search')} · ${data.length} ${t('results').toLocaleLowerCase()}`);
    } catch (e) { notify(errorMessage(e), true); }
    finally { setBusy(false); }
  }

  async function openAccount(account: Account) {
    setAccounts((rows) => rows.map((row) => ({ ...row, selected: row.uid === account.uid })));
    try {
      const detail = await request<Record<string, unknown>>('GET', `accounts/${account.uid}`);
      setAccountDetail(detail); setLastAction(`${t('account')} ${account.uid}`);
      setCommanderLevel(String((detail.commander as { level?: number } | undefined)?.level ?? 60));
    } catch (e) { notify(errorMessage(e), true); }
  }

  async function removeCharacter(gunId: number) {
    const account = accountDetail()?.account as Record<string, unknown> | undefined;
    const uid = Number(account?.uid);
    if (!Number.isInteger(uid) || uid <= 0) return;
    if (!window.confirm(t('removeCharacterConfirm').replace('{id}', String(gunId)))) return;
    setBusy(true);
    try {
      await request('DELETE', `accounts/${uid}/characters/${gunId}`);
      setLastAction(`${t('removeCharacter')} · ${uid} · ${gunId}`);
      notify(t('characterRemoved'));
      const row = accounts().find((r) => r.uid === uid);
      if (row) await openAccount(row);
    } catch (e) { notify(errorMessage(e), true); }
    finally { setBusy(false); }
  }

  async function applyCommanderLevel() {
    const account = accountDetail()?.account as Record<string, unknown> | undefined;
    const uid = Number(account?.uid);
    const level = Number(commanderLevel());
    if (!Number.isInteger(uid) || uid <= 0) return;
    if (!Number.isInteger(level) || level < 1 || level > 60) { notify(t('commanderLevelInvalid'), true); return; }
    setBusy(true);
    try {
      await request('POST', `accounts/${uid}/commander-level`, { level });
      setLastAction(`${t('commanderLevel')} · ${uid} · ${level}`);
      notify(t('commanderLevelDone'));
      const row = accounts().find((r) => r.uid === uid);
      if (row) await openAccount(row);
    } catch (e) { notify(errorMessage(e), true); }
    finally { setBusy(false); }
  }

  async function resetSelectedPassword() {
    const account = accountDetail()?.account as Record<string, unknown> | undefined;
    const uid = Number(account?.uid);
    if (!Number.isInteger(uid) || uid <= 0) return;
    const password = window.prompt(t('resetPasswordPrompt').replace('{uid}', String(uid)));
    if (password === null || password === '') return;
    setBusy(true);
    try {
      await request('POST', `accounts/${uid}/password`, { password });
      setLastAction(`${t('resetPassword')} · ${uid}`);
      notify(t('passwordReset'));
    } catch (e) { notify(errorMessage(e), true); }
    finally { setBusy(false); }
  }

  async function deleteSelectedAccount() {
    const account = accountDetail()?.account as Record<string, unknown> | undefined;
    const uid = Number(account?.uid);
    if (!Number.isInteger(uid) || uid <= 0 || accountDetail()?.online) return;
    const confirmation = t('deleteAccountConfirm').replace('{uid}', String(uid));
    if (window.prompt(confirmation) !== String(uid)) return;
    setBusy(true);
    try {
      await request('DELETE', `accounts/${uid}`);
      setAccounts((rows) => rows.filter((row) => row.uid !== uid));
      setAccountDetail(undefined);
      setLastAction(`${t('deleteAccount')} · ${uid}`);
      notify(t('accountDeleted'));
      if (status()) await refreshStatus();
    } catch (e) { notify(errorMessage(e), true); }
    finally { setBusy(false); }
  }

  async function runAction(path: string, body: unknown, label: string) {
    setBusy(true);
    try {
      const result = await request<Record<string, unknown>>('POST', path, body);
      setLastAction(`${label} · ${new Date().toLocaleTimeString()}`);
      notify(`${label}. ${JSON.stringify(result)}`);
      if (christmas.on() && /^accounts\/\d+\/(items|characters|weapons|weapon-skins|costumes|give-all)$/.test(path)) celebrate();
      if (accountDetail()) {
        const uid = (accountDetail()!.account as Record<string, unknown> | undefined)?.uid;
        if (uid) await openAccount({ uid: Number(uid), email: '', isGuest: false, timeLastLogin: '' });
      }
      if (status()) await refreshStatus();
    } catch (e) { notify(errorMessage(e), true); }
    finally { setBusy(false); }
  }

  async function grantItem(event: SubmitEvent) {
    event.preventDefault();
    const uid = Number(itemUid()), id = Number(itemId()), count = Number(itemCount());
    if (!Number.isInteger(uid) || uid <= 0 || !Number.isInteger(id) || !localCatalog().items.some((entry) => entry.id === id) || !Number.isInteger(count) || count < 1 || count > 1_000_000) return notify(t('itemValidation'), true);
    await runAction(`accounts/${uid}/items`, { itemId: id, count }, t('itemDone'));
  }

  async function grantGun(event: SubmitEvent) {
    event.preventDefault();
    const uid = Number(gunUid()), id = Number(gunId()), level = Number(gunLevel()), segment = Number(gunSegment());
    if (!Number.isInteger(uid) || uid <= 0 || !localCatalog().characters.some((entry) => entry.id === id) || !Number.isInteger(level) || level < 1 || level > 60 || !Number.isInteger(segment) || segment < 0 || segment > 6) return notify(t('characterValidation'), true);
    await runAction(`accounts/${uid}/characters`, { gunId: id, level, segment }, t('characterDone'));
    for (const costumeId of chosenCostumes()) await runAction(`accounts/${uid}/costumes`, { costumeId }, t('costumeDone'));
  }

  async function grantWeapon(event: SubmitEvent) {
    event.preventDefault();
    const uid = Number(weaponUid()), id = Number(weaponId()), count = Number(weaponCount());
    if (!Number.isInteger(uid) || uid <= 0 || !localCatalog().weapons.some((entry) => entry.id === id) || !Number.isInteger(count) || count < 1 || count > 50) return notify(t('weaponValidation'), true);
    await runAction(`accounts/${uid}/weapons`, { weaponId: id, count }, t('weaponDone'));
    for (const skinId of chosenSkins()) await runAction(`accounts/${uid}/weapon-skins`, { skinId }, t('weaponSkinDone'));
  }

  /** Adds what the server tables have and the bundled catalog lacks (dolls and objects of a new update), with the Chinese name of the tables. */
  async function mergeServerCatalog() {
    try {
      type Named = { id: number; name: string; en?: string };
      const server = await request<{ characters?: Named[]; weapons?: Named[]; items?: Named[] }>('GET', 'catalog');
      const add = (local: CatalogEntry[], extra: Named[] | undefined) => {
        const known = new Set(local.map((e) => e.id));
        // no image: the bundled catalog has no icon for them yet (a made-up path showed a broken picture); the English code name only helps the search
        const missing: CatalogEntry[] = [];
        for (const { id, name, en } of extra ?? []) {
          if (!name || known.has(id)) continue;
          known.add(id);
          const base = en?.replace(/SSR$|SR$/, '');
          const aliases = en ? (base && base !== en ? [base, en] : [en]) : undefined;
          missing.push({ id, name, aliases });
        }
        return missing.length ? [...local, ...missing] : local;
      };
      const current = localCatalog();
      setLocalCatalog({ ...current, characters: add(current.characters, server.characters), weapons: add(current.weapons, server.weapons), items: add(current.items, server.items) });
    } catch { /* an older server without names: the bundled catalog stays */ }
  }

  async function maxHelix(event: SubmitEvent) {
    event.preventDefault();
    const uid = Number(helixUid());
    const raw = helixGun().trim();
    const gunId = raw === '' ? undefined : Number(raw);
    if (!Number.isInteger(uid) || uid <= 0) return notify(t('uidInvalid'), true);
    if (gunId !== undefined && (!Number.isInteger(gunId) || gunId <= 0)) return notify(t('helixGunInvalid'), true);
    if (!window.confirm(t('helixConfirm').replace('{uid}', String(uid)))) return;
    await runAction(`accounts/${uid}/helix-max`, { gunId }, t('helixDone'));
  }

  async function giveAll(event: SubmitEvent) {
    event.preventDefault();
    const uid = Number(giveUid()), kind = giveKind(), count = Number(giveCount());
    if (!Number.isInteger(uid) || uid <= 0) return notify(t('uidInvalid'), true);
    if ((kind === 'items' && (!Number.isInteger(count) || count < 1 || count > 999_999_999)) || (kind === 'weapons' && (!Number.isInteger(count) || count < 1 || count > 10))) return notify(t('itemValidation'), true);
    if (!window.confirm(t('giveAllConfirm').replace('{uid}', String(uid)))) return;
    await runAction(`accounts/${uid}/give-all`, { kind, count: kind === 'items' || kind === 'weapons' ? count : undefined, maxed: kind === 'dolls' && giveMaxed() }, t('giveAllDone'));
  }

  // The character route changes the level of a doll the account already has, up or down; its segment stays as it is.
  async function setGunLevelOf(gunId: number, level: number) {
    const uid = Number((accountDetail()?.account as Record<string, unknown> | undefined)?.uid);
    if (!Number.isInteger(uid) || uid <= 0) return;
    if (!Number.isInteger(level) || level < 1 || level > 60) return notify(t('dollLevelInvalid'), true);
    await runAction(`accounts/${uid}/characters`, { gunId, level }, t('dollLevelDone'));
  }

  async function giveCostumesOf(costumeIds: number[]): Promise<boolean> {
    const uid = Number((accountDetail()?.account as Record<string, unknown> | undefined)?.uid);
    if (!Number.isInteger(uid) || uid <= 0 || costumeIds.length === 0) return false;
    let given = 0;
    setBusy(true);
    try {
      for (const costumeId of costumeIds) { await request('POST', `accounts/${uid}/costumes`, { costumeId }); given++; }
      notify(`${t('costumeDone')} (${given})`);
      setLastAction(`${t('costumeDone')} · ${uid} · ${given}`);
      if (christmas.on()) celebrate();
    } catch (e) { notify(errorMessage(e), true); }
    finally { setBusy(false); }
    if (given) await openAccount({ uid, email: '', isGuest: false, timeLastLogin: '' });
    return given === costumeIds.length;
  }

  async function raiseBond(gunId?: number) {
    const account = accountDetail()?.account as Record<string, unknown> | undefined;
    const uid = Number(account?.uid);
    if (!Number.isInteger(uid) || uid <= 0) return;
    if (!window.confirm(t('bondConfirm'))) return;
    await runAction(`accounts/${uid}/love-max`, { gunId, level: Number(bondLevel()) }, t('bondRaise'));
  }

  async function applyCoreLevel() {
    const uid = Number(slotsUid());
    const gunId = selectedCharacterId();
    const level = Number(coreLevel());
    if (!Number.isInteger(uid) || uid <= 0) return notify(t('uidInvalid'), true);
    if (!Number.isInteger(gunId) || gunId <= 0) return notify(t('slotsSelectCharacter'), true);
    if (!Number.isInteger(level) || level < 1 || level > 60) return notify(t('coreLevelRange'), true);
    setBusy(true);
    try {
      await request('POST', `accounts/${uid}/remoulding/core-level`, { gunId, level });
      setSlotsCharacters(slotsCharacters().map((c) => (c.id === gunId ? { ...c, coreLevel: level } : c)));
      notify(t('coreLevelDone'));
    } catch (e) { notify(errorMessage(e), true); }
    finally { setBusy(false); }
  }

  async function cleanInventory(event: SubmitEvent) {
    event.preventDefault();
    const uid = Number(cleanUid());
    if (!Number.isInteger(uid) || uid <= 0) return notify(t('uidInvalid'), true);
    const confirmation = t('resetConfirm').replace('{uid}', String(uid));
    if (window.prompt(confirmation) !== String(uid)) return;
    await runAction(`accounts/${uid}/clean`, { confirmUid: uid, type: cleanType() }, t('cleanDone'));
  }

  async function loadAccountCharacters() {
    const uid = Number(slotsUid());
    if (!Number.isInteger(uid) || uid <= 0) return notify(t('uidInvalid'), true);
    setSlotsLoading(true);
    try {
      const [data, catalog] = await Promise.all([
        request<{ uid?: number; characters?: { id: number; level: number; coreLevel?: number; slots?: string[] }[] }>('GET', `accounts/${uid}/remoulding/characters`),
        request<TraitEntry[]>('GET', 'remoulding/traits-catalog').catch(() => slotsCatalog()),
      ]);
      if (Array.isArray(catalog) && catalog.length > 0) setSlotsCatalog(catalog);
      const list = Array.isArray(data?.characters) ? data.characters! : Array.isArray(data) ? (data as unknown as { id: number; level: number }[]) : [];
      setSlotsCharacters(list);
      setSelectedCharacterId(0);
      setSlotsData([]);
      notify(`${t('accountLoaded')} · ${list.length} ${t('charsWithCores')}`);
    } catch (e) { notify(errorMessage(e), true); }
    finally { setSlotsLoading(false); }
  }

  // level cap of a trait group: mapping first, server catalog as fallback
  const maxLevelOf = (group: number): number => {
    const meta = traitMap[String(group)];
    if (meta?.maxLevel) return meta.maxLevel;
    const rows = slotsCatalog().filter((c) => c.group === group);
    return rows.length ? Math.max(...rows.map((c) => c.level)) : 1;
  };

  // static level text for a trait entry: "Lv.3 · 3%" — level comes from the id (group * 100 + level)
  const levelLabel = (t?: { id: number; level: number }): string => {
    if (!t?.id) return 'Lv.0';
    const lv = Math.max(t.level || 1, 1);
    const value = traitMap[String(Math.floor(t.id / 100))]?.levels?.[lv - 1];
    return `Lv.${lv}${value ? ` · ${value}` : ''}`;
  };

  // the 4 official main-stat groups of a core type: 1T001..1T004
  // (type 1 → 11001-11004 HP Boost/Defense Boost/Pinpoint Defense/Annular Defense, etc.)
  const mainStatGroups = (type: number): number[] =>
    [1, 2, 3, 4].map((g) => 10000 + type * 1000 + g);

  // dropdown options for one trait position:
  //  - trait 1 (main stat): only the core type's 4 official main-stat traits
  //  - traits 2/3: any trait except this core's main-stat pool and the other slot's pick
  const traitOptions = (s: SlotData, j: number): [string, TraitMeta][] => {
    const entries = Object.entries(traitMap);
    let list: [string, TraitMeta][];
    if (j === 0) {
      const mains = s.type != null ? new Set(mainStatGroups(s.type)) : null;
      list = mains ? entries.filter(([id]) => mains.has(Number(id))) : entries;
    } else {
      // the core's 4 main-stat traits belong to trait 1 and are never valid as subs,
      // while mains of the OTHER categories stay selectable
      const blocked = new Set<number>(s.type != null ? mainStatGroups(s.type) : []);
      const other = s.traits[j === 1 ? 2 : 1]?.id;
      if (other) blocked.add(Math.floor(other / 100));
      list = entries.filter(([id]) => !blocked.has(Number(id)));
    }
    const current = s.traits[j]?.id ? Math.floor(s.traits[j].id / 100) : 0;
    if (current && !list.some(([id]) => Number(id) === current)) {
      const cur = entries.find(([id]) => Number(id) === current);
      if (cur) list.push(cur);
    }
    return list;
  };

  // trait id -> { name, level } from FeaturesEntryData (server traits-catalog)
  const traitInfo = (id: number) => {
    // First try to get from server catalog
    const serverTrait = slotsCatalog().find((c) => c.id === id);
    if (serverTrait) return serverTrait;
    
    // Fall back to trait mapping data (group key = id / 100)
    const mapped = mappedTrait(id);
    if (mapped) {
      return {
        id,
        name: mapped.name,
        type: 0, // Default type
        group: 0, // Default group
        level: 1, // Default level
        value: 0, // Default value
      };
    }
    
    return null;
  };

  async function loadCharacterSlots(uid: number, gunId: number) {
    try {
      const data = await request<{ uid?: number; gunId?: number; slots?: { slot: number; pluginId: string | null; editable: boolean; coreId: number | null; stcId?: number | null; type?: number | null; entries: { id: number; name?: string; level: number }[] }[] }>('GET', `accounts/${uid}/remoulding/slots/${gunId}`);
      const slots = Array.isArray(data?.slots) ? data.slots : [];
      const result: SlotData[] = slots.map(s => ({
        slot: s.slot,
        coreId: s.coreId ?? s.stcId ?? null,
        stcId: s.stcId ?? null,
        type: s.type ?? null,
        pluginId: s.pluginId ?? null,
        editable: !!s.editable,
        traits: (s.entries ?? []).map(e => {
          const trait = traitInfo(e.id);
          return { 
            id: e.id, 
            level: e.level, 
            name: e.name || trait?.name || mappedTrait(e.id)?.name || `Trait #${e.id}` 
          };
        }),
      }));
      setSlotsData(result);
      notify(`${t('slotsLoaded')} · ${result.filter(r => r.pluginId !== null).length}/6`);
    } catch (e) { notify(errorMessage(e), true); }
  }


  // Always render 6 slot cards (placeholders until chips are loaded).
  const displaySlots = createMemo<SlotData[]>(() => {
    const loaded = slotsData();
    if (loaded.length > 0) return loaded;
    return Array.from({ length: 6 }, (_, i) => ({ slot: i + 1, coreId: null, pluginId: null, editable: false, traits: [] }));
  });

  async function applyCharacterTraits() {
    const uid = Number(slotsUid());
    const gunId = selectedCharacterId();
    if (!Number.isInteger(uid) || uid <= 0) return notify(t('uidInvalid'), true);
    if (!Number.isInteger(gunId) || gunId <= 0) return notify(t('slotsSelectCharacter'), true);
    const changed = slotsData().filter(s => s.pluginId !== null && s.editable);
    if (changed.length === 0) return notify(t('slotsNothingEditable'), true);
    try {
      for (const s of changed) {
        const traits = s.traits.filter(t => t.id > 0).map(t => t.id);
        if (traits.length === 0) continue;
        // pluginId travels as a string: 1.8e18 exceeds Number.MAX_SAFE_INTEGER
        await request('POST', `accounts/${uid}/remoulding/traits`, { pluginId: s.pluginId!, traits });
      }
      await loadCharacterSlots(uid, gunId);
      notify(t('slotsApplied'));
    } catch (e) { notify(errorMessage(e), true); }
  }

  const propertyLabel = (prop: number) => DEVELOP_PROPERTY_NAMES[language()]?.[prop] ?? DEVELOP_PROPERTY_NAMES.en[prop] ?? t('wmStatFallback', { id: prop });
  const powerLabel = (id: number) => {
    const label = MOD_POWER_NAMES[language()]?.[id] ?? MOD_POWER_NAMES.en[id];
    return label ? `${label} (#${id})` : t('wmSetFallback', { id });
  };
  const wmWeaponEntry = (weaponId: number) => localCatalog().weapons.find((w) => w.id === weaponId);
  const wmDollEntry = (gunId: number) => (gunId > 0 ? localCatalog().characters.find((c) => c.id === gunId) : undefined);

  const wmWeaponDisplayLabel = (w: AccountWeaponModsItem) => {
    const we = wmWeaponEntry(w.weaponId);
    const de = wmDollEntry(w.gunId);
    const wName = we ? catalogName(we, language()) : t('wmWeaponFallback', { id: w.weaponId });
    const dName = de ? catalogName(de, language()) : w.gunId > 0 ? t('wmDollFallback', { id: w.gunId }) : '';
    const vTier = Math.min(6, Math.max(1, w.breakTimes || 1));
    const attachedCount = w.slots.filter((s) => s.mod !== null).length;
    return `${wName} (#${w.weaponInstanceId}) · Lv.${w.level} V${vTier}${dName ? ` · ${dName}` : ''} · ${attachedCount}/4`;
  };

  const filteredWmWeapons = createMemo(() => {
    const q = normalizeCatalogQuery(wmSearch());
    if (!q) return wmWeapons();
    return wmWeapons().filter((w) => {
      const we = wmWeaponEntry(w.weaponId);
      const de = wmDollEntry(w.gunId);
      const text = [
        String(w.weaponInstanceId),
        String(w.weaponId),
        String(w.gunId),
        we ? catalogSearchText(we) : '',
        de ? catalogSearchText(de) : '',
      ].join(' ');
      return normalizeCatalogQuery(text).includes(q);
    });
  });

  const selectedWmWeapon = createMemo(() => wmWeapons().find((w) => w.weaponInstanceId === wmSelectedWeaponId()));
  const selectedWmSlot = createMemo(() => selectedWmWeapon()?.slots.find((s) => s.slot === wmSelectedSlot()));
  const selectedWmMod = createMemo(() => selectedWmSlot()?.mod ?? null);

  function syncDraftForMod(mod: WeaponModDataItem | null) {
    if (!mod) {
      setWmDraftAffixes([]);
      setWmDraftPowerId(0);
      return;
    }
    setWmDraftAffixes(mod.affixes.map((a) => ({ ...a, options: a.options })));
    setWmDraftPowerId(mod.powerId || 0);
  }

  function selectWmWeapon(weapon: AccountWeaponModsItem | undefined, preferredSlot?: number) {
    if (!weapon) {
      setWmSelectedWeaponId(0);
      setWmWeaponLevel('1');
      setWmWeaponBreak('1');
      setWmSelectedSlot(1);
      syncDraftForMod(null);
      return;
    }
    setWmSelectedWeaponId(weapon.weaponInstanceId);
    setWmWeaponLevel(String(Math.min(60, Math.max(1, weapon.level || 1))));
    setWmWeaponBreak(String(Math.min(6, Math.max(1, weapon.breakTimes || 1))));
    const firstEquipped = weapon.slots.find((s) => s.mod !== null)?.slot ?? 1;
    const slotNum = preferredSlot && preferredSlot >= 1 && preferredSlot <= 4 ? preferredSlot : firstEquipped;
    setWmSelectedSlot(slotNum);
    syncDraftForMod(weapon.slots.find((s) => s.slot === slotNum)?.mod ?? null);
  }

  function selectWmSlot(slotNum: number) {
    setWmSelectedSlot(slotNum);
    const mod = selectedWmWeapon()?.slots.find((s) => s.slot === slotNum)?.mod ?? null;
    syncDraftForMod(mod);
  }

  async function loadWeaponMods(keepSelection = false) {
    const uid = Number(wmUid());
    if (!Number.isInteger(uid) || uid <= 0) return notify(t('uidInvalid'), true);
    const prevWeaponId = keepSelection ? wmSelectedWeaponId() : 0;
    const prevSlot = keepSelection ? wmSelectedSlot() : undefined;
    setWmLoading(true);
    try {
      const data = await request<{ uid?: number; weapons?: AccountWeaponModsItem[] }>('GET', `accounts/${uid}/weapon-mods`);
      const list = Array.isArray(data?.weapons) ? data.weapons : [];
      setWmWeapons(list);
      const next = (prevWeaponId ? list.find((w) => w.weaponInstanceId === prevWeaponId) : undefined)
        ?? list.find((w) => w.hasAttachments)
        ?? list[0];
      selectWmWeapon(next, prevSlot);
      if (!keepSelection) notify(t('wmLoadedNotice', { total: list.length, attached: list.filter((w) => w.hasAttachments).length }));
    } catch (e) { notify(errorMessage(e), true); }
    finally { setWmLoading(false); }
  }

  async function saveWeaponStats() {
    const uid = Number(wmUid());
    const weapon = selectedWmWeapon();
    if (!Number.isInteger(uid) || uid <= 0) return notify(t('uidInvalid'), true);
    if (!weapon) return notify(t('wmSelectWeaponErr'), true);
    const level = Number(wmWeaponLevel());
    const breakTimes = Number(wmWeaponBreak());
    if (!Number.isInteger(level) || level < 1 || level > 60) return notify(t('wmLevelRangeErr'), true);
    if (!Number.isInteger(breakTimes) || breakTimes < 1 || breakTimes > 6) return notify(t('wmBreakRangeErr'), true);
    setWmSavingWeapon(true);
    try {
      await request('POST', `accounts/${uid}/weapons/${weapon.weaponInstanceId}/stats`, { level, breakTimes });
      setLastAction(`${t('wmWeaponFallback', { id: weapon.weaponInstanceId })} · Lv.${level} V${breakTimes}`);
      notify(t('wmWeaponSaved', { level, tier: breakTimes }));
      await loadWeaponMods(true);
    } catch (e) { notify(errorMessage(e), true); }
    finally { setWmSavingWeapon(false); }
  }

  function updateDraftAffix(index: number, patch: Partial<AffixDraft>) {
    setWmDraftAffixes((rows) => rows.map((row, i) => (i === index ? { ...row, ...patch } : row)));
  }

  function setAllCalibration(permille: number) {
    setWmDraftAffixes((rows) => rows.map((row) => (row.enabled && row.property > 0 ? { ...row, calibrationPermille: permille } : row)));
  }

  async function saveSelectedMod() {
    const uid = Number(wmUid());
    const mod = selectedWmMod();
    if (!Number.isInteger(uid) || uid <= 0) return notify(t('uidInvalid'), true);
    if (!mod) return notify(t('wmSelectSlotErr'), true);
    setWmSavingMod(true);
    try {
      const affixes = wmDraftAffixes().map((a) => ({
        property: a.enabled ? a.property : 0,
        value: a.enabled && a.property > 0 ? a.value : 0,
        calibrationPermille: a.enabled && a.property > 0 ? a.calibrationPermille : 0,
      }));
      const payload: { affixes: typeof affixes; powerId?: number } = { affixes };
      if (mod.availablePowers.length > 0) payload.powerId = wmDraftPowerId();
      await request('POST', `accounts/${uid}/weapon-mods/${mod.modId}`, payload);
      setLastAction(t('wmAttachmentSaved', { id: mod.modId }));
      notify(t('wmAttachmentSaved', { id: mod.modId }));
      await loadWeaponMods(true);
    } catch (e) { notify(errorMessage(e), true); }
    finally { setWmSavingMod(false); }
  }

  async function executeCommand(event: SubmitEvent) {
    event.preventDefault();
    if (!commandText().trim()) return;
    setBusy(true);
    try {
      const result = await request('POST', 'commands', { command: commandText().trim() });
      setCommandResult(JSON.stringify(result, null, 2));
      setLastAction(`${t('execute')} · ${new Date().toLocaleTimeString()}`);
    } catch (e) { setCommandResult(errorMessage(e)); }
    finally { setBusy(false); }
  }

  onMount(() => {
    // the last server (local or the Pixel) and its own token; read here, after the page is in the window (the prerender has no storage)
    const savedAddress = localStorage.getItem('gm.address');
    if (savedAddress) setAddress(savedAddress);
    void invoke<string | null>('load_saved_gm_token', { address: address().trim() }).then((saved) => {
      if (saved) setToken(saved);
    }).catch(() => undefined);
    const savedLanguage = localStorage.getItem('griffin-gm-language');
    if (isLanguage(savedLanguage)) setLanguage(savedLanguage);
    void fetch(gmCatalogUrl).then((response) => {
      if (!response.ok) throw new Error(`Catalog file returned ${response.status}`);
      return response.json() as Promise<LocalCatalog>;
    }).then((loaded) => { setLocalCatalog(loaded); if (connected()) void mergeServerCatalog(); }).catch(() => notify(t('catalogLoadError'), true));
    void import('@tauri-apps/api/window').then(({ getCurrentWindow }) => getCurrentWindow().setTitle('Griffin GM Tools'));
  });
  onCleanup(() => { if (poller) window.clearInterval(poller); if (noticeTimer) window.clearTimeout(noticeTimer); });

  return (
    <div data-theme={theme()} lang={language()} class="app-shell flex h-screen min-h-[720px] w-screen min-w-[1080px] overflow-hidden bg-ink-950 text-ice-100">
      <aside class="sidebar relative flex overflow-y-auto w-[248px] shrink-0 flex-col border-r border-white/[0.07] bg-[#111416] px-4 py-5">
        <div class="brand flex items-center gap-3 px-2 pb-8">
          <div class="brand-mark grid size-12 place-items-center rounded-xl border border-white/10 bg-[#252a2e] p-1 shadow-[0_0_28px_#f2762b25]"><img src="/griffin-logo.png" alt="Elmo CE" class="h-full w-full object-contain" /><Show when={christmas.on()}><SantaHat/></Show></div>
          <div><div class="text-[15px] font-black tracking-[.22em]">GRIFFIN</div><div class="mt-0.5 text-[10px] font-semibold tracking-[.28em] text-aqua-300">GM CONTROL</div></div>
        </div>
        <div class="mb-2 flex items-center justify-between px-3 text-[10px] font-bold uppercase tracking-[.2em] text-ice-500"><span>{t('workspace')}</span><select aria-label={t('language')} class="language-select" value={language()} onChange={(e) => { const next = e.currentTarget.value; if (!isLanguage(next)) return; setLanguage(next); localStorage.setItem('griffin-gm-language', next); }}><For each={Object.entries(languages)}>{([id, label]) => <option value={id}>{label}</option>}</For></select></div>
        <div class="gm-theme" role="group" aria-label={t('appTheme')}>
          <button aria-pressed={theme()==='classic'} onClick={()=>chooseTheme('classic')}><PanelsTopLeft size={15}/>{t('themeClassic')}</button>
          <button aria-pressed={theme()==='tech'} onClick={()=>chooseTheme('tech')}><Monitor size={15}/>{t('themeTech')}</button>
        </div>
        <nav class="flex flex-col gap-1"><For each={routeDefs}>{(route) => { const Icon = route.icon; return <button disabled={applying()} onClick={() => setTab(route.id)} class={`nav-item group flex h-11 items-center gap-3 rounded-lg px-3 text-left text-[13px] font-semibold transition ${tab() === route.id ? 'active-nav' : 'text-ice-300 hover:bg-white/[0.045] hover:text-white'}`}><Icon size={17} strokeWidth={1.8}/><span classList={{'lo-nav-label': route.id === 'localOps'}}>{t(route.key)}</span><Show when={tab() === route.id}><ArrowRight class="ml-auto text-aqua-300" size={15}/></Show></button>; }}</For></nav>
        <div class="mt-8 mb-2 px-3 text-[10px] font-bold uppercase tracking-[.2em] text-ice-500">{t('server')}</div>
        <div class="mx-1 rounded-xl border border-white/[0.07] bg-white/[0.025] p-3"><div class="flex items-center gap-2 text-xs font-semibold"><span class={`status-dot ${connected() ? 'online' : ''}`}></span>{connected() ? (isLocalAddress(address()) ? 'Griffin local' : 'Griffin') : t('disconnected')}</div><div class="mt-2 truncate pl-4 text-[11px] text-ice-500">{address().replace('https://', '')}</div></div>
        <div class="mt-auto rounded-xl border border-white/[0.07] bg-[#191c1e] p-3.5"><div class="mb-2 flex items-center gap-2 text-xs font-bold text-ice-100"><Activity size={15} class="text-aqua-300"/>{t('liveConsole')}</div><p class="m-0 text-[11px] leading-relaxed text-ice-500">{lastAction() || t('waitingServer')}</p><div class="mt-3 flex items-center gap-1.5 text-[10px] font-bold uppercase tracking-wider text-ice-500"><span class={`status-dot ${connected() ? 'online' : ''}`}></span>{connected() ? t('secureLink') : t('waitingServer')}</div></div>
        <div class="mt-4 flex items-center justify-between px-2 text-[10px] text-ice-500"><span>{t('localBuild')}</span><span>{appVersion()}</span></div>
      </aside>

      <main class="main-canvas relative flex min-w-0 flex-1 flex-col overflow-hidden">
        <Show when={christmas.on()}><Snow/><Lights/></Show>
        <header class="topbar relative flex h-[76px] shrink-0 items-center justify-between border-b border-white/[0.07] px-8">
          <div><div class="text-[10px] font-bold uppercase tracking-[.2em] text-ice-500">Griffin Server / <span class="text-aqua-300">{t(routeDefs.find((route) => route.id === tab())!.key)}</span></div><h1 class="mt-1 text-[19px] font-bold tracking-wide">{tab() === 'server' ? t('navServer') : tab() === 'apk' ? t('navApk') : tab() === 'overview' ? t('center') : tab() === 'accounts' ? t('accountAdmin') : tab() === 'operations' ? t('gameOps') : tab() === 'localOps' ? t('navLocalOps') : t('serverCommands')}</h1></div>
          <div class="flex items-center gap-3"><Show when={christmas.on()}><span class="xmas-greeting">{t('christmasGreeting')}</span></Show><Show when={christmas.season()}><button class={`icon-button xmas-toggle ${christmas.on() ? 'active' : ''}`} title={t('christmasToggle')} aria-label={t('christmasToggle')} aria-pressed={christmas.on()} onClick={christmas.toggle}><Snowflake size={16}/></button></Show><div class="hidden items-center gap-2 rounded-lg border border-white/[0.07] bg-white/[0.025] px-3 py-2 text-[11px] text-ice-300 xl:flex"><Server size={14} class="text-aqua-300"/> {address()}</div><div class={`connection-pill flex items-center gap-2 rounded-lg border px-3 py-2 text-[11px] font-bold ${connected() ? 'border-aqua-400/20 bg-aqua-400/[0.07] text-aqua-300' : 'border-white/[0.08] bg-white/[0.025] text-ice-500'}`}><Wifi size={14}/>{connected() ? t('online') : t('offline')}</div><Show when={connected()}><button class="icon-button" title={t('disconnect')} disabled={applying()} onClick={disconnect}><LogOut size={16}/></button></Show></div>
          <Show when={christmas.on()}><SnowDrift/></Show>
        </header>

        <div class="content-scroll relative flex-1 overflow-y-auto px-8 py-7">
          <Show when={!connected()}><section class="connect-card relative mx-auto mb-7 max-w-[1040px] overflow-hidden rounded-2xl border border-aqua-300/15 bg-ink-900 p-6 shadow-[0_25px_100px_#0004]"><div class="connect-glow pointer-events-none absolute -right-10 -top-24 size-80 rounded-full bg-aqua-400/[0.09] blur-3xl"></div><div class="relative flex items-start justify-between gap-8"><div class="max-w-lg"><div class="mb-2 flex items-center gap-2 text-[10px] font-bold uppercase tracking-[.2em] text-aqua-300"><ShieldCheck size={14}/>{t('adminAccess')}</div><h2 class="m-0 text-xl font-bold">{t('connectTitle')}</h2><p class="mb-0 mt-2 text-sm leading-relaxed text-ice-500">{t('connectDescription')}</p></div><form class="grid w-[540px] grid-cols-[1fr_1.3fr_auto] items-end gap-2" onSubmit={(e) => { e.preventDefault(); void connect(); }}><label class="text-[10px] font-bold uppercase tracking-wider text-ice-500">{t('serverAddress')}<input class="input-field mt-1.5 w-full" value={address()} onInput={(e) => setAddress(e.currentTarget.value)} /></label><label class="text-[10px] font-bold uppercase tracking-wider text-ice-500">{t('token')}<input class="input-field mt-1.5 w-full" type="password" autocomplete="off" value={token()} onInput={(e) => setToken(e.currentTarget.value)} placeholder={t('tokenPlaceholder')} /></label><button class="primary-button h-[40px]" disabled={busy()}>{busy() ? <LoaderCircle class="animate-spin" size={16}/> : <ArrowRight size={16}/>} {busy() ? t('connecting') : t('connect')}</button></form></div></section></Show>

          <Show when={tab() === 'server'}><ServerPanel language={language()} onVersion={setAppVersion} notify={notify} onStarted={() => { void invoke<string | null>('manager_saved_token').then((saved) => { if (saved) { setAddress('https://127.0.0.1'); setToken(saved); void connect(); } }).catch(() => undefined); }}/></Show>
          <Show when={tab() === 'apk'}><ApkPatcherPanel language={language()} notify={notify}/></Show>
          <Show when={tab() === 'overview'}><div class="mb-6 flex items-end justify-between"><div><h2 class="section-title">{t('serverState')}</h2><p class="section-subtitle">{t('serverStateHint')}</p></div><button class="quiet-button" disabled={!connected() || busy()} onClick={() => void refreshStatus()}><RefreshCw size={14}/> {t('refresh')}</button></div><div class="mb-6 grid grid-cols-4 gap-4"><StatCard icon={Gauge} label={t('uptime')} value={status() ? `${Math.floor(status()!.uptimeSeconds / 3600)}h ${Math.floor(status()!.uptimeSeconds % 3600 / 60)}m` : '—'} hint={t('process')} tone="aqua"/><StatCard icon={Database} label={t('database')} value={status()?.database ?? '—'} hint={t('postgres')} tone="blue"/><StatCard icon={Users} label={t('playersOnline')} value={status()?.online?.toString() ?? '—'} hint={t('sessions')} tone="amber"/><StatCard icon={ShieldCheck} label={t('accounts')} value={status()?.accounts?.toLocaleString() ?? '—'} hint={t('registered')} tone="violet"/></div><div class="grid grid-cols-[1.35fr_.85fr] gap-4"><section class="surface-card min-h-[310px] p-5"><div class="mb-4 flex items-center justify-between"><div><h3 class="card-title">{t('recentActivity')}</h3><p class="card-caption">{t('sessionLog')}</p></div><span class="tiny-chip"><Activity size={12}/> LIVE</span></div><div class="flex items-start gap-3 border-t border-white/[0.06] py-4"><div class="activity-icon"><ShieldCheck size={15}/></div><div class="min-w-0"><div class="text-[13px] font-semibold">{lastAction() || t('waitingServer')}</div><div class="mt-1 text-[11px] text-ice-500">{t('auditSaved')}</div></div><span class="ml-auto whitespace-nowrap text-[10px] text-ice-500">{t('now')}</span></div><div class="empty-log mt-5"><Activity size={18}/><span>{t('newOps')}</span></div></section><section class="surface-card p-5"><div class="mb-4"><h3 class="card-title">{t('shortcuts')}</h3><p class="card-caption">{t('adminTools')}</p></div><QuickRow icon={Users} title={t('findAccount')} subtitle={t('accountState')} onClick={() => setTab('accounts')}/><QuickRow icon={Gift} title={t('manageInventory')} subtitle={t('inventoryTools')} onClick={() => setTab('operations')} amber/><QuickRow icon={Command} title={t('controlledConsole')} subtitle={t('allowedCommands')} onClick={() => setTab('commands')} violet/><div class="mt-4 rounded-lg border border-white/[0.06] bg-black/10 p-3 text-[11px] leading-relaxed text-ice-500"><CircleHelp size={14} class="mr-2 inline text-aqua-300"/>{t('compatibleData')}</div></section></div></Show>

          <Show when={tab() === 'accounts'}><div class="mb-5"><h2 class="section-title">{t('playerAccounts')}</h2><p class="section-subtitle">{t('accountSearchHint')}</p></div><div class="grid grid-cols-[.9fr_1.1fr] gap-4"><section class="surface-card overflow-hidden"><div class="border-b border-white/[0.06] p-4"><form class="flex gap-2" onSubmit={(e) => {e.preventDefault(); void searchAccounts();}}><div class="search-field"><Search size={15}/><input aria-label={t('searchUidEmail')} placeholder={t('emailPlaceholder')} value={accountQuery()} onInput={(e) => setAccountQuery(e.currentTarget.value)}/></div><button class="primary-button square" title={t('search')}><Search size={16}/></button></form><div class="mt-3 flex items-center justify-between text-[10px] text-ice-500"><span>{accounts().length} {t('results')}</span><button class="text-button" onClick={() => void searchAccounts()}><RefreshCw size={12}/> {t('queryRefresh')}</button></div></div><div class="max-h-[560px] overflow-auto"><Show when={accounts().length > 0} fallback={<div class="empty-state"><Search size={21}/><span>{t('searchAccountHint')}</span></div>}><For each={accounts()}>{(account) => <button class={`account-row ${account.selected ? 'selected' : ''}`} onClick={() => void openAccount(account)}><span class="avatar">{String(account.uid).slice(-2)}</span><span class="min-w-0 flex-1 text-left"><b>{account.email || t('guestAccount')}</b><small>UID {account.uid} · {account.isGuest ? t('guest') : t('account')}</small></span><span class="text-right"><i class={`status-dot ${account.selected ? 'online' : ''}`}></i><small class="block">{account.timeLastLogin ? new Date(account.timeLastLogin).toLocaleDateString(language()) : '—'}</small></span></button>}</For></Show></div></section><section class="surface-card min-h-[360px] overflow-hidden"><Show when={accountDetail()} fallback={<div class="empty-state h-full"><Users size={24}/><span>{t('selectAccount')}</span></div>}>{(detail) => { const a = () => detail().account as Record<string, unknown> | undefined; const inv = () => detail().inventory as Record<string, unknown> | undefined; const list = (key: string) => Array.isArray(inv()?.[key]) ? inv()?.[key] as unknown[] : []; return <><div class="flex items-center justify-between border-b border-white/[0.06] p-5"><div><div class="text-[10px] font-bold uppercase tracking-[.17em] text-aqua-300">{t('profile')}</div><h3 class="mt-1 text-lg font-bold">{String(a()?.email || t('guest'))}</h3><div class="mt-1 text-xs text-ice-500">UID {String(a()?.uid ?? '')}</div></div><div class="flex items-center gap-3"><span class={`tiny-chip ${detail().online ? '' : 'muted-chip'}`}><i class={`status-dot ${detail().online ? 'online' : ''}`}></i>{detail().online ? t('onlineStatus') : t('offlineStatus')}</span><button class="text-button" disabled={!connected() || busy() || !a()?.email} onClick={() => void resetSelectedPassword()} title={t('resetPassword')}><KeyRound size={14}/>{t('resetPassword')}</button><button class="danger-button account-delete-button" disabled={!connected() || busy() || detail().online === true} onClick={() => void deleteSelectedAccount()} title={detail().online === true ? t('deleteAccountOffline') : t('deleteAccount') }><Trash2 size={14}/>{t('deleteAccount')}</button></div></div><Show when={detail().online}><div class="border-b border-white/[0.06] px-5 py-2 text-[11px] text-ice-500">{t('deleteAccountOffline')}</div></Show>{(() => { const c = detail().commander as { fresh?: boolean; level?: number; exp?: number } | undefined; return <div class="flex items-center gap-3 border-b border-white/[0.06] px-5 py-3"><div class="min-w-0 flex-1"><div class="text-[10px] font-bold uppercase tracking-widest text-ice-500">{t('commanderLevel')}</div><div class="mt-1 text-[13px] font-semibold">{t('levelShort')} {c?.level ?? '—'} <span class="text-[11px] font-normal text-ice-500">· {c?.fresh ? t('modeFresh') : t('modeVeteran')}{c?.fresh ? ` · EXP ${c?.exp ?? 0}` : ''}</span></div><Show when={!c?.fresh}><div class="mt-1 text-[11px] text-ice-500">{t('commanderVeteranHint')}</div></Show></div><input class="input-field w-20" type="number" min="1" max="60" value={commanderLevel()} disabled={!c?.fresh} onInput={(e) => setCommanderLevel(e.currentTarget.value)}/><button class="primary-button" disabled={!connected() || busy() || !c?.fresh} onClick={() => void applyCommanderLevel()}>{t('commanderLevelApply')}</button></div>; })()}<div class="grid grid-cols-3 gap-2 border-b border-white/[0.06] p-4">{[[t('characters'), list('guns').length], [t('weapons'), list('weapons').length], [t('objects'), list('items').length], [t('costumes'), list('costumes').length], [t('modules'), list('weaponMods').length], [t('backgrounds'), list('backgrounds').length]].map(([label, value]) => <div class="metric-tile"><span>{label}</span><b>{value}</b></div>)}</div><div class="p-4"><div class="mb-2 text-[10px] font-bold uppercase tracking-widest text-ice-500">{t('characterState')}</div><div class="mb-2 flex gap-2"><select class="input-field w-20" value={bondLevel()} onChange={(e) => setBondLevel(e.currentTarget.value)}><For each={[1,2,3,4,5,6,7,8,9]}>{(n) => <option value={n} selected={n === 8}>{n}</option>}</For></select><button class="primary-button" disabled={!connected() || busy()} onClick={() => void raiseBond()}>{t('bondRaiseAll')}</button></div><AccountInventory t={t} language={language()} catalog={localCatalog()} uid={Number(a()?.uid)} guns={list('guns') as OwnedGun[]} weapons={list('weapons') as OwnedWeapon[]} items={list('items') as OwnedItem[]} costumes={list('costumes') as number[]} disabled={!connected() || busy()} raiseBond={(id) => void raiseBond(id)} remove={(id) => void removeCharacter(id)} setLevel={(id, level) => void setGunLevelOf(id, level)} giveCostumes={giveCostumesOf}/></div></>; }}</Show></section></div></Show>

          <Show when={tab() === 'operations'}>
            <div class="mb-5 flex flex-wrap items-end justify-between gap-4">
              <div><h2 class="section-title">{t('operationsTitle')}</h2><p class="section-subtitle">{t('operationsHint')}</p></div>
              <div class="inline-flex rounded-xl border border-white/[0.1] bg-[#141719] p-1">
                <button
                  type="button"
                  class={`rounded-lg px-4 py-2 text-[12px] font-bold transition ${opsMode() === 'normal' ? 'bg-gradient-to-br from-[#ff9a55] to-[#e96922] text-[#191714] shadow-[0_4px_14px_#f2762b33]' : 'text-ice-300 hover:text-white'}`}
                  onClick={() => setOpsMode('normal')}
                >
                  {t('opsModeNormal')}
                </button>
                <button
                  type="button"
                  class={`rounded-lg px-4 py-2 text-[12px] font-bold transition ${opsMode() === 'darkov' ? 'bg-gradient-to-br from-[#ff9a55] to-[#e96922] text-[#191714] shadow-[0_4px_14px_#f2762b33]' : 'text-ice-300 hover:text-white'}`}
                  onClick={() => setOpsMode('darkov')}
                >
                  {t('opsModeDarkov')}
                </button>
              </div>
            </div>
            <Show when={opsMode() === 'normal'} fallback={
              <DarkovOpsPanel
                local={isLocalAddress(address())}
                localCatalog={localCatalog()}
                language={language()}
                connected={connected()}
                busy={busy()}
                initialUid={itemUid() || String((accountDetail()?.account as Record<string, unknown> | undefined)?.uid ?? '')}
                request={request}
                notify={notify}
                setLastAction={setLastAction}
              />
            }>
            <div class="grid grid-cols-2 gap-4">
            <form class="surface-card operation-card" onSubmit={grantItem}><OperationHeading icon={Gift} title={t('grantObject')} subtitle={t('objectHint')} number="01" tone="aqua"/><Field label={t('accountUid')}><input class="input-field" inputmode="numeric" placeholder="100001" value={itemUid()} onInput={(e) => setItemUid(e.currentTarget.value)}/></Field><Field label={t('searchItem')}><CatalogPicker language={language()} nameMode="item-weapon" id="items" total={localCatalog().items.length} entries={filteredItems()} selectedId={Number(itemId())} query={itemSearch()} placeholder={t('itemSearchPlaceholder')} empty={t('noMatches')} resultsLabel={t('catalogResults')} onQuery={(value) => { setItemSearch(value); setItemId(''); }} choose={(entry) => { setItemId(String(entry.id)); setItemSearch(catalogName(entry, language())); }} /></Field><div class="selection-summary"><Show when={selectedItem()}>{(entry) => <><Show when={entry().image}><img src={entry().image} alt=""/></Show><span>{catalogName(entry(), language())} <small>#{entry().id}</small></span></>}</Show><Show when={!selectedItem()}><span>{t('chooseItem')}</span></Show></div><Field label={t('quantity')}><input class="input-field" type="number" min="1" max="1000000" value={itemCount()} onInput={(e) => setItemCount(e.currentTarget.value)}/></Field><button class="primary-button mt-2 w-full" disabled={!connected() || busy() || !selectedItem()}><Plus size={15}/>{t('grantToAccount')}</button></form>

            <form class="surface-card operation-card" onSubmit={grantGun}><OperationHeading icon={Users} title={t('grantCharacter')} subtitle={t('characterHint')} number="02" tone="violet"/><Field label={t('accountUid')}><input class="input-field" inputmode="numeric" placeholder="100001" value={gunUid()} onInput={(e) => setGunUid(e.currentTarget.value)}/></Field><Field label={t('searchCharacter')}><CatalogPicker language={language()} id="characters" entries={filteredCharacters()} selectedId={Number(gunId())} query={gunSearch()} placeholder={t('characterSearchPlaceholder')} empty={t('noMatches')} resultsLabel={t('catalogResults')} onQuery={(value) => { setGunSearch(value); setGunId(''); setChosenCostumes([]); }} choose={(entry) => { setGunId(String(entry.id)); setGunSearch(catalogName(entry, language())); setChosenCostumes([]); }} /></Field><div class="selection-summary"><Show when={selectedCharacter()}>{(entry) => <><img src={entry().image || undefined} alt=""/><span>{t('selectedCharacter')}: {catalogName(entry(), language())} <small>#{entry().id}</small></span></>}</Show><Show when={!selectedCharacter()}><span>{t('chooseCharacter')}</span></Show></div><div class="grid grid-cols-2 gap-3"><Field label={t('level')}><input class="input-field" type="number" min="1" max="60" value={gunLevel()} onInput={(e) => setGunLevel(e.currentTarget.value)}/></Field><Field label={t('segment')}><input class="input-field" type="number" min="0" max="6" value={gunSegment()} onInput={(e) => setGunSegment(e.currentTarget.value)}/></Field></div><Show when={selectedCharacter()}><SkinGallery title={t('skinsHeading')} selectedLabel={t('skinsSelected')} allLabel={t('selectAll')} noneLabel={t('clearSelection')} empty={t('noSkinsFor')} language={language()} entries={costumesOfSelected()} chosen={chosenCostumes()} toggle={(id) => toggleIn(chosenCostumes, setChosenCostumes, id)} setAll={(ids) => setChosenCostumes(ids)}/></Show><button class="primary-button mt-2 w-full" disabled={!connected() || busy() || !selectedCharacter()}><Zap size={15}/>{chosenCostumes().length ? t('applyWithSkins') : t('applyCharacter')}</button></form>

            <form class="surface-card operation-card" onSubmit={grantWeapon}><OperationHeading icon={Boxes} title={t('grantWeapon')} subtitle={t('weaponHint')} number="03" tone="amber"/><Field label={t('accountUid')}><input class="input-field" inputmode="numeric" placeholder="100001" value={weaponUid()} onInput={(e) => setWeaponUid(e.currentTarget.value)}/></Field><Field label={t('searchWeapon')}><CatalogPicker language={language()} nameMode="item-weapon" id="weapons" entries={filteredWeapons()} selectedId={Number(weaponId())} query={weaponSearch()} placeholder={t('weaponSearchPlaceholder')} empty={t('noMatches')} resultsLabel={t('catalogResults')} onQuery={(value) => { setWeaponSearch(value); setWeaponId(''); setChosenSkins([]); }} choose={(entry) => { setWeaponId(String(entry.id)); setWeaponSearch(catalogName(entry, language())); setChosenSkins([]); }} /></Field><div class="selection-summary"><Show when={selectedWeapon()}>{(entry) => <><img src={entry().image || undefined} alt=""/><span>{t('selectedCharacter')}: {catalogName(entry(), language())} <small>#{entry().id}</small></span></>}</Show><Show when={!selectedWeapon()}><span>{t('chooseWeapon')}</span></Show></div><Field label={t('copies')}><input class="input-field" type="number" min="1" max="50" value={weaponCount()} onInput={(e) => setWeaponCount(e.currentTarget.value)}/></Field><Show when={selectedWeapon()}><SkinGallery title={t('skinsHeading')} selectedLabel={t('skinsSelected')} allLabel={t('selectAll')} noneLabel={t('clearSelection')} empty={t('noSkinsFor')} language={language()} entries={skinsOfSelected()} chosen={chosenSkins()} toggle={(id) => toggleIn(chosenSkins, setChosenSkins, id)} setAll={(ids) => setChosenSkins(ids)}/></Show><button class="primary-button mt-2 w-full" disabled={!connected() || busy() || !selectedWeapon()}><Plus size={15}/>{chosenSkins().length ? t('addWithSkins') : t('addWeapon')}</button></form>

            <form class="surface-card operation-card" onSubmit={giveAll}><OperationHeading icon={Sparkles} title={t('giveAllTitle')} subtitle={t('giveAllHint')} number="★" tone="violet"/>
              <Field label={t('accountUid')}><input class="input-field" inputmode="numeric" placeholder="100001" value={giveUid()} onInput={(e) => setGiveUid(e.currentTarget.value)}/></Field>
              <Field label={t('giveAllKind')}><select class="input-field" value={giveKind()} onChange={(e) => { const k = e.currentTarget.value as 'dolls' | 'items' | 'weapons' | 'weaponSkins'; setGiveKind(k); setGiveCount(k === 'weapons' ? '1' : '9999'); }}>
                <option value="dolls">{t('giveAllDolls')}</option><option value="items">{t('giveAllItems')}</option><option value="weapons">{t('giveAllWeapons')}</option><option value="weaponSkins">{t('giveAllWeaponSkins')}</option>
              </select></Field>
              <Show when={giveKind() === 'items' || giveKind() === 'weapons'}><Field label={t('giveAllCount')}><input class="input-field" inputmode="numeric" value={giveCount()} onInput={(e) => setGiveCount(e.currentTarget.value)}/><p class="mt-1 text-xs text-ice-300/70">{giveKind() === 'items' ? t('giveAllCountItemsHint') : t('giveAllCountWeaponsHint')}</p></Field></Show>
              <Show when={giveKind() === 'dolls'}><label class="mt-2 flex items-center gap-2 text-sm"><input type="checkbox" checked={giveMaxed()} onChange={(e) => setGiveMaxed(e.currentTarget.checked)}/>{t('giveAllMaxed')}</label></Show>
              <button type="submit" class="primary-button mt-3 w-full" disabled={!connected() || busy()}><Sparkles size={14}/> {t('giveAllButton')}</button>
            </form>

            <form class="surface-card operation-card" onSubmit={maxHelix}><OperationHeading icon={Zap} title={t('helixTitle')} subtitle={t('helixHint')} number="★" tone="aqua"/>
              <Field label={t('accountUid')}><input class="input-field" inputmode="numeric" placeholder="100001" value={helixUid()} onInput={(e) => setHelixUid(e.currentTarget.value)}/></Field>
              <Field label={t('helixGun')}><input class="input-field" inputmode="numeric" placeholder={t('helixGunPlaceholder')} value={helixGun()} onInput={(e) => setHelixGun(e.currentTarget.value)}/></Field>
              <button type="submit" class="primary-button mt-3 w-full" disabled={!connected() || busy()}><Zap size={14}/> {t('helixButton')}</button>
            </form>

            <form class="surface-card operation-card danger-card" onSubmit={cleanInventory}><OperationHeading icon={Trash2} title={t('resetAmounts')} subtitle={t('resetHint')} number="04" tone="rose"/><Field label={t('accountUid')}><input class="input-field" inputmode="numeric" placeholder="100001" value={cleanUid()} onInput={(e) => setCleanUid(e.currentTarget.value)}/></Field><Field label={t('group')}><select class="input-field" value={cleanType()} onChange={(e) => setCleanType(e.currentTarget.value)}><option value="items">{t('allItems')}</option><option value="resources">{t('resources')}</option></select></Field><button class="danger-button mt-4 w-full" disabled={!connected() || busy()}><Trash2 size={15}/>{t('resetButton')}</button></form>

            <form class="surface-card operation-card" onSubmit={(e) => { e.preventDefault(); void loadAccountCharacters(); }}>
              <OperationHeading icon={Wrench} title={t('slotsTitle')} subtitle={t('slotsHint')} number="05" tone="aqua"/>
              <Field label={t('accountUid')}><input class="input-field" inputmode="numeric" placeholder="100001" value={slotsUid()} onInput={(e) => setSlotsUid(e.currentTarget.value)}/></Field>
              <button type="submit" class="primary-button mt-2 w-full" disabled={!connected() || busy() || slotsLoading()}>{slotsLoading() ? <LoaderCircle size={14}/> : <RefreshCw size={14}/>} {t('slotsLoadAccount')}</button>
              <Field label={t('slotsChooseCharacter')}>
                <select class="input-field" value={selectedCharacterId()} onChange={(e) => { const id = Number(e.currentTarget.value || '0'); setSelectedCharacterId(id); setCoreLevel(String(slotsCharacters().find((c) => c.id === id)?.coreLevel ?? 1)); setSlotsData([]); }} disabled={slotsCharacters().length === 0}>
                  <option value="0">{slotsCharacters().length > 0 ? t('slotsSelectCharacter') : t('slotsNoCharacters')}</option>
                  <For each={slotsCharacters()}>{(c) => { const ch = localCatalog().characters.find((x) => x.id === c.id); return <option value={c.id}>{ch ? catalogName(ch, language()) : t('character')} #{c.id} (Lv.{c.level})</option>; }}</For>
                </select>
              </Field>
              <button type="button" class="primary-button mt-2 w-full" disabled={!connected() || busy() || slotsLoading() || selectedCharacterId() === 0} onClick={() => void loadCharacterSlots(Number(slotsUid()), selectedCharacterId())}><RefreshCw size={14}/> {t('slotsLoadChips')}</button>
              <div class="mt-2 flex items-end gap-2"><Field label={t('coreLevel')}><input class="input-field w-24" type="number" min="1" max="60" value={coreLevel()} onInput={(e) => setCoreLevel(e.currentTarget.value)}/></Field><button type="button" class="primary-button" disabled={!connected() || busy() || selectedCharacterId() === 0} onClick={() => void applyCoreLevel()}>{t('coreLevelApply')}</button></div>
              <div class="mt-4">
                <div class="mb-3 flex items-center justify-between">
                  <h3 class="card-title">{selectedCharacterId() > 0 ? t('slotsForCharacter', { id: selectedCharacterId() }) : t('slotsSection')}</h3>
                  <span class="tiny-chip">{slotsLoading() ? t('slotsLoading') : slotsData().length > 0 ? t('slotsReady') : t('slotsIdle')}</span>
                </div>
                <div class="grid grid-cols-2 gap-3">
                  <For each={displaySlots()}>{(s) => (
                    <div class="slot-card">
                      <div class="slot-header"><span class="slot-num">{t('slotsSlot', { n: s.slot })}</span><span class="slot-core">{s.coreId !== null ? `Core ${s.coreId}${s.type ? ` · ${CATEGORY_NAMES[s.type] ?? ''}` : ''}` : t('slotsEmpty')}</span></div>
                      <div class="slot-plugin">{s.pluginId !== null ? `Core ${s.coreId ?? s.stcId ?? s.pluginId}` : t('slotsEmpty')}{s.pluginId !== null && !s.editable ? ` · ${t('slotsNotEditable')}` : ''}</div>
                      <div class="slot-traits">
                        <For each={[0, 1, 2]}>{(j) => (
                          <Show when={s.pluginId !== null}>
                            <div class="trait-input">
                              <div class="trait-display">
                                <div class="trait-row">
                                  <span class="trait-head">
                                    <label>{t('slotsTrait', { n: j + 1 })}</label>
                                    <span class="trait-id">{s.traits[j]?.id || '---'}</span>
                                  </span>
                                  <div class="trait-dropdown">
                                    <select 
                                      class="trait-select" 
                                      value={s.traits[j]?.id ? String(Math.floor(s.traits[j].id / 100)) : ''} 
                                      disabled={!s.editable}
                                      onChange={(e) => {
                                        if (!s.editable) return;
                                        const group = Number(e.currentTarget.value || '0');
                                        const sd = slotsData().map((slot) => slot.slot === s.slot ? { ...slot, traits: [...slot.traits] } : slot);
                                        const target = sd.find((slot) => slot.slot === s.slot);
                                        if (!target) return;
                                        while (target.traits.length <= j) target.traits.push({ id: 0, level: 0, name: '' });
                                        if (!group) { target.traits[j] = { id: 0, level: 0, name: '' }; setSlotsData(sd); return; }
                                        const meta = mappedTrait(group);
                                        // keep the current level when switching traits, capped at the new trait's max
                                        const level = Math.min(Math.max(target.traits[j].level || 1, 1), maxLevelOf(group));
                                        target.traits[j] = { id: group * 100 + level, level, name: meta?.name || '' };
                                        // traits 2/3 are mutually exclusive: clear the sibling slot if it holds this trait
                                        // (trait 1 is the main stat and is never touched)
                                        const sibling = j === 1 ? 2 : j === 2 ? 1 : -1;
                                        if (sibling >= 0) {
                                          const st = target.traits[sibling];
                                          if (st?.id && Math.floor(st.id / 100) === group) target.traits[sibling] = { id: 0, level: 0, name: '' };
                                        }
                                        setSlotsData(sd);
                                      }}
                                    >
                                      <option value="">{t('chooseTrait')}</option>
                                      <For each={traitOptions(s, j)}>{([id, trait]) => (
                                        <option value={id}>{trait.name}</option>
                                      )}</For>
                                    </select>
                                  </div>
                                </div>
                                <div class="trait-row">
                                  <span class="trait-level">{levelLabel(s.traits[j])}</span>
                                  <Show when={s.traits[j]?.id}>
                                    <select class="trait-select w-20" title={t('traitLevel')} disabled={!s.editable}
                                      onChange={(e) => {
                                        const id = Number(e.currentTarget.value);
                                        setSlotsData(slotsData().map((slot) => slot.slot !== s.slot ? slot : { ...slot, traits: slot.traits.map((tr, k) => k === j ? { ...tr, id, level: id % 100 } : tr) }));
                                      }}>
                                      <For each={slotsCatalog().filter((c) => Math.floor(c.id / 100) === Math.floor(s.traits[j].id / 100)).sort((a, b) => a.id - b.id)}>{(c) => (
                                        <option value={c.id} selected={c.id === s.traits[j].id}>{`Lv.${c.id % 100}`}</option>
                                      )}</For>
                                    </select>
                                  </Show>
                                  <span class="trait-name">
                                    {s.traits[j]?.name || (s.traits[j]?.id ? mappedTrait(s.traits[j].id)?.name || `#${s.traits[j].id}` : '')}
                                  </span>
                                </div>
                              </div>
                            </div>
                          </Show>
                        )}</For>
                      </div>
                    </div>
                  )}</For>
                </div>
                <button type="button" class="primary-button mt-3 w-full" disabled={!connected() || busy() || slotsLoading()} onClick={() => void applyCharacterTraits()}><Zap size={14}/> {t('slotsApply')}</button>
              </div>
            </form>

            <form class="surface-card operation-card" onSubmit={(e) => { e.preventDefault(); void loadWeaponMods(false); }}>
              <OperationHeading icon={Wrench} title={t('wmTitle')} subtitle={t('wmSubtitle')} number="06" tone="amber"/>
              <div class="flex items-end gap-2">
                <div class="min-w-0 flex-1">
                  <Field label={t('accountUid')}><input class="input-field" inputmode="numeric" placeholder="100001" value={wmUid()} onInput={(e) => setWmUid(e.currentTarget.value)}/></Field>
                </div>
                <button type="submit" class="primary-button mb-3 shrink-0" disabled={!connected() || busy() || wmLoading()}>{wmLoading() ? <LoaderCircle class="animate-spin" size={14}/> : <RefreshCw size={14}/>} {t('wmLoadBtn')}</button>
              </div>

              <Field label={t('wmSearchLabel')}>
                <div class="search-field">
                  <Search size={14}/>
                  <input placeholder={t('wmSearchPlaceholder')} value={wmSearch()} onInput={(e) => setWmSearch(e.currentTarget.value)} disabled={wmWeapons().length === 0}/>
                </div>
              </Field>

              <Field label={t('wmAccountWeapons', { shown: filteredWmWeapons().length, total: wmWeapons().length })}>
                <select
                  class="input-field w-full"
                  value={wmSelectedWeaponId()}
                  disabled={filteredWmWeapons().length === 0}
                  onChange={(e) => {
                    const id = Number(e.currentTarget.value || '0');
                    selectWmWeapon(wmWeapons().find((w) => w.weaponInstanceId === id));
                  }}
                >
                  <option value="0">{wmWeapons().length > 0 ? t('wmSelectWeapon') : t('wmLoadAccountFirst')}</option>
                  <For each={filteredWmWeapons()}>{(w) => (
                    <option value={w.weaponInstanceId} selected={w.weaponInstanceId === wmSelectedWeaponId()}>{wmWeaponDisplayLabel(w)}</option>
                  )}</For>
                </select>
              </Field>

              <Show when={selectedWmWeapon()}>{(weapon) => (
                <>
                  <div class="mt-2 rounded-lg border border-white/[0.08] bg-[#141719] p-3">
                    <div class="mb-2 flex items-center justify-between">
                      <span class="text-[11px] font-bold uppercase tracking-wider text-amber-300">{t('wmWeaponStats')}</span>
                      <span class="text-[10px] text-ice-500">{t('wmInstanceMeta', { inst: weapon().weaponInstanceId, id: weapon().weaponId })}</span>
                    </div>
                    <div class="grid grid-cols-[1fr_1fr_auto] items-end gap-2">
                      <label class="field-label !mb-0">
                        {t('wmWeaponLevel')}
                        <input class="input-field" type="number" min="1" max="60" value={wmWeaponLevel()} onInput={(e) => setWmWeaponLevel(e.currentTarget.value)}/>
                      </label>
                      <label class="field-label !mb-0">
                        {t('wmRefinement')}
                        <select class="input-field" value={wmWeaponBreak()} onChange={(e) => setWmWeaponBreak(e.currentTarget.value)}>
                          <option value="1" selected={wmWeaponBreak() === '1'}>V1 (1)</option>
                          <option value="2" selected={wmWeaponBreak() === '2'}>V2 (2)</option>
                          <option value="3" selected={wmWeaponBreak() === '3'}>V3 (3)</option>
                          <option value="4" selected={wmWeaponBreak() === '4'}>V4 (4)</option>
                          <option value="5" selected={wmWeaponBreak() === '5'}>V5 (5)</option>
                          <option value="6" selected={wmWeaponBreak() === '6'}>V6 (6)</option>
                        </select>
                      </label>
                      <button type="button" class="primary-button h-[39px]" disabled={!connected() || busy() || wmSavingWeapon()} onClick={() => void saveWeaponStats()}>
                        {wmSavingWeapon() ? <LoaderCircle class="animate-spin" size={14}/> : <Check size={14}/>} {t('wmSaveWeapon')}
                      </button>
                    </div>
                  </div>

                  <div class="mt-3">
                    <div class="mb-2 flex items-center justify-between">
                      <span class="text-[10px] font-bold uppercase tracking-wider text-ice-500">{t('wmAttachmentSlots')}</span>
                      <Show when={selectedWmMod()}>{(mod) => (
                        <span class="text-[10px] text-ice-500">Mod #{mod().modId} · Stc #{mod().weaponModId}{mod().rank ? ` · ★${mod().rank}` : ''}</span>
                      )}</Show>
                    </div>
                    <div class="grid grid-cols-4 gap-2">
                      <For each={weapon().slots}>{(slotItem) => {
                        const isActive = () => wmSelectedSlot() === slotItem.slot;
                        return (
                          <button
                            type="button"
                            class={`flex flex-col items-center justify-center rounded-lg border px-2 py-2 text-center transition ${isActive() ? 'border-aqua-400 bg-aqua-400/15 text-white' : slotItem.mod ? 'border-white/10 bg-[#141719] text-ice-300 hover:border-aqua-300/40' : 'border-white/[0.06] bg-[#121517] text-ice-500'}`}
                            onClick={() => selectWmSlot(slotItem.slot)}
                          >
                            <span class="text-[11px] font-bold">{t('wmSlotLabel', { n: slotItem.slot })}</span>
                            <span class="mt-0.5 text-[9px] opacity-80">{slotItem.mod ? `#${slotItem.mod.weaponModId}` : t('wmEmpty')}</span>
                          </button>
                        );
                      }}</For>
                    </div>
                  </div>

                  <Show when={selectedWmMod()} fallback={<div class="empty-log mt-3 min-h-[90px]"><span>{t('wmNoAttachment', { n: wmSelectedSlot() })}</span></div>}>{(mod) => (
                    <div class="mt-3 rounded-lg border border-white/[0.08] bg-[#141719] p-3">
                      <div class="mb-2.5 flex items-center justify-between gap-2">
                        <span class="text-[11px] font-bold uppercase tracking-wider text-aqua-300">{t('wmAffixesTitle')}</span>
                        <div class="flex items-center gap-1.5">
                          <button type="button" class="quiet-button !min-h-[26px] !px-2 !text-[10px]" onClick={() => setAllCalibration(0)}>0%</button>
                          <button type="button" class="quiet-button !min-h-[26px] !px-2 !text-[10px]" onClick={() => setAllCalibration(1000)}>100%</button>
                          <button type="button" class="quiet-button !min-h-[26px] !px-2 !text-[10px]" onClick={() => setAllCalibration(2000)}>{t('wmAll200')}</button>
                        </div>
                      </div>

                      <div class="flex flex-col gap-2.5">
                        <For each={wmDraftAffixes()}>{(affix, idx) => {
                          const currentOption = () => affix.options.find((o) => o.property === affix.property);
                          const tiers = () => currentOption()?.tiers ?? [];
                          const kind = () => currentOption()?.kind ?? affix.kind;
                          const effectiveVal = () => (affix.value > 0 ? effectiveAffixValue(affix.value, affix.calibrationPermille) : 0);
                          return (
                            <Show when={affix.enabled}>
                              <div class="rounded-lg border border-white/[0.06] bg-[#191d20] p-2.5">
                                <div class="mb-2 grid grid-cols-[1.35fr_.85fr] gap-2">
                                  <select
                                    class="input-field !min-h-[32px] !text-[11px]"
                                    value={affix.property}
                                    onChange={(e) => {
                                      const nextProp = Number(e.currentTarget.value || '0');
                                      if (!nextProp) {
                                        updateDraftAffix(idx(), { property: 0, value: 0, calibrationPermille: 0 });
                                        return;
                                      }
                                      const opt = affix.options.find((o) => o.property === nextProp);
                                      const nextVal = opt?.tiers?.[opt.tiers.length - 1] ?? 0;
                                      updateDraftAffix(idx(), { property: nextProp, value: nextVal, kind: opt?.kind ?? 1 });
                                    }}
                                  >
                                    <option value="0" selected={affix.property === 0}>{t('wmEmptyOption')}</option>
                                    <For each={affix.options}>{(opt) => (
                                      <option value={opt.property} selected={opt.property === affix.property}>{propertyLabel(opt.property)}</option>
                                    )}</For>
                                  </select>

                                  <select
                                    class="input-field !min-h-[32px] !text-[11px]"
                                    value={affix.value}
                                    disabled={affix.property === 0 || tiers().length === 0}
                                    onChange={(e) => updateDraftAffix(idx(), { value: Number(e.currentTarget.value || '0') })}
                                  >
                                    <Show when={affix.property === 0}><option value="0">—</option></Show>
                                    <For each={tiers()}>{(tierVal) => (
                                      <option value={tierVal} selected={tierVal === affix.value}>{formatAffixValue(tierVal, affix.property, kind())}</option>
                                    )}</For>
                                  </select>
                                </div>

                                <Show when={affix.property > 0 && affix.value > 0}>
                                  <div class="flex items-center gap-2 text-[11px]">
                                    <span class="w-12 shrink-0 font-mono text-[10px] text-ice-300">+{Math.round(affix.calibrationPermille / 10)}%</span>
                                    <input
                                      type="range"
                                      class="h-1.5 flex-1 cursor-pointer accent-[#ff9a55]"
                                      min="0"
                                      max="2000"
                                      step="50"
                                      value={Math.min(2000, affix.calibrationPermille)}
                                      onInput={(e) => updateDraftAffix(idx(), { calibrationPermille: Number(e.currentTarget.value || '0') })}
                                    />
                                    <span class="min-w-[84px] text-right font-mono text-[11px] font-bold text-aqua-300">
                                      → {formatAffixValue(effectiveVal(), affix.property, kind())}
                                    </span>
                                  </div>
                                </Show>
                              </div>
                            </Show>
                          );
                        }}</For>
                      </div>

                      <Show when={mod().availablePowers.length > 0}>
                        <div class="mt-3">
                          <Field label={t('wmSetEffect')}>
                            <select
                              class="input-field w-full"
                              value={wmDraftPowerId()}
                              onChange={(e) => setWmDraftPowerId(Number(e.currentTarget.value || '0'))}
                            >
                              <For each={mod().availablePowers}>{(pid) => (
                                <option value={pid} selected={pid === wmDraftPowerId()}>{powerLabel(pid)}</option>
                              )}</For>
                            </select>
                          </Field>
                        </div>
                      </Show>

                      <button type="button" class="primary-button mt-2 w-full" disabled={!connected() || busy() || wmSavingMod()} onClick={() => void saveSelectedMod()}>
                        {wmSavingMod() ? <LoaderCircle class="animate-spin" size={14}/> : <Zap size={14}/>} {t('wmSaveAttachment')}
                      </button>
                    </div>
                  )}</Show>
                </>
              )}</Show>
            </form>

            <ControlRoomOpsCard
              language={language()}
              connected={connected()}
              busy={busy()}
              initialUid={itemUid() || String((accountDetail()?.account as Record<string, unknown> | undefined)?.uid ?? '')}
              request={request}
              notify={notify}
              setLastAction={setLastAction}
            />
          </div></Show><Show when={notice()}>{(n) => <div class={`result-banner mt-4 ${n().error ? 'error-banner' : ''}`}><Check size={15}/><span>{n().text}</span></div>}</Show></Show>

          <Show when={tab() === 'localOps'}>
            <Suspense fallback={<LoaderCircle class="animate-spin" size={20} aria-label={t('navLocalOps')} />}>
              <LocalOperations onApplying={setApplying}
                language={language()} t={t} catalog={localCatalog()}
                connected={connected()} local={isLocalAddress(address())} busy={busy()}
                initialUid={String((accountDetail()?.account as Account | undefined)?.uid ?? '')}
                request={request} notify={notify} setLastAction={setLastAction}
              />
            </Suspense>
          </Show>
          <Show when={tab() === 'events'}><div class="mb-5 flex items-end justify-between"><div><h2 class="section-title">{t('eventsTitle')}</h2><p class="section-subtitle">{t('eventsHint')}</p></div><button class="quiet-button" disabled={!connected() || busy()} onClick={() => void loadEvents()}><RefreshCw size={14}/> {t('eventsLoad')}</button></div><div class="mb-4 flex items-start gap-3 rounded-lg border border-amber-400/40 bg-amber-500/10 p-3 text-[12px] leading-relaxed text-amber-200"><CircleHelp size={16} class="mt-0.5 shrink-0"/><span><b>EXPERIMENTAL</b> · {t('eventsExperimental')}</span></div><section class="surface-card p-5"><div class="mb-4 flex items-center gap-3"><label class="search-field"><Search size={14}/><input placeholder={t('eventsSearch')} value={eventQuery()} onInput={(e) => setEventQuery(e.currentTarget.value)}/></label><label class="flex items-center gap-2 text-[12px] text-ice-300"><input type="checkbox" checked={eventOnlyOpen()} onChange={(e) => setEventOnlyOpen(e.currentTarget.checked)}/>{t('eventsOnlyOpen')}</label><label class="flex items-center gap-2 text-[12px] text-ice-300">{t('eventsDays')}<input class="input-field w-20" value={eventDays()} onInput={(e) => setEventDays(e.currentTarget.value)}/></label></div><Show when={shownEvents().length > 0} fallback={<div class="empty-log"><CalendarDays size={18}/><span>{events().length ? t('eventsNone') : t('eventsLoad')}</span></div>}><div class="max-h-[560px] overflow-y-auto"><For each={shownEvents()}>{(event) => <div class="flex items-center gap-3 border-t border-white/[0.06] py-3"><img class="size-14 shrink-0 rounded-md bg-white/[0.04] object-contain" src={`/catalog/events/${event.id}.webp`} alt="" loading="lazy" onError={(e) => { e.currentTarget.style.visibility = 'hidden'; }}/><div class="min-w-0 flex-1"><div class="text-[13px] font-semibold">{eventTitle(event)} <span class="text-ice-500">#{event.id}</span></div><Show when={eventTitle(event) !== event.name && event.name}><div class="text-[11px] text-ice-500">{event.name}</div></Show><div class="mt-1 text-[11px] text-ice-500">{t('eventsType')} {event.type} · {t('eventsOfficial')}: {day(event.officialOpen)} → {day(event.officialClose)}<Show when={event.open !== null}> · <span class="text-aqua-300">{t('eventsUntil')} {day(event.close ?? 0)}</span></Show></div></div><button class={event.open !== null ? 'quiet-button' : 'primary-button'} disabled={busy()} onClick={() => void toggleEvent(event)}>{event.open !== null ? t('eventsClose') : t('eventsOpen')}</button></div>}</For></div></Show></section></Show>
          <Show when={tab() === 'commands'}><div class="mb-5"><h2 class="section-title">{t('permittedCommands')}</h2><p class="section-subtitle">{t('commandHint')}</p></div><div class="grid grid-cols-[.8fr_1.2fr] gap-4"><section class="surface-card overflow-hidden"><div class="border-b border-white/[0.06] p-4"><h3 class="card-title">{t('commandRegistry')}</h3><p class="card-caption">{t('noShell')}</p></div><div class="max-h-[500px] overflow-auto"><Show when={commands().length} fallback={<div class="empty-state">{connected() ? t('noCommands') : t('connectLoad')}</div>}><For each={commands()}>{(cmd) => <button class="command-row" onClick={() => setCommandText(cmd.usage || cmd.name)}><span class="command-mark"><Command size={15}/></span><span class="min-w-0 flex-1 text-left"><b>{cmd.name}</b><small>{cmd.description}</small></span><ArrowRight size={14} class="text-ice-500"/></button>}</For></Show></div></section><section class="surface-card p-5"><div class="mb-4 flex items-center justify-between"><div><h3 class="card-title">{t('console')}</h3><p class="card-caption">{t('argsValidated')}</p></div><span class="tiny-chip"><TerminalSquare size={12}/> GM CONSOLE</span></div><form onSubmit={executeCommand}><div class="command-input-wrap"><span class="text-aqua-300">griffin</span><span class="text-ice-500">›</span><input value={commandText()} onInput={(e) => setCommandText(e.currentTarget.value)} placeholder={t('commandPlaceholder')}/></div><button class="primary-button mt-3" disabled={!connected() || busy()}><Command size={15}/>{t('execute')}</button></form><div class="mt-5"><div class="mb-2 text-[10px] font-bold uppercase tracking-widest text-ice-500">{t('output')}</div><pre class="command-output">{commandResult() || t('outputPlaceholder')}</pre></div></section></div></Show>
        </div>
        <footer class="flex h-9 shrink-0 items-center justify-between border-t border-white/[0.06] px-8 text-[10px] text-ice-500"><span class="flex items-center gap-2"><span class={`status-dot ${connected() ? 'online' : ''}`}></span>{connected() ? t('activeChannel') : t('inactiveChannel')} <span class="text-white/15">/</span> {t('loopback')}</span><span class="flex items-center gap-1.5"><ShieldCheck size={12}/>{t('protectedBy')}</span></footer>
      </main>
      <Show when={notice()}>{(n) => <div class={`toast ${n().error ? 'toast-error' : ''}`}><span class="toast-icon">{n().error ? <X size={15}/> : <Check size={15}/>}</span><span class="min-w-0">{n().text}</span><button class="ml-auto text-ice-500 hover:text-white" onClick={() => setNotice(undefined)}><X size={14}/></button></div>}</Show>
    </div>
  );
}

function StatCard(props: { icon: typeof Gauge; label: string; value: string; hint: string; tone: string }) { const Icon = props.icon; return <div class="stat-card"><div class="flex items-start justify-between"><span class={`stat-icon ${props.tone}`}><Icon size={17}/></span><span class="stat-signal"><i></i><i></i><i></i><i></i></span></div><div class="mt-4 text-[10px] font-bold uppercase tracking-[.16em] text-ice-500">{props.label}</div><div class="mt-1 text-[26px] font-bold tracking-tight text-ice-100">{props.value}</div><div class="mt-1 text-[11px] text-ice-500">{props.hint}</div></div>; }
function Field(props: { label: string; children: JSX.Element }) { return <label class="field-label">{props.label}{props.children}</label>; }
function OperationHeading(props: { icon: typeof Gift; title: string; subtitle: string; number: string; tone: string }) { const Icon = props.icon; return <div class="operation-heading"><span class={`operation-icon ${props.tone}`}><Icon size={18}/></span><div><h3>{props.title}</h3><p>{props.subtitle}</p></div><span class="operation-number">{props.number}</span></div>; }
function QuickRow(props: { icon: typeof Users; title: string; subtitle: string; onClick: () => void; amber?: boolean; violet?: boolean }) { const Icon = props.icon; return <button class="quick-row" onClick={props.onClick}><span class={`quick-icon ${props.amber ? 'amber' : props.violet ? 'violet' : ''}`}><Icon size={17}/></span><span><b>{props.title}</b><small>{props.subtitle}</small></span><ArrowRight size={15} class="ml-auto text-ice-500"/></button>; }
type OwnedGun = { gunId: number; level: number; loveLevel: number; costumeId: number };
type OwnedWeapon = { id: number; weaponId: number; level: number; gunId: number };
type OwnedItem = { itemId: number; type: number; count: number };
const INVENTORY_LIMIT = 300;

function CatalogImage(props: { entry?: CatalogEntry; icon: typeof Gauge; class?: string }) {
  const [failed, setFailed] = createSignal(false);
  const Icon = props.icon;
  return <span class={`inv-image ${props.class ?? ''}`}><Show when={props.entry?.image && !failed()} fallback={<Icon size={16}/>}><img src={props.entry!.image} alt="" loading="lazy" onLoad={(e) => e.currentTarget.classList.toggle('bust', props.class === 'doll' && e.currentTarget.naturalWidth > e.currentTarget.naturalHeight)} onError={() => setFailed(true)}/></Show></span>;
}

function AccountInventory(props: {
  t: (key: TranslationKey) => string; language: Language; catalog: LocalCatalog; uid: number; disabled: boolean;
  guns: OwnedGun[]; weapons: OwnedWeapon[]; items: OwnedItem[]; costumes: number[];
  raiseBond: (gunId: number) => void; remove: (gunId: number) => void;
  setLevel: (gunId: number, level: number) => void; giveCostumes: (costumeIds: number[]) => Promise<boolean>;
}) {
  const t = (key: TranslationKey) => props.t(key);
  const [view, setView] = createSignal<'guns' | 'weapons' | 'items'>('guns');
  const [query, setQuery] = createSignal('');
  const [editing, setEditing] = createSignal<number>();
  const [level, setLevel] = createSignal('1');
  const [chosen, setChosen] = createSignal<number[]>([]);
  const index = (entries: CatalogEntry[]) => new Map(entries.map((entry) => [entry.id, entry]));
  const dolls = createMemo(() => index(props.catalog.characters));
  const arms = createMemo(() => index(props.catalog.weapons));
  const goods = createMemo(() => index(props.catalog.items));
  const account = createMemo(() => props.uid);
  createEffect(on(account, () => { setEditing(undefined); setChosen([]); setQuery(''); }, { defer: true }));

  const dollName = (id: number) => { const entry = dolls().get(id); return entry ? catalogName(entry, props.language) : `${t('character')} ${id}`; };
  const goodName = (entry: CatalogEntry | undefined, id: number) => entry ? catalogName(entry, props.language) : `${t('item')} ${id}`;
  const matches = (entry: CatalogEntry | undefined, id: number) => {
    const text = query().trim().toLowerCase();
    return !text || (entry ? catalogSearchText(entry) : String(id)).toLowerCase().includes(text);
  };
  const guns = createMemo(() => props.guns.filter((gun) => matches(dolls().get(gun.gunId), gun.gunId)));
  const weapons = createMemo(() => props.weapons.filter((weapon) => weapon.weaponId && matches(arms().get(weapon.weaponId), weapon.weaponId)));
  const items = createMemo(() => props.items.filter((item) => matches(goods().get(item.itemId), item.itemId)));
  const edit = (gun: OwnedGun) => {
    setChosen([]);
    if (editing() === gun.gunId) return setEditing(undefined);
    setLevel(String(gun.level)); setEditing(gun.gunId);
  };
  const more = (total: number) => <Show when={total > INVENTORY_LIMIT}><div class="inv-more">{INVENTORY_LIMIT} / {total} · {t('inventoryMore')}</div></Show>;

  return <>
    <div class="inv-tabs">
      <For each={[['guns', 'characters', props.guns.length], ['weapons', 'weapons', props.weapons.length], ['items', 'objects', props.items.length]] as const}>{([id, label, count]) =>
        <button type="button" class={view() === id ? 'active' : ''} aria-pressed={view() === id} onClick={() => setView(id)}>{t(label)} <b>{count}</b></button>}</For>
      <input class="input-field" aria-label={t('inventorySearch')} placeholder={t('inventorySearch')} value={query()} onInput={(e) => setQuery(e.currentTarget.value)}/>
    </div>
    <div class="inv-scroll">
      <Show when={view() === 'guns'}><For each={guns()}>{(gun) => {
        const skins = () => props.catalog.costumes.filter((entry) => entry.gunId === gun.gunId);
        const missing = () => skins().filter((entry) => !props.costumes.includes(entry.id));
        return <>
          <div class={`detail-row ${editing() === gun.gunId ? 'inv-open' : ''}`}>
            <CatalogImage entry={dolls().get(gun.gunId)} icon={Users} class="doll"/>
            <span class="min-w-0 flex-1 text-xs">{dollName(gun.gunId)} <span class="text-ice-500">#{gun.gunId}</span></span>
            <span class="text-xs font-bold text-ice-300">{t('levelShort')} {gun.level}</span>
            <span class="text-[10px] text-ice-500">{t('bond')} {gun.loveLevel}</span>
            <button type="button" class="text-button" title={t('editDoll')} aria-label={t('editDoll')} aria-expanded={editing() === gun.gunId} onClick={() => edit(gun)}><Pencil size={13}/></button>
            <button type="button" class="text-button" disabled={props.disabled} title={t('bondRaise')} onClick={() => props.raiseBond(gun.gunId)}><Sparkles size={13}/></button>
            <button type="button" class="text-button" disabled={props.disabled} title={t('removeCharacter')} onClick={() => props.remove(gun.gunId)}><Trash2 size={13}/></button>
          </div>
          <Show when={editing() === gun.gunId}><div class="inv-editor">
            <form class="flex items-end gap-2" onSubmit={(e) => { e.preventDefault(); props.setLevel(gun.gunId, Number(level())); }}>
              <label class="inv-label">{t('level')}<input class="input-field w-24" type="number" min="1" max="60" value={level()} onInput={(e) => setLevel(e.currentTarget.value)}/></label>
              <button type="submit" class="primary-button" disabled={props.disabled || Number(level()) === gun.level}>{t('commanderLevelApply')}</button>
            </form>
            <div class="inv-label mt-3">{t('skinsHeading')} · {skins().length - missing().length}/{skins().length}</div>
            <Show when={skins().length > 0} fallback={<div class="catalog-empty">{t('noSkins')}</div>}>
              <div class="skin-grid"><For each={skins()}>{(entry) => {
                const owned = () => props.costumes.includes(entry.id);
                return <button type="button" disabled={owned()} aria-pressed={owned() || chosen().includes(entry.id)} class={`skin-tile ${chosen().includes(entry.id) ? 'chosen' : ''} ${owned() ? 'owned' : ''}`}
                  onClick={() => setChosen((ids) => ids.includes(entry.id) ? ids.filter((id) => id !== entry.id) : [...ids, entry.id])}>
                  <span class="skin-art"><Show when={entry.image}><img src={entry.image} alt="" loading="lazy"/></Show><i class="skin-check"><Check size={12}/></i></span>
                  <span class="skin-name">{catalogName(entry, props.language)}</span><code>{owned() ? t('skinOwned') : `#${entry.id}`}</code></button>;
              }}</For></div>
              <div class="mt-2 flex items-center gap-3">
                <button type="button" class="primary-button" disabled={props.disabled || chosen().length === 0} onClick={() => void props.giveCostumes(chosen()).then((done) => { if (done) setChosen([]); })}>{t('skinsAdd')} ({chosen().length})</button>
                <Show when={missing().length > 0}><button type="button" class="text-button" onClick={() => setChosen(missing().map((entry) => entry.id))}>{t('skinsMissing')} ({missing().length})</button></Show>
              </div>
            </Show>
          </div></Show>
        </>;
      }}</For></Show>
      <Show when={view() === 'weapons'}><For each={weapons().slice(0, INVENTORY_LIMIT)}>{(weapon) => <div class="detail-row">
        <CatalogImage entry={arms().get(weapon.weaponId)} icon={Boxes} class="wide"/>
        <span class="min-w-0 flex-1 text-xs">{goodName(arms().get(weapon.weaponId), weapon.weaponId)} <span class="text-ice-500">#{weapon.weaponId}</span></span>
        <Show when={weapon.gunId}><span class="text-[10px] text-ice-500">{dollName(weapon.gunId)}</span></Show>
        <span class="text-xs font-bold text-ice-300">{t('levelShort')} {weapon.level}</span></div>}</For>{more(weapons().length)}</Show>
      <Show when={view() === 'items'}><div class="inv-grid"><For each={items().slice(0, INVENTORY_LIMIT)}>{(item) => <div class="inv-item" title={`#${item.itemId}`}>
        <CatalogImage entry={goods().get(item.itemId)} icon={Package}/>
        <span class="min-w-0 flex-1"><span class="inv-name">{goodName(goods().get(item.itemId), item.itemId)}</span><b>×{item.count.toLocaleString(props.language)}</b></span></div>}</For></div>{more(items().length)}</Show>
      <Show when={(view() === 'guns' ? guns() : view() === 'weapons' ? weapons() : items()).length === 0}><div class="catalog-empty">{t('inventoryEmpty')}</div></Show>
    </div>
  </>;
}

function SkinGallery(props: { title: string; selectedLabel: string; allLabel: string; noneLabel: string; empty: string; language: Language; entries: CatalogEntry[]; chosen: number[]; toggle: (id: number) => void; setAll: (ids: number[]) => void }) {
  return <div class="skin-gallery">
    <div class="skin-gallery-head"><b>{props.title}</b><span>{props.chosen.length}/{props.entries.length} {props.selectedLabel}</span>
      <button type="button" class="text-button" onClick={() => props.setAll(props.entries.map((entry) => entry.id))}>{props.allLabel}</button>
      <button type="button" class="text-button" onClick={() => props.setAll([])}>{props.noneLabel}</button></div>
    <Show when={props.entries.length > 0} fallback={<div class="catalog-empty">{props.empty}</div>}>
      <div class="skin-grid"><For each={props.entries}>{(entry) => <button type="button" aria-pressed={props.chosen.includes(entry.id)} class={`skin-tile ${props.chosen.includes(entry.id) ? 'chosen' : ''}`} onClick={() => props.toggle(entry.id)}>
        <span class="skin-art"><Show when={entry.image}><img src={entry.image} alt="" loading="lazy"/></Show><i class="skin-check"><Check size={12}/></i></span>
        <span class="skin-name">{catalogName(entry, props.language)}</span><code>#{entry.id}</code></button>}</For></div>
    </Show>
  </div>;
}

function CatalogPicker(props: { total?: number; id: string; language: Language; nameMode?: 'item-weapon'; entries: CatalogEntry[]; selectedId: number; query: string; placeholder: string; empty: string; resultsLabel: string; onQuery: (query: string) => void; choose: (entry: CatalogEntry) => void }) {
  const [open, setOpen] = createSignal(false);
  const [activeIndex, setActiveIndex] = createSignal(0);
  let blurTimer: number | undefined;
  onCleanup(() => { if (blurTimer) window.clearTimeout(blurTimer); });
  const chooseAt = (index: number) => {
    const entry = props.entries[index];
    if (!entry) return;
    props.choose(entry);
    setActiveIndex(0);
    setOpen(false);
  };
  return <div class={`catalog-picker ${open() ? 'catalog-picker-open' : ''}`}>
    <div class="catalog-input-wrap"><Search size={15}/><input aria-label={props.placeholder} role="combobox" aria-autocomplete="list" aria-expanded={open()} aria-controls={`catalog-options-${props.id}`} placeholder={props.placeholder} value={props.query} onFocus={() => { setOpen(true); setActiveIndex(0); }} onBlur={() => { blurTimer = window.setTimeout(() => setOpen(false), 180); }} onInput={(event) => { props.onQuery(event.currentTarget.value); setActiveIndex(0); setOpen(true); }} onKeyDown={(event) => {
      if (event.key === 'ArrowDown') { event.preventDefault(); setOpen(true); setActiveIndex((index) => Math.min(index + 1, props.entries.length - 1)); }
      else if (event.key === 'ArrowUp') { event.preventDefault(); setActiveIndex((index) => Math.max(index - 1, 0)); }
      else if (event.key === 'Enter' && open()) { event.preventDefault(); chooseAt(activeIndex()); }
      else if (event.key === 'Escape') setOpen(false);
    }}/><button type="button" class="catalog-toggle" aria-label={props.placeholder} aria-expanded={open()} onMouseDown={(event) => event.preventDefault()} onClick={() => setOpen((value) => !value)}><span class={`catalog-chevron ${open() ? 'expanded' : ''}`}></span></button></div>
    <Show when={open()}><div class="catalog-dropdown" id={`catalog-options-${props.id}`} role="listbox"><Show when={props.entries.length > 0} fallback={<div class="catalog-empty">{props.empty}</div>}><div class="catalog-result-count">{props.entries.length}{props.total && props.total > props.entries.length ? ` / ${props.total}` : ''} · {props.resultsLabel}</div><For each={props.entries}>{(entry, index) => <button type="button" role="option" aria-selected={props.selectedId === entry.id} class={`catalog-option ${props.selectedId === entry.id ? 'selected' : ''} ${activeIndex() === index() ? 'keyboard-active' : ''}`} onMouseEnter={() => setActiveIndex(index())} onMouseDown={(event) => event.preventDefault()} onClick={() => chooseAt(index())}><span class="catalog-option-image"><Show when={entry.image} fallback={<span>{entry.id.toString().slice(-3)}</span>}><img src={entry.image} alt="" loading="lazy" /></Show></span><span class="catalog-option-copy"><b>{catalogName(entry, props.language)}</b><Show when={displayCatalogAlias(entry, props.language, props.nameMode)}>{(alias) => <small>{alias()}</small>}</Show></span><code>#{entry.id}</code></button>}</For></Show></div></Show>
  </div>;
}

function normalizeCatalogQuery(value: string) {
  return value.trim().normalize('NFD').replace(/[\u0300-\u036f]/g, '').toLocaleLowerCase();
}

function catalogSearchText(entry: CatalogEntry) {
  return `${entry.name} ${entry.displayName ?? ''} ${Object.values(entry.names ?? {}).join(' ')} ${entry.aliases?.join(' ') ?? ''} ${entry.id}`;
}

function displayCatalogAlias(entry: CatalogEntry, locale: Language, mode?: 'item-weapon') {
  if (mode === 'item-weapon') return undefined;
  const currentName = catalogName(entry, locale);
  return entry.aliases?.find((alias) => alias !== currentName && /^[\p{L}\p{N} -]+$/u.test(alias) && !alias.includes('_') && !/^\d+$/.test(alias));
}
