import { For, Show, createEffect, createMemo, createSignal, on, type JSX } from 'solid-js';
import {
  ArrowRight,
  Boxes,
  Check,
  ChevronsUp,
  ChevronRight,
  CircleAlert,
  Coins,
  Crosshair,
  Gift,
  Layers,
  Paintbrush,
  Sparkles,
  Ticket,
  Users,
  Wrench,
  Zap,
} from 'lucide-solid';
import type { Language, TranslationKey } from '../i18n';
import type { CatalogEntry } from './localCatalog';
import { categoryName } from './ItemDirectory';
import {
  countLimits,
  defaultGrant,
  planQuick,
  quickItems,
  type GrantOptions,
  type PlanStep,
  type QuickGrant,
  type QuickPick,
} from './localOpsModel';
import '../styles/quick-home.css';
import type { BatchParts, BatchSettings } from './loadoutModel';
import { attachmentText } from './attachmentText';

const words = {
  zh: {
    home: '常用功能',
    bundle: '全部发放',
    dolls: '全部人形',
    items: '材料与资源',
    weapons: '全部武器',
    skins: '武器涂装',
    helix: '神经螺旋',
    resources: '货币与体力',
    perItem: '每种补至',
    issueItems: '发放材料与资源',
    overview: '物品总览',
    owned: '当前持有',
    dollsHint: '补齐人形、衣装和部件',
    helices: '解锁已持有人形的全部节点并发放钥匙',
    add: '发放数量',
    limit: '上限',
    addWeapons: '每种武器都会新增副本，包括已持有的武器。',
  },
  en: {
    home: 'Quick actions',
    bundle: 'Grant all',
    dolls: 'All dolls',
    items: 'Materials & resources',
    weapons: 'All weapons',
    skins: 'Weapon skins',
    helix: 'Neural Helix',
    resources: 'Currency & stamina',
    perItem: 'Top up each to',
    issueItems: 'Grant materials and resources',
    overview: 'Item directory',
    owned: 'Owned',
    dollsHint: 'Complete dolls, outfits and parts',
    helices: 'Unlock nodes and keys for all owned dolls',
    add: 'Quantity to add',
    limit: 'Max',
    addWeapons: 'Copies are added even for weapons already owned.',
  },
  es: {
    home: 'Accesos rápidos',
    bundle: 'Entregar todo',
    dolls: 'Todos los personajes',
    items: 'Materiales y recursos',
    weapons: 'Todas las armas',
    skins: 'Aspectos de armas',
    helix: 'Hélice neural',
    resources: 'Monedas y resistencia',
    perItem: 'Cantidad objetivo',
    issueItems: 'Entregar materiales y recursos',
    overview: 'Ver objetos',
    owned: 'En posesión',
    dollsHint: 'Completar personajes, atuendos y accesorios',
    helices: 'Desbloquear los nodos y entregar las teclas de los personajes que ya tienes',
    add: 'Cantidad a añadir',
    limit: 'Máx.',
    addWeapons: 'Se añaden copias de todas las armas, incluidas las que ya tienes.',
  },
  ko: {
    home: '자주 쓰는 기능',
    bundle: '일괄 지급',
    dolls: '모든 인형',
    items: '재료 및 자원',
    weapons: '모든 무기',
    skins: '무기 스킨',
    helix: '신경 나선',
    resources: '화폐 및 체력',
    perItem: '각 목표 수량',
    issueItems: '재료 및 자원 지급',
    overview: '아이템 목록',
    owned: '보유',
    dollsHint: '인형, 의상 및 부품 모두 지급',
    helices: '보유 인형의 모든 노드와 키 해금',
    add: '추가 수량',
    limit: '최대',
    addWeapons: '이미 보유한 무기도 추가 지급됩니다.',
  },
  ja: {
    home: 'よく使う機能',
    bundle: 'まとめて付与',
    dolls: '全人形',
    items: '素材と資源',
    weapons: '全武器',
    skins: '武器スキン',
    helix: 'ニューラルヘリックス',
    resources: '通貨とスタミナ',
    perItem: '各素材の補充目標',
    issueItems: '素材と資源を付与',
    overview: 'アイテム一覧',
    owned: '所持数',
    dollsHint: '未所持の人形・衣装・部品を付与',
    helices: '所持人形の全ノードとキーを解放',
    add: '追加数量',
    limit: '上限',
    addWeapons: '所持済みの武器も含め、各武器の所持数が増えます。',
  },
};
export const quickTitle = (language: Language) => words[language].home;
const shortcuts = [
  ['bundle', 'bundle', Boxes],
  ['bulkDolls', 'dolls', Users],
  ['bulkItems', 'items', Gift],
  ['bulkWeapons', 'weapons', Crosshair],
  ['bulkSkins', 'skins', Paintbrush],
  ['bulkHelix', 'helix', Zap],
] as const;
const groups = [
  ['draws', Ticket],
  ['resources', Coins],
  ['dollMaterials', Users],
  ['weaponMaterials', Wrench],
] as const;
export type QuickPartsControls = {
  addDolls: boolean;
  options: GrantOptions;
  copies: string;
  selection: BatchParts;
  change: (next: BatchParts) => void;
};
type Props = {
  offlinePreview?: boolean;
  starterWeapons?: number;
  loadout?: (settings: QuickPartsControls) => JSX.Element;
  pendingParts?: number;
  ownedWeapons?: number;
  language: Language;
  t: (key: TranslationKey) => string;
  items: Map<number, CatalogEntry>;
  art: (e: CatalogEntry) => JSX.Element;
  name: (e: CatalogEntry) => string;
  uid: number;
  loaded: boolean;
  busy: boolean;
  inventory?: Map<number, number>;
  review: (steps: PlanStep[], summary: string, batch: boolean, gear?: BatchSettings) => void;
  openItems: () => void;
  preview: string;
  loadFirst: string;
  warning: string;
};

