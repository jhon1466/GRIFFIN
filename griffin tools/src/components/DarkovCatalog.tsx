import { For, Show, createEffect, createMemo, createSignal, on, onCleanup, onMount } from 'solid-js';
import { Dynamic } from 'solid-js/web';
import {
  ArrowRight, Bomb, Boxes, BrickWall, Check, Coins, Cross, Crosshair, KeyRound,
  Expand, Layers, Package, RotateCcw, Scan, Swords, Search, Shield, Wrench,
} from 'lucide-solid';
import { normalize } from './localOpsModel';
import { groupOf } from './localItems';
import type { CatalogEntry } from './localCatalog';
import type { DarkovCatalogItem, DarkovLabel } from './DarkovOpsPanel';
import type { Language } from '../i18n';

const categories = [
  [307, 'catAmmo', Crosshair], [305, 'catArmor', Shield], [306, 'catMod', Wrench],
  [101, 'catWeapons', Swords],
  [313, 'catMed', Cross], [301, 'catGrenade', Bomb], [316, 'catPlate', BrickWall],
  [302, 'catMat', Boxes], [304, 'catCurrency', Coins], [308, 'catKey', KeyRound],
  [319, 'catUnits', Scan], [338, 'catExpansion', Expand], ['special', 'catSpecial', Layers],
] as const;

const labels = {
  zh: { all: '查看全部', category: '分类', any: '全部', reset: '重置筛选', preview: '离线预览', previewHint: '连接后以服务器目录为准', empty: '没有匹配的道具' },
  en: { all: 'View all', category: 'Category', any: 'All', reset: 'Reset filters', preview: 'Offline preview', previewHint: 'Connect for the server catalog', empty: 'No matching items' },
  es: { all: 'Ver todo', category: 'Categoría', any: 'Todas', reset: 'Restablecer filtros', preview: 'Vista sin conexión', previewHint: 'Conéctate para ver el catálogo del servidor', empty: 'Sin resultados' },
  ko: {
    all: '모두 보기',
    category: '분류',
    any: '전체',
    reset: '필터 초기화',
    preview: '오프라인 미리보기',
    previewHint: '연결하면 서버 목록을 표시합니다',
    empty: '일치하는 아이템이 없습니다',
  },
  ja: { all: 'すべて見る', category: '分類', any: 'すべて', reset: '絞り込みを解除', preview: 'オフライン表示', previewHint: '接続後はサーバーの一覧を表示', empty: '該当するアイテムはありません' },
};

type Category = typeof categories[number][1];
const shortNames: Record<Language, Partial<Record<Category, string>>> = {
  zh: { catWeapons: '武器', catArmor: '防具', catMed: '医疗防护', catGrenade: '投掷物', catMat: '物资', catCurrency: '货币', catKey: '钥匙', catExpansion: '扩容', catSpecial: '其他' },
  en: { catWeapons: 'Weapons', catArmor: 'Armor', catMod: 'Attachments', catMed: 'Medical', catPlate: 'Plates', catMat: 'Materials', catCurrency: 'Currency', catUnits: 'Units', catExpansion: 'Storage', catSpecial: 'Other' },
  es: { catWeapons: 'Armas', catArmor: 'Armaduras', catMod: 'Accesorios', catMed: 'Medicina', catPlate: 'Placas', catMat: 'Materiales', catCurrency: 'Monedas', catUnits: 'Unidades', catSpecial: 'Otros' },
  ko: {
    catWeapons: '무기',
    catArmor: '방어구',
    catMod: '부착물',
    catMed: '의료',
    catPlate: '장갑판',
    catMat: '물자',
    catCurrency: '화폐',
    catUnits: '유닛',
    catExpansion: '확장',
    catSpecial: '기타',
  },
  ja: { catWeapons: '武器', catArmor: '防具', catMod: 'アタッチメント', catMed: '回復', catPlate: 'プレート', catMat: '素材', catCurrency: '通貨', catUnits: 'ユニット', catExpansion: '拡張', catSpecial: 'その他' },
};

export function DarkovArt(p: { src?: string; type?: number }) {
  const [failed, setFailed] = createSignal<string>();
  return (
    <span class="dv-art" aria-hidden="true">
      <Show when={p.src && p.src !== failed()} fallback={
        <Dynamic component={categories.find(([key]) => key === p.type)?.[2] ?? Package} size={26}/>
      }>
        <img src={p.src} loading="lazy" alt="" onError={() => setFailed(p.src)}/>
      </Show>
    </span>
  );
}

// Longer captions need fewer columns to keep ammo types and grades distinguishable.
const tileWidths: Record<Language, number> = { zh: 100, ja: 118, ko: 126, en: 144, es: 156 };

type Entry = Pick<DarkovCatalogItem, 'id' | 'itemType'> & { rank?: number };

// The server's isAttachment flag now denotes co-compute units. Match the
// grant endpoint's ID ranges so older catalogs also keep weapon mods separate.
export function darkovItemType(id: number, serverType?: number) {
  if (Math.floor(id / 1_000_000) === 306) return 306;
  if (Math.floor(id / 10_000) === 319) return 319;
  return serverType ?? (id >= 1_000_000 ? Number(String(id).slice(0, 3)) : 0);
}

