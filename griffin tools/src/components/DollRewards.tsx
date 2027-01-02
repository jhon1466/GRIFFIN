import { For, Show, createMemo, type JSX } from 'solid-js';
import {
  Award,
  Badge,
  Box,
  Check,
  ChevronDown,
  ChevronsUp,
  Contact,
  Crosshair,
  Gift,
  Heart,
  KeyRound,
  Paintbrush,
  ScanFace,
  Sofa,
  Trophy,
  UserRound,
  Wrench,
} from 'lucide-solid';
import type { CatalogEntry } from './localCatalog';
import type { Language } from '../i18n';
import { catalogLabel } from './catalogLabels';
import { fullSignature, selectRewards, type DollDraft, type DollOptions, type Reward } from './localOpsModel';

export const rewardText = {
  zh: {
    signature: '专属武器',
    issue: '发放',
    tier: '金',
    newWeapon: '新增 1 把',
    extras: '关联物品',
    qty: '数量',
    training: '人形培养',
    max: '一键拉满',
    done: '已拉满',
    clear: '取消全选',
    allHint: '全选可发放物品，保留已填数量，其余每项 1 份',
    core: '心智存档与改造',
    avatar: '人形头像',
    frame: '头像框',
    title: '人形称号',
    card: '名片背景',
    furniture: '家具与装饰',
    gift: '礼包与补给',
    key: '共键、契合键与跃键',
    souvenir: '纪念物品',
    skin: '武器涂装',
    attachment: '配件涂装',
    partial: '专武已发放，请先核对库存中的等级和精炼等级，避免重复发放。',
    uncertain: '未能唯一确认新增武器，已停止强化。',
    owned: '已持有',
  },
  en: {
    signature: 'Signature weapon',
    issue: 'Grant',
    tier: 'V',
    newWeapon: '1 new copy',
    extras: 'Related items',
    qty: 'Quantity',
    training: 'Doll training',
    max: 'Max out',
    done: 'Maxed',
    clear: 'Deselect all',
    allHint: 'Select all available items. Keep quantities and default to 1.',
    core: 'Cores & upgrades',
    avatar: 'Avatars',
    frame: 'Frames',
    title: 'Titles',
    card: 'Name cards',
    furniture: 'Furniture & décor',
    gift: 'Packs & supplies',
    key: 'Keys',
    souvenir: 'Mementos',
    skin: 'Weapon skins',
    attachment: 'Attachment skins',
    partial: 'Weapon granted. Check its tier before trying again.',
    uncertain: 'Could not identify the new copy.',
    owned: 'Owned',
  },
  es: {
    signature: 'Arma exclusiva',
    issue: 'Entregar',
    tier: 'V',
    newWeapon: '1 copia nueva',
    extras: 'Objetos relacionados',
    qty: 'Cantidad',
    training: 'Entrenamiento',
    max: 'Al máximo',
    done: 'Máximo',
    clear: 'Desmarcar todo',
    allHint: 'Selecciona todos los objetos disponibles. Conserva las cantidades ya indicadas y asigna una unidad al resto.',
    core: 'Archivos neurales y mejoras',
    avatar: 'Avatares',
    frame: 'Marcos de avatar',
    title: 'Títulos',
    card: 'Fondos de tarjeta',
    furniture: 'Muebles y decoración',
    gift: 'Paquetes y suministros',
    key: 'Teclas de hélice',
    souvenir: 'Recuerdos',
    skin: 'Aspectos de armas',
    attachment: 'Aspectos de accesorios',
    partial: 'Arma entregada. Revisa su nivel y refinamiento en el inventario antes de volver a entregarla.',
    uncertain: 'Se detuvo la mejora porque no se pudo identificar la copia nueva.',
    owned: 'En posesión',
  },
  ko: {
    signature: '전용 무기',
    issue: '지급',
    tier: 'V',
    newWeapon: '1개 추가',
    extras: '관련 아이템',
    qty: '수량',
    training: '인형 육성',
    max: '최대 설정',
    done: '최대',
    clear: '모두 해제',
    allHint: '사용 가능한 아이템을 모두 선택합니다. 기존 수량을 유지하며 기본값은 1입니다.',
    core: '코어 및 강화',
    avatar: '프로필 사진',
    frame: '테두리',
    title: '칭호',
    card: '명함',
    furniture: '가구 및 장식',
    gift: '패키지 및 보급',
    key: '키',
    souvenir: '기념품',
    skin: '무기 스킨',
    attachment: '부착물 스킨',
    partial: '무기를 지급했습니다. 재시도 전에 개조 단계를 확인하세요.',
    uncertain: '새로 지급된 무기를 확인할 수 없습니다.',
    owned: '보유',
  },
  ja: {
    signature: '専用武器',
    issue: '付与',
    tier: 'V',
    newWeapon: '新規 1 本',
    extras: '関連アイテム',
    qty: '数量',
    training: '人形育成',
    max: '一括最大化',
    done: '最大',
    clear: '全解除',
    allHint: '付与可能な全アイテムを選択。設定済みの数量は保持し、他は1個ずつ。',
    core: 'コア・改造',
    avatar: 'アイコン',
    frame: 'フレーム',
    title: '称号',
    card: '名刺背景',
    furniture: '家具・装飾',
    gift: 'ギフト・補給',
    key: 'キー',
    souvenir: '記念品',
    skin: '武器スキン',
    attachment: 'アタッチメントスキン',
    partial: '武器は付与済みです。ランクを確認してください。',
    uncertain: '付与した武器を特定できないため、ランク変更を中止しました。',
    owned: '所持',
  },
};

