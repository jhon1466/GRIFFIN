import { For, Show, createMemo, createSignal, type JSX } from 'solid-js';
import { CalendarDays, Check, ChevronRight, X } from 'lucide-solid';
import { FilterRow, Options, Trait, type DateVisibility } from './CatalogFilters';
import { types } from './localEquipment';
import { catalogLabel } from './catalogLabels';
import type { Language } from '../i18n';
import {
  facetOptions,
  firstAppearance,
  historyFor,
  regions,
  roster,
  type FacetChoice,
  type Listing,
  type Order,
  type Region,
} from './localRoster';

const strings = {
  zh: {
    role: '职业',
    element: '属性',
    weapon: '武器',
    rank: '星级',
    squad: '小队',
    roles: '定位',
    sort: '排序',
    desc: '编号降序',
    asc: '编号升序',
    latest: '国服上线 ↓',
    earliest: '国服上线 ↑',
    globalLatest: '国际服上线 ↓',
    globalEarliest: '国际服上线 ↑',
    stars: '星级优先',
    name: '名称排序',
    clear: '重置筛选',
    all: '全部',
    missing: '未收录',
    history: '卡池历程',
    first: '首次登场',
    cn: '国服',
    en: '国际服',
    forecast: '预告',
    open: '不限时',
    noHistory: '该服暂无记录',
    pool: '定向采购',
    regular: '常规采购',
    close: '关闭',
    allOf: '可多选，同时满足',
    snapshot: '离线记录',
  },
  en: {
    role: 'Class',
    element: 'Element',
    weapon: 'Weapon',
    rank: 'Rarity',
    squad: 'Squad',
    roles: 'Roles',
    sort: 'Sort',
    desc: 'ID ↓',
    asc: 'ID ↑',
    latest: 'CN debut ↓',
    earliest: 'CN debut ↑',
    globalLatest: 'Global debut ↓',
    globalEarliest: 'Global debut ↑',
    stars: 'Rarity ↓',
    name: 'Name',
    clear: 'Reset filters',
    all: 'All',
    missing: 'Unknown',
    history: 'Banner history',
    first: 'Debut',
    cn: 'CN',
    en: 'Global',
    forecast: 'Preview',
    open: 'Ongoing',
    noHistory: 'No records for this server',
    pool: 'Targeted',
    regular: 'Standard',
    close: 'Close',
    allOf: 'Match all selected',
    snapshot: 'Offline records',
  },
  es: {
    role: 'Clase',
    element: 'Elemento',
    weapon: 'Arma',
    rank: 'Rareza',
    squad: 'Escuadrón',
    roles: 'Roles',
    sort: 'Ordenar',
    desc: 'ID ↓',
    asc: 'ID ↑',
    latest: 'Debut CN ↓',
    earliest: 'Debut CN ↑',
    globalLatest: 'Debut global ↓',
    globalEarliest: 'Debut global ↑',
    stars: 'Rareza ↓',
    name: 'Nombre',
    clear: 'Restablecer',
    all: 'Todo',
    missing: 'Sin datos',
    history: 'Historial de reclutamiento',
    first: 'Debut',
    cn: 'CN',
    en: 'Global',
    forecast: 'Avance',
    open: 'Sin límite',
    noHistory: 'Sin registros para este servidor',
    pool: 'Adquisición dirigida',
    regular: 'Adquisición estándar',
    close: 'Cerrar',
    allOf: 'Deben coincidir todos los filtros',
    snapshot: 'Datos locales',
  },
  ko: {
    role: '병과',
    element: '속성',
    weapon: '무기',
    rank: '등급',
    squad: '소대',
    roles: '역할',
    sort: '정렬',
    desc: 'ID ↓',
    asc: 'ID ↑',
    latest: '중국 출시 ↓',
    earliest: '중국 출시 ↑',
    globalLatest: '글로벌 출시 ↓',
    globalEarliest: '글로벌 출시 ↑',
    stars: '등급 ↓',
    name: '이름',
    clear: '필터 초기화',
    all: '전체',
    missing: '미상',
    history: '모집 기록',
    first: '첫 등장',
    cn: '중국',
    en: '글로벌',
    forecast: '예고',
    open: '진행 중',
    noHistory: '해당 서버 기록 없음',
    pool: '지정 모집',
    regular: '상시 모집',
    close: '닫기',
    allOf: '선택 조건 모두 충족',
    snapshot: '오프라인 기록',
  },
  ja: {
    role: '職業',
    element: '属性',
    weapon: '武器',
    rank: 'レア度',
    squad: '小隊',
    roles: '役割',
    sort: '並び順',
    desc: 'ID 降順',
    asc: 'ID 昇順',
    latest: '中国版登場 ↓',
    earliest: '中国版登場 ↑',
    globalLatest: 'グローバル版登場 ↓',
    globalEarliest: 'グローバル版登場 ↑',
    stars: 'レア度順',
    name: '名前順',
    clear: 'リセット',
    all: 'すべて',
    missing: '未収録',
    history: '募集履歴',
    first: '初登場',
    cn: '中国版',
    en: 'グローバル版',
    forecast: '予告',
    open: '常設',
    noHistory: '記録なし',
    pool: '限定募集',
    regular: '通常募集',
    close: '閉じる',
    allOf: 'すべての条件に一致',
    snapshot: 'オフライン記録',
  },
};
type Local = { language: Language };
const families = [
  [
    '输出',
    '单体输出 单体爆发 范围输出 爆发输出 持续输出 复合输出 近战输出 固定伤害 延迟伤害 累积伤害 稳态伤害 负载攻击 普攻强化 破稳转伤 无视防御',
  ],
  ['辅助', '治疗 回稳治疗 增益 复合增益 群体支援 全场增益 随机增益 增伤 溢出增伤 护盾增伤 再动'],
  ['防护', '护盾 稳态防护 伤害分担 高额减伤 掩体保护 隐身'],
  ['控制', '减益 控制 群体控制 单体减益 减益触发 负防御 范围牵引'],
  [
    '机制',
    '协击 召唤 追击 反击 先制反击 连击 地格 叠层 分身 位移 传送 灵活作战 斩域技能 无视阻挡 大范围 全场范围',
  ],
];
const knownPositions = facetOptions('roles');
const positionGroups = families.map(([name, values]) => ({
  name,
  values: values.split(' ').filter((v) => knownPositions.includes(v)),
}));
const other = knownPositions.filter((v) => !positionGroups.some((g) => g.values.includes(v)));
if (other.length) positionGroups.push({ name: '其他', values: other });