type GrantGroup = 'bulkDolls' | 'bulkWeapons';
const grantText = {
  zh: {
    level: '升至 60 级',
    segment: '锥体升至 6 锥',
    helix: '解锁全部神经螺旋节点并发放钥匙',
    bond: '契合度升至 9 级并缔结誓约',
    owned: '仅培养已持有的人形',
    weapons: '每种武器追加',
    refine: '精炼升至 5 级',
    weaponLevel: '等级升至 60 级',
    one: '1 把',
    custom: '自定义',
    scope: '强化范围包括已持有和本次新增的武器。',
    xp: '单独精炼会清空被修改武器当前等级的经验。',
  },
  en: {
    level: 'Raise to Lv. 60',
    segment: 'Segment 6',
    helix: 'Unlock all Helix nodes and keys',
    bond: 'Affinity 9 and vow',
    owned: 'Train owned dolls only',
    weapons: 'Add per weapon',
    refine: 'Refinement 5',
    weaponLevel: 'Raise to Lv. 60',
    one: '1 copy',
    custom: 'Custom',
    scope: 'Upgrades affect existing and new weapons.',
    xp: 'Refining alone resets XP within the current level on changed weapons.',
  },
  es: {
    level: 'Subir al nivel 60',
    segment: 'Segmento 6',
    helix: 'Desbloquear todos los nodos y entregar las teclas',
    bond: 'Afinidad 9 y juramento',
    owned: 'Solo personajes que ya tienes',
    weapons: 'Añadir por arma',
    refine: 'Refinamiento 5',
    weaponLevel: 'Subir al nivel 60',
    one: '1 copia',
    custom: 'Manual',
    scope: 'Se mejoran tanto las armas existentes como las nuevas.',
    xp: 'Si solo aumentas el refinamiento, las armas modificadas pierden la EXP acumulada en su nivel actual.',
  },
  ko: {
    level: '60레벨 달성',
    segment: '6돌파',
    helix: '모든 나선 노드와 키 해금',
    bond: '호감도 9 및 서약',
    owned: '보유 인형만 육성',
    weapons: '무기별 추가 수량',
    refine: '개조 5단계',
    weaponLevel: '60레벨 달성',
    one: '1개',
    custom: '직접 입력',
    scope: '보유 무기와 새 무기 모두 강화됩니다.',
    xp: '개조만 하면 변경된 무기의 현재 레벨 내 경험치가 초기화됩니다.',
  },
  ja: {
    level: 'レベル60に強化',
    segment: '6凸に強化',
    helix: '全ノードを解放しキーを付与',
    bond: '好感度9にして誓約',
    owned: '所持人形のみ育成',
    weapons: '各武器を追加',
    refine: '精錬レベル5',
    weaponLevel: 'レベル60に強化',
    one: '1本',
    custom: '指定',
    scope: '所持武器と新規武器の両方が対象です。',
    xp: '精錬のみの場合、変更する武器の現在レベルの経験値はリセットされます。',
  },
};

