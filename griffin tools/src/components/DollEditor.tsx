import { For, Show, createSignal, type JSX } from 'solid-js';
import { Check, ChevronsUp, Heart, Layers, Shirt, TrendingUp, Zap } from 'lucide-solid';
import type { Language } from '../i18n';
import type { CatalogEntry } from './localCatalog';
import { OutfitTags } from './EquipmentInfo';
import DollRewards, { MaxButton, rewardText } from './DollRewards';
import { fullTraining, type DollDraft, type DollOptions } from './localOpsModel';

const words = {
  zh: {
    min: '最低',
    max: '最高',
    custom: '自定义',
    grade: '锥',
    select: '全选',
    none: '取消全选',
    keep: '保持',
    unlock: '解锁全部节点',
    units: '把',
  },
  en: {
    min: 'Min',
    max: 'Max',
    custom: 'Custom',
    grade: '',
    select: 'Select all',
    none: 'Clear',
    keep: 'Keep',
    unlock: 'Unlock all nodes',
    units: '',
  },
  es: {
    min: 'Mín.',
    max: 'Máx.',
    custom: 'Manual',
    grade: '',
    select: 'Marcar todo',
    none: 'Desmarcar',
    keep: 'Conservar',
    unlock: 'Desbloquear todos los nodos',
    units: '',
  },
  ko: {
    min: '최저',
    max: '최고',
    custom: '직접 입력',
    grade: '',
    select: '모두 선택',
    none: '해제',
    keep: '유지',
    unlock: '모든 노드 해금',
    units: '',
  },
  ja: {
    min: '最低',
    max: '最高',
    custom: '指定',
    grade: '凸',
    select: '全選択',
    none: '全解除',
    keep: '維持',
    unlock: '全ノードを解放',
    units: '本',
  },
};

export function PresetNumber(p: {
  language: Language;
  label: string;
  value: string;
  max: number;
  weapon?: boolean;
  change: (s: string) => void;
}) {
  const w = () => words[p.language];
  const high = () => (p.weapon ? '5' : '60');
  const [editing, setCustom] = createSignal(false);
  const custom = () => editing() || (p.value !== '1' && p.value !== high());
  let input!: HTMLInputElement;
  const preset = (v: string) => {
    setCustom(false);
    p.change(v);
  };
  return (
    <div class="lo-presets" role="group" aria-label={p.label}>
      <button aria-pressed={!custom() && p.value === '1'} onClick={() => preset('1')}>
        {p.weapon ? '1 ' + w().units : w().min + ' 1'}
      </button>
      <button aria-pressed={!custom() && p.value === high()} onClick={() => preset(high())}>
        {p.weapon ? '5 ' + w().units : w().max + ' 60'}
      </button>
      <button
        aria-pressed={custom()}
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
        aria-label={p.label}
        type="number"
        min="1"
        max={p.max}
        required
        value={p.value}
        onFocus={() => setCustom(true)}
        onBlur={() => setCustom(false)}
        onInput={(e) => p.change(e.currentTarget.value)}
      />
    </div>
  );
}