// Keep related formations together, then include any new squads before Unknown.
const squadOrder = [
  '闪电小队',
  '艾莫号·综合梯队',
  '艾莫号·三代人形小队',
  '艾莫号·铁血工造',
  'H.I.D.E. 404',
  'H.I.D.E. 404一队',
  'H.I.D.E. 404二队',
  '霜降小队',
  '火花小队',
  'AR小队',
  '16LAB',
  '忤逆小队',
  '国安局',
  'POL-03治安管理部门',
  '人形社区',
  '方糖咖啡馆',
  '季风乐队',
];
const availableSquads = facetOptions('squad');
const squads = [
  ...squadOrder.filter((name) => availableSquads.includes(name)),
  ...availableSquads.filter((name) => !squadOrder.includes(name)).map((name) => name || '?'),
];
const rarities = facetOptions('rank');
const traits = [
  { key: 'role', values: ['火力', '防卫', '尖兵', '支援'] },
  { key: 'element', values: facetOptions('element') },
  { key: 'weapon', values: types },
] as const;
type RosterSelection = Local & { choices: FacetChoice; change: (next: FacetChoice) => void };

export function RosterRank(p: RosterSelection) {
  return (
    <Options
      language={p.language}
      label={strings[p.language].rank}
      values={rarities}
      value={p.choices.rank?.[0]}
      word={(v) => v + ' ★'}
      set={(v) => p.change({ ...p.choices, rank: v ? [v] : [] })}
    />
  );
}

