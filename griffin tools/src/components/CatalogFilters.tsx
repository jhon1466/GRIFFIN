import { For, Show, createSignal, onMount, onCleanup, type JSX } from 'solid-js';
import {
  ArrowUpRight,
  Bolt,
  CalendarDays,
  ChevronDown,
  CircleDot,
  Crosshair,
  Droplets,
  Flame,
  Focus,
  Gem,
  Hexagon,
  Orbit,
  Radar,
  Shield,
  ShieldPlus,
  Snowflake,
  Swords,
  Target,
  Users,
  Waves,
  Zap,
} from 'lucide-solid';
import type { Language } from '../i18n';
import type { Region } from './localRoster';
import { catalogLabel } from './catalogLabels';
import { tierLabel } from './outfitText';
import {
  grades,
  kinds,
  outfitGroups,
  routes,
  types,
  type GearChoice,
  type OutfitChoice,
  type EquipmentOrder,
} from './localEquipment';

type Local = { language: Language };
export const directoryText = {
  zh: {
    squad: '小队',
    cn: '国服日期',
    en: '国际服日期',
    all: '全部',
    more: '展开或收起',
    filters: '筛选',
    reset: '重置筛选',
    arm: '武器类型',
    stars: '星级',
    link: '关联',
    owner: '关联人形',
    outfit: '衣装',
    grade: '分级',
    parts: '部件',
    route: '获取',
    features: '衣装特征',
    season: '时节',
    cut: '款式',
    theme: '主题',
    style: '风格',
    sort: '排序',
    catalog: '图鉴顺序',
    rarity: '星级优先',
    desc: '编号降序',
    cheap: '信用币 ↑',
    expensive: '信用币 ↓',
    findArm: '搜索武器、编号或关联人形',
    findOutfit: '搜索人形、衣装或标签',
    display: '显示{label}',
  },
  en: {
    squad: 'Squad',
    cn: 'CN dates',
    en: 'Global dates',
    all: 'All',
    more: 'Expand or collapse',
    filters: 'Filters',
    reset: 'Reset filters',
    arm: 'Type',
    stars: 'Rarity',
    link: 'Link',
    owner: 'Doll',
    outfit: 'Outfit',
    grade: 'Tier',
    parts: 'Parts',
    route: 'Source',
    features: 'Features',
    season: 'Season',
    cut: 'Type',
    theme: 'Theme',
    style: 'Style',
    sort: 'Sort',
    catalog: 'Catalog',
    rarity: 'Rarity ↓',
    desc: 'ID ↓',
    cheap: 'Credits ↑',
    expensive: 'Credits ↓',
    findArm: 'Weapon, ID or doll',
    findOutfit: 'Doll, outfit or tag',
    display: 'Show {label}',
  },
  es: {
    squad: 'Escuadrón',
    cn: 'Fecha CN',
    en: 'Fecha global',
    all: 'Todo',
    more: 'Expandir o contraer',
    filters: 'Filtros',
    reset: 'Restablecer',
    arm: 'Tipo de arma',
    stars: 'Rareza',
    link: 'Relación',
    owner: 'Personaje',
    outfit: 'Atuendo',
    grade: 'Nivel',
    parts: 'Piezas',
    route: 'Obtención',
    features: 'Rasgos',
    season: 'Época',
    cut: 'Tipo',
    theme: 'Tema',
    style: 'Estilo',
    sort: 'Ordenar',
    catalog: 'Orden del catálogo',
    rarity: 'Rareza ↓',
    desc: 'ID ↓',
    cheap: 'Fichas de Crédito ↑',
    expensive: 'Fichas de Crédito ↓',
    findArm: 'Arma, ID o personaje',
    findOutfit: 'Personaje, atuendo o etiqueta',
    display: 'Mostrar {label}',
  },
  ko: {
    squad: '소대',
    cn: '중국 서버 날짜',
    en: '글로벌 서버 날짜',
    all: '전체',
    more: '펼치기 / 접기',
    filters: '필터',
    reset: '필터 초기화',
    arm: '무기 종류',
    stars: '등급',
    link: '관계',
    owner: '인형',
    outfit: '의상',
    grade: '티어',
    parts: '부품',
    route: '획득처',
    features: '특징',
    season: '시즌',
    cut: '유형',
    theme: '테마',
    style: '스타일',
    sort: '정렬',
    catalog: '도감 순서',
    rarity: '등급 ↓',
    desc: 'ID ↓',
    cheap: '크레딧 ↑',
    expensive: '크레딧 ↓',
    findArm: '무기, ID 또는 인형 검색',
    findOutfit: '인형, 의상 또는 태그 검색',
    display: '{label} 표시',
  },
  ja: {
    squad: '小隊',
    cn: '中国版日付',
    en: '世界版日付',
    all: 'すべて',
    more: '展開・折りたたみ',
    filters: '絞り込み',
    reset: 'リセット',
    arm: '武器種',
    stars: 'レア度',
    link: '関連',
    owner: '人形',
    outfit: '衣装',
    grade: 'ランク',
    parts: '部品',
    route: '入手',
    features: '衣装の特徴',
    season: '季節',
    cut: '種類',
    theme: 'テーマ',
    style: 'スタイル',
    sort: '並び順',
    catalog: '図鑑順',
    rarity: 'レア度順',
    desc: 'ID 降順',
    cheap: 'クレジット ↑',
    expensive: 'クレジット ↓',
    findArm: '武器、ID、人形を検索',
    findOutfit: '人形、衣装、タグを検索',
    display: '{label}を表示',
  },
};