const groups: Record<string, typeof Box> = {
  avatar: UserRound,
  frame: ScanFace,
  title: Award,
  card: Contact,
  skin: Paintbrush,
  attachment: Wrench,
  gift: Gift,
  furniture: Sofa,
  core: Badge,
  key: KeyRound,
  souvenir: Heart,
};
export function groupName(language: Language, key: string) {
  return Object.hasOwn(groups, key) ? rewardText[language][key as keyof typeof rewardText.zh] : catalogLabel(key, language);
}

export function MaxButton(p: {
  language: Language;
  section: string;
  done: boolean;
  apply: () => void;
  clear?: () => void;
  hint?: string;
  disabled?: boolean;
}) {
  const text = () => rewardText[p.language];
  const label = () => (p.done ? (p.clear ? text().clear : text().done) : text().max);
  return (
    <button
      type="button"
      class="lo-max"
      classList={{ 'lo-complete': p.done }}
      title={p.done ? label() : p.hint}
      aria-label={p.section + ' · ' + label()}
      disabled={p.disabled || (p.done && !p.clear)}
      onClick={() => (p.done ? p.clear?.() : p.apply())}
    >
      <Show when={p.done} fallback={<ChevronsUp size={16} />}>
        <Check size={15} />
      </Show>
      {label()}
    </button>
  );
}