export function RosterSort(p: Local & { order: Order; change: (order: Order) => void }) {
  const l = () => strings[p.language];
  return (
    <select aria-label={l().sort} value={p.order} onChange={(e) => p.change(e.currentTarget.value as Order)}>
      <For each={['desc', 'asc', 'latest', 'earliest', 'globalLatest', 'globalEarliest', 'rank', 'name'] as const}>
        {(k) => <option value={k}>{k === 'rank' ? l().stars : l()[k]}</option>}
      </For>
    </select>
  );
}

export function RosterFilters(p: RosterSelection & { showSquad: boolean }) {
  const l = () => strings[p.language];
  function choose(key: 'role' | 'element' | 'weapon' | 'squad', value: string) {
    p.change({ ...p.choices, [key]: value ? [value] : [] });
  }
  function toggle(v: string) {
    const prev = p.choices.roles ?? [];
    p.change({ ...p.choices, roles: prev.includes(v) ? prev.filter((x) => x !== v) : [...prev, v] });
  }
  return (
    <>
      <div class="lo-primary-filters">
        <For each={traits}>
          {({ key, values }) => (
            <div class="lo-facet" data-facet={key}>
              <Options
                language={p.language}
                label={l()[key]}
                values={values}
                icons
                word={(v) => catalogLabel(v, p.language)}
                value={p.choices[key]?.[0]}
                set={(v) => choose(key, v)}
              />
              <label class="lo-compact-facet">
                {l()[key]}
                <select
                  aria-label={l()[key]}
                  value={p.choices[key]?.[0] ?? ''}
                  classList={{ 'lo-active': !!p.choices[key]?.length }}
                  onChange={(e) => choose(key, e.currentTarget.value)}
                >
                  <option value="">{l().all}</option>
                  <For each={values}>
                    {(value) => <option value={value}>{catalogLabel(value, p.language)}</option>}
                  </For>
                </select>
              </label>
            </div>
          )}
        </For>
      </div>
      <FilterRow language={p.language} label={l().roles}>
        <div class="lo-options" title={l().allOf}>
          <strong>{l().roles}</strong>
          <button aria-pressed={!p.choices.roles?.length} onClick={() => p.change({ ...p.choices, roles: [] })}>
            {l().all}
          </button>
        </div>
        <For each={positionGroups}>
          {(group) => (
            <div class="lo-options" data-color={group.name} role="group" aria-label={catalogLabel(group.name, p.language)}>
              <strong>{catalogLabel(group.name, p.language)}</strong>
              <For each={group.values}>
                {(v) => (
                  <button aria-pressed={p.choices.roles?.includes(v) ?? false} onClick={() => toggle(v)}>
                    {catalogLabel(v, p.language)}
                  </button>
                )}
              </For>
            </div>
          )}
        </For>
      </FilterRow>
      <Show when={p.showSquad}>
        <div class="lo-squads">
          <FilterRow language={p.language} label={l().squad}>
            <Options
              language={p.language}
              label={l().squad}
              values={squads}
              value={p.choices.squad?.[0]}
              set={(v) => choose('squad', v)}
              word={(v) => (v === '?' ? l().missing : catalogLabel(v, p.language))}
            />
          </FilterRow>
        </div>
      </Show>
    </>
  );
}