export default function DarkovCatalog(p: {
  language: Language;
  t: DarkovLabel;
  items: CatalogEntry[];
  catalog: DarkovCatalogItem[];
  offline: boolean;
  selected: number;
  select: (id: number) => void;
  image: (id: number) => string | undefined;
  itemName: (id: number) => string;
  matches: (id: number, query: string) => boolean;
}) {
  let scroller!: HTMLDivElement;
  const [filter, setFilter] = createSignal('all');
  const [search, setSearch] = createSignal('');
  const l = () => labels[p.language];
  const title = (name: Category) => p.t(name).replace(/\s*\(\d+\)$/, '');
  const [width, setWidth] = createSignal(0);
  const columns = createMemo(() => {
    const gap = 6;
    return Math.max(1, Math.floor((width() + gap) / (tileWidths[p.language] + gap)));
  });
  // One complete row in each overview section. Measure the scroll area
  // rather than the window so both panel layouts use the available space.
  onMount(() => {
    const observer = new ResizeObserver(([entry]) => setWidth(entry.contentRect.width));
    observer.observe(scroller);
    onCleanup(() => observer.disconnect());
  });
  const entries = createMemo<Entry[]>(() => p.offline
    ? p.items.filter(item => groupOf(item.id) === 'dark').map(item => ({
        id: item.id, itemType: darkovItemType(item.id),
      }))
    : p.catalog);
  const groups = createMemo(() => {
    const rows = categories.map(([key, name, icon]) => ({ key: String(key), name, icon, list: [] as Entry[] }));
    const byType = new Map(rows.map(row => [row.key, row]));
    for (const item of entries()) {
      // Prototype and standard weapons share one section.
      const type = item.itemType === 105 ? 101 : item.itemType;
      (byType.get(String(type)) ?? byType.get('special')!).list.push(item);
    }
    return rows.filter(row => row.list.length);
  });
  const visible = createMemo(() => {
    const sections = filter() === 'all' ? groups() : groups().filter(row => row.key === filter());
    const q = normalize(search().trim().replace(/^#/, ''));
    if (!q) return sections;
    return sections.map(row => ({
      ...row,
      list: row.list.filter(item => p.matches(item.id, q)),
    })).filter(row => row.list.length);
  });
  createEffect(on(groups, rows => {
    if (!rows.some(row => row.key === filter())) setFilter('all');
  }));
  const count = () => visible().reduce((total, group) => total + group.list.length, 0);
  function chooseCategory(key: string) {
    setFilter(key);
    scroller.scrollTop = 0;
  }
  const reset = () => { chooseCategory('all'); setSearch(''); };
  createEffect(on(() => p.offline, reset, { defer: true }));
  createEffect(on(search, () => { scroller.scrollTop = 0; }));

  return (
    <div class="dv-browser">
      <div class="dv-tools">
        <label class="search-field">
          <Search size={16}/>
          <input type="search" aria-label={p.t('searchLabel')} placeholder={p.t('searchPlaceholder')}
            value={search()} onInput={e => setSearch(e.currentTarget.value)} onKeyDown={e => { if (e.key === 'Enter') e.preventDefault(); }}/>
        </label>
        <div class="dv-categories" role="group" aria-label={p.t('categoryLabel')}>
          <strong>{l().category}</strong>
          <button type="button" aria-pressed={filter() === 'all'} title={p.t('catAll')} onClick={() => chooseCategory('all')}>
            {l().any}
          </button>
          <For each={groups()}>{group => (
            <button type="button" aria-pressed={filter() === group.key} title={title(group.name)}
              onClick={() => chooseCategory(group.key)}>
              <Dynamic component={group.icon} size={13} aria-hidden="true"/>
              {shortNames[p.language][group.name] ?? title(group.name)}
            </button>
          )}</For>
        </div>
        <Show when={p.offline}><span class="dv-preview" title={l().previewHint}>{l().preview}</span></Show>
        <span class="dv-count" aria-live="polite">{p.t('catalogCount', { shown: count(), total: entries().length })}</span>
        <button type="button" class="quiet-button" aria-label={l().reset} title={l().reset} onClick={reset}><RotateCcw size={15}/></button>
      </div>
      <div ref={scroller} class="darkov-catalog" style={{ '--dv-columns': String(columns()) }}>
        <For each={visible()} fallback={<div class="catalog-empty">{entries().length ? l().empty : p.t('catalogEmpty')}</div>}>
          {(group) => {
            const preview = () => filter() === 'all' && !search().trim() && group.list.length > columns();
            return (
              <section class="dv-group">
                <header>
                  <Dynamic component={group.icon} size={14}/>
                  <h4>{title(group.name)}</h4><b>{group.list.length}</b>
                  <Show when={preview()}>
                    <button type="button" aria-label={l().all + ' · ' + title(group.name)}
                      onClick={() => chooseCategory(group.key)}>{l().all}<ArrowRight size={12}/></button>
                  </Show>
                </header>
                <div class="dv-tiles">
                  <For each={preview() ? group.list.slice(0, columns()) : group.list}>{item => (
                    <button type="button" class="dv-tile" aria-pressed={p.selected === item.id}
                      title={p.itemName(item.id) + ' · #' + item.id} onClick={() => p.select(item.id)}>
                      <DarkovArt src={p.image(item.id)} type={item.itemType}/>
                      <Show when={item.rank}><small data-rank={item.rank}>★{item.rank}</small></Show>
                      <Show when={p.selected === item.id}><i><Check size={13}/></i></Show>
                      <strong>{p.itemName(item.id)}</strong>
                      <code>#{item.id}</code>
                    </button>
                  )}</For>
                </div>
              </section>
            );
          }}
        </For>
      </div>
    </div>
  );
}