export default function DollRewards(p: {
  loadout?: JSX.Element;
  language: Language;
  draft: DollDraft;
  options: DollOptions;
  update: (patch: Partial<DollDraft>) => void;
  name: (entry: CatalogEntry) => string;
  art: (entry: CatalogEntry) => JSX.Element;
}) {
  const text = () => rewardText[p.language];
  const selected = (id: number) => p.draft.rewards[id] !== undefined;
  function amount(id: number, value?: string) {
    const rewards = { ...p.draft.rewards };
    if (value === undefined) delete rewards[id];
    else rewards[id] = value;
    p.update({ rewards });
  }

  const singles = createMemo(() => p.options.groups.filter((g) => g.rows.length === 1));
  const multiples = createMemo(() => p.options.groups.filter((g) => g.rows.length > 1));
  const available = createMemo(() =>
    p.options.groups.reduce((n, g) => n + g.rows.filter((row) => !row.owned).length, 0)
  );
  const chosen = () => Object.keys(p.draft.rewards).length;
  const maxed = () => p.draft.tier === fullSignature.tier && p.draft.weaponLevel === fullSignature.weaponLevel;

  function item(row: Reward, key: string, showType = false) {
    const { entry, max, owned } = row;
    const id = entry.id;
    const Icon = groups[key] ?? Trophy;
    return (
      <div class="lo-reward" classList={{ 'lo-selected': selected(id), 'lo-owned': owned }}>
        <label title={p.name(entry) + ' · #' + id}>
          <input
            type="checkbox"
            aria-label={p.name(entry)}
            checked={selected(id)}
            disabled={owned}
            onChange={(e) => amount(id, e.currentTarget.checked ? '1' : undefined)}
          />
          <span class="lo-reward-icon">
            <Show when={entry.image} fallback={<Icon size={19} />}>
              {p.art(entry)}
            </Show>
          </span>
          <span class="lo-item-info">
            {p.name(entry)}
            <small>
              <Show when={showType}>
                <span>{groupName(p.language, key)}</span>
              </Show>
              #{id}
            </small>
          </span>
        </label>
        <Show when={!owned} fallback={<small>{text().owned}</small>}>
          <Show when={max > 1} fallback={<small>× 1</small>}>
            <input
              type="number"
              min="1"
              max={max}
              required
              aria-label={p.name(entry) + ' · ' + text().qty}
              title={text().qty + ' (1–' + max.toLocaleString() + ')'}
              value={p.draft.rewards[id] ?? '1'}
              onInput={(e) => amount(id, e.currentTarget.value)}
            />
          </Show>
        </Show>
      </div>
    );
  }

  return (
    <>
      <Show when={p.options.signature}>
        {(weapon) => (
          <section class="lo-signature">
            <h3>
              <Crosshair size={17} />
              {text().signature}
              <MaxButton
                language={p.language}
                section={text().signature}
                done={maxed()}
                hint={text().newWeapon + ' · Lv. 60 · ' + text().tier + '5'}
                apply={() => p.update(fullSignature)}
              />
            </h3>
            <div class="lo-weapon-caption">
              <span>
                <Show when={weapon().image} fallback={<Crosshair size={21} />}>
                  {p.art(weapon())}
                </Show>
              </span>
              <div>
                <b>{p.name(weapon())}</b>
                <code>#{weapon().id}</code>
              </div>
              <Show when={p.draft.tier}>
                <small>
                  {text().newWeapon}{' '}
                  <span>
                    Lv. {p.draft.weaponLevel} · {text().tier}
                    {p.draft.tier}
                  </span>
                </small>
              </Show>
            </div>
            <div class="lo-grades lo-tier" role="group" aria-label={text().signature}>
              <label class="lo-checkbox">
                <input
                  type="checkbox"
                  checked={p.draft.tier > 0}
                  aria-label={text().issue + ' · ' + text().signature}
                  onChange={(e) => p.update({ tier: e.currentTarget.checked ? 1 : 0, weaponLevel: 1 })}
                />
                {text().issue}
              </label>
              <For each={[1, 2, 3, 4, 5]}>
                {(n) => (
                  <button
                    aria-pressed={p.draft.tier === n}
                    classList={{ 'lo-lit': n <= p.draft.tier }}
                    disabled={!p.draft.tier}
                    title={text().newWeapon + ' · Lv. 1 · ' + text().tier + n}
                    onClick={() => p.update({ tier: n, weaponLevel: 1 })}
                  >
                    {text().tier}
                    {n}
                    <i />
                  </button>
                )}
              </For>
            </div>
          </section>
        )}
      </Show>
      {p.loadout}
      <Show when={p.options.groups.length}>
        <section class="lo-rewards">
          <h3>
            <Box size={17} />
            {text().extras}
            <code>
              {chosen()} / {available()}
            </code>
            <MaxButton
              language={p.language}
              section={text().extras}
              hint={text().allHint}
              disabled={!available()}
              done={!!available() && chosen() === available()}
              apply={() => p.update({ rewards: selectRewards(p.options, p.draft.rewards) })}
              clear={() => p.update({ rewards: {} })}
            />
          </h3>
          <Show when={singles().length}>
            <div class="lo-reward-grid lo-singles">
              <For each={singles()}>{(group) => item(group.rows[0], group.key, true)}</For>
            </div>
          </Show>
          <For each={multiples()}>
            {(group) => {
              const Icon = groups[group.key] ?? Trophy;
              const count = () => group.rows.filter((row) => selected(row.entry.id)).length;
              return (
                <details class="lo-group" data-group={group.key}>
                  <summary>
                    <Icon size={16} />
                    {groupName(p.language, group.key)}
                    <span classList={{ 'lo-count': !!count() }}>
                      {count() ? count() + ' / ' : ''}
                      {group.rows.length}
                    </span>
                    <ChevronDown size={15} />
                  </summary>
                  <div class="lo-reward-grid">
                    <For each={group.rows}>{(row) => item(row, group.key)}</For>
                  </div>
                </details>
              );
            }}
          </For>
        </section>
      </Show>
    </>
  );
}