export function DollCard(
  p: Local & {
    dates: DateVisibility;
    id: number;
    selected: boolean;
    name: string;
    amount: string;
    pick: () => void;
    showHistory: (region: Region) => void;
    children: JSX.Element;
  }
) {
  const l = () => strings[p.language];
  const meta = () => roster.get(p.id);
  return (
    <article class="lo-doll-card" classList={{ 'lo-picked': p.selected }}>
      <button class="lo-tile" aria-pressed={p.selected} onClick={p.pick} title={p.name + ' · #' + p.id}>
        <span class="lo-art">{p.children}</span>
        <code class="lo-id">#{p.id}</code>
        <Show when={p.amount}>
          <span class="lo-have">
            <Check size={11} />
            {p.amount}
          </span>
        </Show>
        <span class="lo-card-caption">
          <span class="lo-card-heading">
            <strong>{p.name}</strong>
            <Show when={meta()}>
              {(m) => (
                <span class="lo-stars" data-rank={m().rank}>
                  {'★'.repeat(m().rank)}
                </span>
              )}
            </Show>
          </span>
          <Show when={meta()} fallback={<span class="lo-roles">{l().missing}</span>}>
            {(m) => (
              <>
                <span class="lo-traits">
                  <Trait value={m().role} label={catalogLabel(m().role, p.language)} />
                  <Trait value={m().weapon} label={catalogLabel(m().weapon, p.language)} />
                  <Trait value={m().element} label={catalogLabel(m().element, p.language)} />
                </span>
                <Show when={p.dates.squad && m().squad}>
                  <span class="lo-squad" title={catalogLabel(m().squad, p.language)}>
                    {catalogLabel(m().squad, p.language)}
                  </span>
                </Show>
                <span class="lo-roles">{m().roles.map((role) => catalogLabel(role, p.language)).join(' · ')}</span>
              </>
            )}
          </Show>
        </span>
      </button>
      <For each={regions}>
        {(region) => {
          const first = () => firstAppearance[region].get(p.id);
          return (
            <Show when={p.dates[region]}>
              <button
                class="lo-date"
                title={p.name + ' · ' + l()[region] + ' · ' + l().history}
                onClick={() => p.showHistory(region)}
              >
                <span>{l()[region]}</span>
                <time>{first()?.start.slice(0, 10) || l().missing}</time>
                <Show when={first()?.preview}>
                  <em>{l().forecast}</em>
                </Show>
                <ChevronRight size={12} />
              </button>
            </Show>
          );
        }}
      </For>
    </article>
  );
}

export function BannerDialog(
  p: Local & { id: number; initialRegion: Region; name: (id: number) => string; close: () => void }
) {
  const [region, setRegion] = createSignal<Region>(p.initialRegion);
  let list!: HTMLElement;
  const rows = createMemo(() => historyFor(p.id, region()));
  const l = () => strings[p.language];
  const first = () => firstAppearance[region()].get(p.id);
  function title(row: Listing) {
    if (!row.featured) return row.title && catalogLabel(row.title, p.language);
    if (row.type === '常驻' || row.type === '开服') return l().regular;
    if (row.type.endsWith('自选')) return p.language === 'zh'
      ? row.type + '采购 · ' + row.featured.length + ' 人'
      : catalogLabel(row.type, p.language) + ' · ' + row.featured.length;
    return l().pool + ' · ' + row.featured.map(p.name).join(p.language === 'zh' || p.language === 'ja' ? '、' : ', ');
  }
  return (
    <dialog
      class="lo-dialog lo-history"
      ref={(el) => queueMicrotask(() => el.isConnected && el.showModal())}
      aria-labelledby="lo-history-title"
      onClose={p.close}
    >
      <header>
        <h3 id="lo-history-title">
          {p.name(p.id)} · {l().history}
        </h3>
        <button aria-label={l().close} onClick={p.close}>
          <X size={18} />
        </button>
      </header>
      <div class="lo-debut">
        <CalendarDays size={16} />
        {l()[region()]} · {first()?.preview ? l().forecast : l().first}
        <strong>{first()?.start ?? l().missing}</strong>
        <small>{region() === 'cn' ? 'UTC+8' : 'UTC−4'}</small>
      </div>
      <nav>
        <For each={regions}>
          {(r) => (
            <button
              aria-pressed={region() === r}
              onClick={() => {
                setRegion(r);
                list.scrollTop = 0;
              }}
            >
              {l()[r]}
            </button>
          )}
        </For>
        <small>{l().snapshot}</small>
      </nav>
      <section class="lo-records" ref={list}>
        <For each={rows()} fallback={<p>{l().noHistory}</p>}>
          {(row) => (
            <article>
              <span data-type={row.type}>{catalogLabel(row.type, p.language)}</span>
              <div>
                <b>{title(row)}</b>
                <Show when={row.featured && row.title}>
                  <small>{row.title && catalogLabel(row.title, p.language)}</small>
                </Show>
                <time>
                  {row.start} {!row.preview && (row.featured || row.end) ? ' — ' + (row.end || l().open) : ''}
                </time>
              </div>
            </article>
          )}
        </For>
      </section>
    </dialog>
  );
}