const glyphs: Record<string, typeof Flame> = {
  火力: Target,
  防卫: Shield,
  尖兵: ArrowUpRight,
  支援: ShieldPlus,
  燃烧: Flame,
  冷凝: Snowflake,
  酸蚀: Droplets,
  电导: Zap,
  物理: Hexagon,
  浊刻: Waves,
  源谐: Orbit,
  手枪: CircleDot,
  冲锋枪: Bolt,
  狙击枪: Crosshair,
  突击步枪: Focus,
  刀: Swords,
  机枪: Radar,
  霰弹枪: Gem,
};
export function Trait(p: { value: string; label?: string }) {
  return (
    <span class="lo-trait" data-tag={p.value}>
      <Show when={glyphs[p.value]} keyed>
        {(Icon) => <Icon size={14} strokeWidth={2.2} />}
      </Show>
      {p.label ?? p.value}
    </span>
  );
}

export type DateVisibility = Record<Region | 'squad', boolean>;
export function DateSwitch(
  p: Local & { dates: DateVisibility; change: (next: DateVisibility) => void; showSquad?: boolean }
) {
  const l = () => directoryText[p.language];
  const show = (label: string) => l().display.replace('{label}', label);
  return (
    <div class="lo-dates">
      <For each={['cn', 'en'] as const}>
        {(r) => (
          <button
            aria-pressed={p.dates[r]}
            aria-label={show(l()[r])}
            title={show(l()[r])}
            onClick={() => p.change({ ...p.dates, [r]: !p.dates[r] })}
          >
            <CalendarDays size={14} />
            {l()[r]}
          </button>
        )}
      </For>
      <Show when={p.showSquad}>
        <button
          class="lo-squad-switch"
          aria-pressed={p.dates.squad}
          title={show(l().squad)}
          onClick={() => p.change({ ...p.dates, squad: !p.dates.squad })}
        >
          <Users size={14} />
          {show(l().squad)}
          <ChevronDown size={13} />
        </button>
      </Show>
    </div>
  );
}

// Long rows stay one line until expanded. The last control remains reachable even at small widths.
export function FilterRow(p: Local & { children: JSX.Element; label: string; wrap?: boolean; heading?: boolean }) {
  let row!: HTMLDivElement;
  const [expanded, setExpanded] = createSignal(false);
  const [clipped, setClipped] = createSignal(false);
  onMount(() => {
    const measure = () => {
      if (expanded()) return;
      const next = row.nextElementSibling;
      const width = row.clientWidth + (next ? next.clientWidth + 5 : 0);
      setClipped(row.scrollWidth > width + 1);
    };
    const observer = new ResizeObserver(measure);
    observer.observe(row);
    for (const child of row.children) observer.observe(child);
    onCleanup(() => observer.disconnect());
  });
  const more = () => directoryText[p.language].more + ' · ' + p.label;
  function toggle() {
    row.scrollLeft = 0;
    setExpanded((v) => !v);
    const strip = row.parentElement,
      panel = row.closest('.lo-facets');
    if (!strip || !panel || !expanded()) return;
    // Keep the expanded group in view without scrolling the whole application.
    const bounds = strip.getBoundingClientRect(),
      view = panel.getBoundingClientRect();
    if (bounds.bottom > view.bottom)
      panel.scrollTop += Math.min(bounds.top - view.top, bounds.bottom - view.bottom);
  }
  return (
    <div class="lo-strip" classList={{ 'lo-expanded': expanded(), 'lo-wrap': p.wrap }}>
      <Show when={p.heading}>
        <strong class="lo-strip-heading">{p.label}</strong>
      </Show>
      <div ref={row} class="lo-strip-body">
        {p.children}
      </div>
      <Show when={p.heading || clipped() || expanded()}>
        <button class="lo-more" aria-expanded={expanded()} title={more()} aria-label={more()} onClick={toggle}>
          <ChevronDown size={15} />
        </button>
      </Show>
    </div>
  );
}