export default function DollEditor(p: {
  loadout?: JSX.Element;
  language: Language;
  options: DollOptions;
  hasGun: boolean;
  draft: DollDraft;
  update: (patch: Partial<DollDraft>) => void;
  text: {
    bond: string;
    helix: string;
    keep: string;
    related: string;
    owned: string;
    oneHelix: string;
    vow: string;
  };
  level: string;
  segment: string;
  warning: string;
  costumes: CatalogEntry[];
  owned: (id: number) => boolean;
  name: (entry: CatalogEntry) => string;
  art: (entry: CatalogEntry) => JSX.Element;
}) {
  const w = () => words[p.language];
  const missing = () => p.costumes.filter((c) => !p.owned(c.id));
  const all = () => missing().length > 0 && missing().every((e) => p.draft.skins.includes(e.id));
  function toggle(id: number) {
    if (p.owned(id)) return;
    const ids = p.draft.skins;
    p.update({ skins: ids.includes(id) ? ids.filter((s) => s !== id) : [...ids, id] });
  }
  const compact = (s: string) => s.split(/[（(]/)[0].trim();
  const training = () => rewardText[p.language].training;
  const trained = () =>
    p.draft.level === '60' &&
    p.draft.segment === '6' &&
    p.draft.changeBond &&
    p.draft.bond === '9' &&
    p.draft.helix;
  return (
    <div class="lo-doll-scroll" tabindex="0">
      <section class="lo-progress">
        <h3>
          <TrendingUp size={17} />
          {training()}
          <MaxButton
            language={p.language}
            section={training()}
            done={trained()}
            apply={() => p.update(fullTraining)}
          />
        </h3>
        <div class="lo-setting">
          <span title={p.level}>
            <ChevronsUp size={15} />
            {compact(p.level)}
          </span>
          <PresetNumber
            language={p.language}
            label={p.level}
            max={60}
            value={p.draft.level}
            change={(level) => p.update({ level })}
          />
        </div>
        <div class="lo-setting">
          <span title={p.segment}>
            <Layers size={15} />
            {compact(p.segment)}
          </span>
          <div class="lo-rank">
            <Show when={p.hasGun}>
              <button
                aria-label={p.text.keep}
                title={p.text.keep}
                aria-pressed={p.draft.segment === ''}
                onClick={() => p.update({ segment: '' })}
              >
                {w().keep}
              </button>
            </Show>
            <div class="lo-grades" role="group" aria-label={p.segment}>
              <For each={[0, 1, 2, 3, 4, 5, 6]}>
                {(n) => (
                  <button
                    aria-label={n + w().grade}
                    aria-pressed={p.draft.segment === String(n)}
                    classList={{ 'lo-lit': p.draft.segment !== '' && Number(p.draft.segment) >= n }}
                    onClick={() => p.update({ segment: String(n) })}
                  >
                    {n}
                    <i />
                  </button>
                )}
              </For>
            </div>
          </div>
        </div>
        <div class="lo-setting lo-bond-row" title={p.warning + ' ' + p.text.vow}>
          <span>
            <Heart size={15} />
            {p.text.bond}
          </span>
          <div class="lo-rank">
            <button
              aria-label={p.text.bond + ' · ' + w().keep}
              aria-pressed={!p.draft.changeBond}
              onClick={() => p.update({ changeBond: false })}
            >
              {w().keep}
            </button>
            <div class="lo-grades" role="group" aria-label={p.text.bond}>
              <For each={[1, 2, 3, 4, 5, 6, 7, 8, 9]}>
                {(n) => (
                  <button
                    aria-pressed={p.draft.changeBond && p.draft.bond === String(n)}
                    classList={{ 'lo-lit': p.draft.changeBond && Number(p.draft.bond) >= n }}
                    onClick={() => p.update({ changeBond: true, bond: String(n) })}
                  >
                    {n}
                    <i />
                  </button>
                )}
              </For>
            </div>
          </div>
        </div>
        <div class="lo-setting" title={p.text.oneHelix}>
          <span>
            <Zap size={15} />
            {p.text.helix}
          </span>
          <label class="lo-checkbox">
            <input
              type="checkbox"
              checked={p.draft.helix}
              onChange={(e) => p.update({ helix: e.currentTarget.checked })}
            />
            {w().unlock}
          </label>
        </div>
        <Show when={p.draft.changeBond && p.draft.bond === '9'}>
          <p class="lo-vow">
            <Heart size={14} />
            {p.text.vow}
          </p>
        </Show>
      </section>
      <Show when={p.costumes.length}>
        <section class="lo-related" classList={{ 'lo-one-look': p.costumes.length === 1 }}>
          <h3>
            <Shirt size={14} />
            {p.text.related}{' '}
            <code>
              {p.draft.skins.length} / {missing().length}
            </code>
            <button
              disabled={!missing().length}
              onClick={() => p.update({ skins: all() ? [] : missing().map((c) => c.id) })}
            >
              {all() ? w().none : w().select}
            </button>
          </h3>
          <div>
            <For each={p.costumes}>
              {(c) => (
                <button
                  title={p.name(c) + ' · #' + c.id}
                  aria-pressed={p.draft.skins.includes(c.id)}
                  disabled={p.owned(c.id)}
                  onClick={() => toggle(c.id)}
                >
                  <span class="lo-art lo-portrait">
                    {p.art(c)}
                    <Show when={p.owned(c.id)}>
                      <b>{p.text.owned}</b>
                    </Show>
                    <Show when={p.draft.skins.includes(c.id)}>
                      <i>
                        <Check size={13} />
                      </i>
                    </Show>
                  </span>
                  <span class="lo-look-name">{p.name(c)}</span>
                  <OutfitTags id={c.id} language={p.language} compact />
                </button>
              )}
            </For>
          </div>
        </section>
      </Show>
      <DollRewards
        loadout={p.loadout}
        language={p.language}
        options={p.options}
        draft={p.draft}
        update={p.update}
        name={p.name}
        art={p.art}
      />
    </div>
  );
}