export function grantSummary(lang: Language, group: GrantGroup, opts: GrantOptions, copies: string, preserveExp = false) {
  const l = words[lang],
    w = grantText[lang];
  const lines: string[] = [];
  if (group === 'bulkDolls') {
    if (!opts.dolls && !opts.level && !opts.segment && !opts.helix && !opts.bond) return [];
    lines.push(l.dolls + ' · ' + (opts.dolls ? l.dollsHint : w.owned));
    for (const key of ['level', 'segment', 'helix', 'bond'] as const) if (opts[key]) lines.push(w[key]);
  } else {
    if (!opts.weapons && !opts.refine && !opts.weaponLevel) return [];
    lines.push(l.weapons);
    if (opts.weapons) lines.push(w.weapons + ' × ' + copies, l.addWeapons);
    if (opts.refine || opts.weaponLevel) lines.push(w.scope);
    if (opts.refine) lines.push(w.refine);
    if (opts.weaponLevel) lines.push(w.weaponLevel);
    if (!preserveExp && opts.refine && !opts.weaponLevel) lines.push(w.xp);
  }
  return lines;
}

function GrantCheck(p: {
  option: keyof GrantOptions;
  label: string;
  options: GrantOptions;
  change: (next: GrantOptions) => void;
}) {
  return (
    <label class="lo-checkbox" data-option={p.option}>
      <input
        type="checkbox"
        checked={p.options[p.option]}
        onChange={(e) => p.change({ ...p.options, [p.option]: e.currentTarget.checked })}
      />
      {p.label}
    </label>
  );
}

export function GrantControls(p: {
  language: Language;
  group: GrantGroup;
  showMaxWeapons?: boolean;
  options: GrantOptions;
  change: (next: GrantOptions) => void;
  copies: string;
  setCopies: (next: string) => void;
}) {
  const l = () => words[p.language],
    w = () => grantText[p.language];
  const [custom, setCustom] = createSignal(false);
  let input!: HTMLInputElement;
  function check(key: keyof GrantOptions, label: string) {
    return <GrantCheck option={key} label={label} options={p.options} change={p.change} />;
  }
  return (
    <section class="lo-grants">
      <Show
        when={p.group === 'bulkDolls'}
        fallback={
          <>
            <h3>
              <Crosshair size={16} />
              {l().weapons}
              <Show when={p.showMaxWeapons}>
                <button type="button" class="wl-fill wl-max-weapons" title={attachmentText(p.language, 'configOnly')}
                  onClick={() => p.change({...p.options, refine:true, weaponLevel:true})}>
                  <ChevronsUp size={14}/>{attachmentText(p.language, 'maxWeapons')}
                </button>
              </Show>
            </h3>
            {check('weapons', w().weapons)}
            <Show when={p.options.weapons}>
              <div class="lo-copy-row" role="group" aria-label={w().weapons}>
                <button
                  type="button"
                  aria-pressed={!custom() && p.copies === '1'}
                  onClick={() => {
                    setCustom(false);
                    p.setCopies('1');
                  }}
                >
                  {w().one}
                </button>
                <button
                  type="button"
                  aria-pressed={custom() || p.copies !== '1'}
                  onClick={() => {
                    setCustom(true);
                    input.focus();
                    input.select();
                  }}
                >
                  {w().custom}
                </button>
                <input
                  ref={input}
                  type="number"
                  min="1"
                  max={countLimits.bulkWeapons}
                  required
                  value={p.copies}
                  aria-label={w().weapons}
                  onFocus={() => setCustom(true)}
                  onInput={(e) => p.setCopies(e.currentTarget.value)}
                />
                <small>1–{countLimits.bulkWeapons}</small>
              </div>
              <p>{l().addWeapons}</p>
            </Show>
            <div class="lo-grant-pair">
              {check('refine', w().refine)}
              {check('weaponLevel', w().weaponLevel)}
            </div>
            <Show when={p.options.refine || p.options.weaponLevel}>
              <p>{w().scope}</p>
            </Show>
            <Show when={!p.showMaxWeapons && p.options.refine && !p.options.weaponLevel}>
              <p class="lo-warning">{w().xp}</p>
            </Show>
          </>
        }
      >
        <h3>
          <Users size={16} />
          {l().dolls}
        </h3>
        {check('dolls', l().dollsHint)}
        <Show when={!p.options.dolls}>
          <p>{w().owned}</p>
        </Show>
        <div class="lo-grant-pair">
          {check('level', w().level)}
          {check('segment', w().segment)}
        </div>
        {check('helix', w().helix)}
        {check('bond', w().bond)}
      </Show>
    </section>
  );
}