export function Options(
  p: Local & {
    label: string;
    values: readonly string[];
    value?: string;
    set: (v: string) => void;
    icons?: boolean;
    color?: string;
    word?: (v: string) => string;
    noAll?: boolean;
  }
) {
  return (
    <div class="lo-options" role="group" aria-label={p.label} data-color={p.color}>
      <strong>{p.label}</strong>
      <Show when={!p.noAll}>
        <button aria-pressed={!p.value} onClick={() => p.set('')}>
          {directoryText[p.language].all}
        </button>
      </Show>
      <For each={p.values}>
        {(v) => (
          <button aria-pressed={p.value === v} onClick={() => p.set(p.value === v ? '' : v)} data-tone={v}>
            {p.icons ? <Trait value={v} label={p.word?.(v)} /> : p.word ? p.word(v) : v}
          </button>
        )}
      </For>
    </div>
  );
}

export function GearFilters(p: Local & { choices: GearChoice; change: (v: GearChoice) => void; toolbar: boolean }) {
  const l = () => directoryText[p.language];
  const pick = (key: keyof GearChoice) => (v: string) => p.change({ ...p.choices, [key]: v });
  if (p.toolbar) {
    return (
      <FilterRow language={p.language} label={l().filters}>
        <Options language={p.language} label={l().stars} values={['5', '4', '3']}
          value={p.choices.rank} word={(v) => v + ' ★'} set={pick('rank')} />
        <Options language={p.language} label={l().link} values={['专属', '烙印', '契合', '初始', '通用']}
          value={p.choices.relation} word={(v) => catalogLabel(v, p.language)} set={pick('relation')} />
      </FilterRow>
    );
  }
  return (
    <FilterRow language={p.language} label={l().arm}>
      <Options language={p.language} label={l().arm} values={types} icons
        value={p.choices.type} word={(v) => catalogLabel(v, p.language)} set={pick('type')} />
    </FilterRow>
  );
}

export function WardrobeFilters(p: Local & { choices: OutfitChoice; change: (v: OutfitChoice) => void; toolbar: boolean }) {
  const l = () => directoryText[p.language];
  function group(key: keyof OutfitChoice, values: readonly string[]) {
    const label = () => (key === 'kind' ? l().outfit : l()[key]);
    const word = (v: string) => (key === 'grade' ? tierLabel(v, p.language) : catalogLabel(v, p.language));
    const pick = (v: string) => p.change({ ...p.choices, [key]: v });
    return (
      <Options
        language={p.language}
        label={label()}
        values={values}
        value={p.choices[key]}
        noAll={key === 'parts'}
        color={key}
        word={word}
        set={pick}
      />
    );
  }
  if (p.toolbar) {
    return (
      <FilterRow language={p.language} label={l().outfit}>
        {group('kind', kinds)}
        {group('parts', ['可换部件'])}
      </FilterRow>
    );
  }
  return (
    <div class="lo-catalog-filters lo-outfit-filters" lang={p.language}>
      <FilterRow language={p.language} label={l().grade}>
        {group('grade', Array.from(grades.keys()))}
      </FilterRow>
      <FilterRow language={p.language} label={l().route}>
        {group('route', routes)}
      </FilterRow>
      <FilterRow language={p.language} label={l().features} heading>
        {group('season', outfitGroups.season)}
        {group('cut', outfitGroups.cut)}
        {group('theme', outfitGroups.theme)}
        {group('style', outfitGroups.style)}
      </FilterRow>
    </div>
  );
}

const releaseSort = {
  zh: { cnLatest: '国服最新', globalLatest: '国际服最新' },
  en: { cnLatest: 'Newest · CN', globalLatest: 'Newest · Global' },
  es: { cnLatest: 'Recientes · CN', globalLatest: 'Recientes · Global' },
  ko: {
    cnLatest: '중국 서버 최신순',
    globalLatest: '글로벌 서버 최신순',
  },
  ja: { cnLatest: '中国版の新着順', globalLatest: '世界版の新着順' },
};
export type CatalogOrder = EquipmentOrder | 'cnLatest' | 'globalLatest';
export function GearSort(p: Local & { arm: boolean; order: CatalogOrder; change: (o: CatalogOrder) => void }) {
  const l = () => directoryText[p.language];
  return (
    <select
      aria-label={l().sort}
      value={p.order}
      onChange={(e) => p.change(e.currentTarget.value as CatalogOrder)}
    >
      <Show when={!p.arm}>
        <option value="cnLatest">{releaseSort[p.language].cnLatest}</option>
        <option value="globalLatest">{releaseSort[p.language].globalLatest}</option>
      </Show>
      <For
        each={
          p.arm ? (['catalog', 'desc', 'rarity'] as const) : (['catalog', 'owner', 'cheap', 'expensive'] as const)
        }
      >
        {(v) => <option value={v}>{l()[v]}</option>}
      </For>
    </select>
  );
}