function Amount(p: {
  label: string;
  max: number;
  value: string;
  presets: number[];
  limit: string;
  change: (s: string) => void;
}) {
  return (
    <div class="lo-quick-amount">
      <label>
        <span>
          {p.label}
          <small>
            {p.limit} {p.max.toLocaleString()}
          </small>
        </span>
        <input
          type="number"
          min="1"
          max={p.max}
          step="1"
          value={p.value}
          aria-label={p.label}
          onInput={(e) => p.change(e.currentTarget.value)}
        />
      </label>
      <div>
        <For each={p.presets}>
          {(n) => (
            <button type="button" aria-pressed={p.value === String(n)} onClick={() => p.change(String(n))}>
              {n.toLocaleString()}
            </button>
          )}
        </For>
      </div>
    </div>
  );
}

const defaultMaterials = 9_999;

export default function QuickHome(p: Props) {
  const l = () => words[p.language];
  const [pick, setPick] = createSignal<QuickPick>(quickItems.draws[0]);
  const [amount, setAmount] = createSignal('1');
  const [copies, setCopies] = createSignal('1');
  const [options, setOptions] = createSignal(defaultGrant);
  const [parts, setParts] = createSignal<BatchParts>({parts:false, maxParts:false, ownedParts:false});
  const selected = () => p.items.get(Number(pick()));
  const isItem = () => typeof pick() === 'number';
  const includes = (key: QuickGrant) => pick() === key || (pick() === 'bundle' && key !== 'bulkHelix');
  const withMaterials = () => pick() === 'bulkItems' || (pick() === 'bundle' && options().materials);
  const steps = createMemo(() =>
    !p.loaded || (p.offlinePreview && !includes('bulkWeapons')) || (isItem() && !selected())
      ? []
      : planQuick(p.uid, pick(), Number(amount()), Number(copies()), options())
  );
  const upgradeOwned = () => parts().ownedParts && !!p.pendingParts;
  const addDolls = () => includes('bulkDolls') && options().dolls;
  const fitWeapons = () => parts().parts &&
    (options().weapons || !!p.ownedWeapons || (addDolls() && !!p.starterWeapons));
  // A parts-only plan can target the existing inventory without adding a weapon.
  const canReview = () => p.loaded && !p.busy && (steps().length > 0 ||
    (!!p.loadout && pick() === 'bulkWeapons' && !options().weapons && (fitWeapons() || upgradeOwned())));
  const action = () => shortcuts.find(([key]) => pick() === key);
  const title = () => (isItem() ? (selected() ? p.name(selected()!) : '—') : l()[action()![1]]);
  const stock = (id: number) => p.inventory?.get(id)?.toLocaleString() ?? '—';
  const groupName = (key: keyof typeof quickItems) =>
    key === 'resources' ? l().resources : categoryName(key, p.language);
  // Do not carry quantity or upgrade choices over to another account.
  createEffect(
    on([pick, () => p.uid], ([next]) => {
      setAmount(next === 'bundle' || next === 'bulkItems' ? String(defaultMaterials) : '1');
      setCopies('1');
      setParts({parts:next === 'bundle', maxParts:next === 'bundle', ownedParts:false});
      setOptions(defaultGrant);
    })
  );
  function review() {
    if (!canReview()) return;
    const lines: string[] = [];
    if (isItem()) lines.push(title() + '  #' + pick(), l().add + '  × ' + amount());
    if (pick() === 'bundle') lines.push(l().bundle);
    if (includes('bulkDolls')) lines.push(...grantSummary(p.language, 'bulkDolls', options(), copies()));
    if (withMaterials())
      lines.push(p.t('giveAllItems') + ' · ' + l().perItem + ' ' + amount(), p.t('giveAllCountItemsHint'));
    if (includes('bulkWeapons')) lines.push(...grantSummary(p.language, 'bulkWeapons', options(), copies(), !!p.loadout));
    if (includes('bulkSkins')) lines.push(p.t('giveAllWeaponSkins'));
    if (includes('bulkHelix')) lines.push(l().helices);
    const opts = options();
    const gear = p.loadout && includes('bulkWeapons') ? {
      addDolls:addDolls(),
      copies:opts.weapons ? Number(copies()) : 0, refine:opts.refine, weaponLevel:opts.weaponLevel,
      parts:fitWeapons(), maxParts:parts().maxParts, ownedParts:upgradeOwned(),
    } : undefined;
    p.review(steps(), lines.join('\n'), !isItem(), gear);
  }
  return (
    <>
      <section class="lo-library lo-quick-library">
        <div class="lo-quick-head">
          <h3>
            <Sparkles size={17} />
            {p.t('giveAllTitle')}
          </h3>
          <button onClick={p.openItems}>
            {l().overview}
            <ChevronRight size={15} />
          </button>
        </div>
        <div class="lo-quick-scroll">
          <div class="lo-shortcuts">
            <For each={shortcuts}>
              {([id, key, Icon]) => (
                <button data-action={id} aria-pressed={pick() === id} onClick={() => setPick(id)}>
                  <span>
                    <Icon size={20} />
                  </span>
                  {l()[key]}
                  <ChevronRight size={15} />
                </button>
              )}
            </For>
          </div>
          <For each={groups}>
            {([key, Icon]) => (
              <section class="lo-quick-group" data-group={key}>
                <h3>
                  <Icon size={16} />
                  {groupName(key)}
                </h3>
                <div>
                  <For each={quickItems[key]}>
                    {(id) => (
                      <Show when={p.items.get(id)}>
                        {(e) => (
                          <button
                            type="button"
                            data-item={id}
                            aria-pressed={pick() === id}
                            onClick={() => setPick(id)}
                            title={
                              p.name(e()) + ' · #' + id + (p.loaded ? ' · ' + l().owned + ' ' + stock(id) : '')
                            }
                          >
                            <span class="lo-art">{p.art(e())}</span>
                            <span>
                              <strong>{p.name(e())}</strong>
                              <small>{p.loaded ? '× ' + stock(id) : '#' + id}</small>
                            </span>
                            <Show when={pick() === id}>
                              <Check size={12} strokeWidth={3} />
                            </Show>
                          </button>
                        )}
                      </Show>
                    )}
                  </For>
                </div>
              </section>
            )}
          </For>
        </div>
      </section>
      <aside class="lo-detail lo-quick-detail">
        <div class="lo-hero">
          <div class="lo-hero-art">
            <Show when={selected()}>{(entry) => p.art(entry())}</Show>
            <Show when={action()} keyed>
              {([, , Icon]) => <Icon size={84} strokeWidth={1.4} />}
            </Show>
          </div>
          <div class="lo-hero-info">
            <small>{isItem() ? p.t('objects').toUpperCase() + ' / ' + pick() : 'GRIFFIN / ' + p.t('giveAllTitle')}</small>
            <h2>{title()}</h2>
            <Show when={isItem() && selected()?.names?.en && selected()?.names?.en !== title()}>
              <p>{selected()?.names?.en}</p>
            </Show>
            <Show when={p.loaded && isItem()}>
              <span>
                {l().owned} · {stock(Number(pick()))}
              </span>
            </Show>
          </div>
        </div>
        <div class="lo-edit">
          <Show when={includes('bulkDolls')}>
            <GrantControls
              group="bulkDolls"
              language={p.language}
              options={options()}
              change={setOptions}
              copies={copies()}
              setCopies={setCopies}
            />
          </Show>
          <Show when={isItem() || includes('bulkItems')}>
            <div class="lo-quick-note">
              <Show when={pick() === 'bundle'}>
                <div class="lo-grants">
                  <GrantCheck option="materials" label={l().issueItems} options={options()} change={setOptions} />
                </div>
              </Show>
              <Show when={isItem() || withMaterials()}>
                <Amount
                  label={isItem() ? l().add : pick() === 'bundle' ? l().perItem : l().items + ' · ' + l().perItem}
                  max={isItem() ? countLimits.items! : countLimits.bulkItems!}
                  limit={l().limit}
                  presets={isItem() ? [1, 10, 100, 1000, 10000] : [1, 100, 1000, defaultMaterials]}
                  value={amount()}
                  change={setAmount}
                />
                <Show when={!isItem()}>
                  <p>{p.t('giveAllCountItemsHint')}</p>
                </Show>
              </Show>
            </div>
          </Show>
          <Show when={includes('bulkWeapons')}>
            <GrantControls
              group="bulkWeapons"
              showMaxWeapons={!!p.loadout}
              language={p.language}
              options={options()}
              change={setOptions}
              copies={copies()}
              setCopies={setCopies}
            />
            {p.loadout?.({
              get addDolls() { return addDolls(); },
              get options() { return options(); }, get copies() { return copies(); },
              get selection() { return parts(); }, change:setParts,
            })}
          </Show>
          <Show when={includes('bulkSkins')}>
            <h3>
              <Paintbrush size={16} />
              {p.t('giveAllWeaponSkins')}
            </h3>
          </Show>
          <Show when={includes('bulkHelix')}>
            <h3>
              <Layers size={16} />
              {l().helices}
            </h3>
          </Show>
          <Show when={!isItem()}>
            <p class="lo-warning">
              <CircleAlert size={16} />
              {p.warning}
            </p>
          </Show>
        </div>
        <footer>
          <button class="lo-apply" disabled={!canReview()} onClick={review}>
            {p.loaded ? p.preview : p.loadFirst}
            <ArrowRight size={16} />
          </button>
        </footer>
      </aside>
    </>
  );
}
