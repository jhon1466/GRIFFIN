import { For, Show, type JSX } from 'solid-js';
import { Check, ImageOff, Paintbrush, UserRound } from 'lucide-solid';
import type { Language } from '../i18n';
import type { CatalogEntry } from './localCatalog';
import { directoryText, FilterRow, Options, Trait } from './CatalogFilters';
import { catalogLabel } from './catalogLabels';
import {
  skinKinds,
  skinRoutes,
  skinThemes,
  skinOwners,
  types,
  weaponSkins,
  type SkinChoice,
} from './localEquipment';

export const skinText = {
  zh: {
    kind: '涂装',
    theme: '系列',
    quality: '品质',
    missing: '暂无配图',
    search: '搜索涂装、编号、武器或人形',
    info: '涂装资料',
    weapon: '关联武器',
  },
  en: {
    kind: 'Skin',
    theme: 'Series',
    quality: 'Quality',
    missing: 'No artwork',
    search: 'Skin, ID, weapon or doll',
    info: 'Skin details',
    weapon: 'Weapon',
  },
  es: {
    kind: 'Aspecto',
    theme: 'Serie',
    quality: 'Calidad',
    missing: 'Sin imagen',
    search: 'Aspecto, ID, arma o personaje',
    info: 'Detalles del aspecto',
    weapon: 'Arma',
  },
  ko: {
    kind: '스킨',
    theme: '시리즈',
    quality: '품질',
    missing: '이미지 없음',
    search: '스킨, ID, 무기 또는 인형 검색',
    info: '스킨 상세',
    weapon: '무기',
  },
  ja: {
    kind: '塗装',
    theme: 'シリーズ',
    quality: '品質',
    missing: '画像なし',
    search: '塗装、ID、武器、人形を検索',
    info: '塗装の詳細',
    weapon: '関連武器',
  },
};
type Local = { language: Language };
export function SkinFilters(p: Local & { choices: SkinChoice; change: (value: SkinChoice) => void; toolbar: boolean }) {
  const l = () => skinText[p.language],
    common = () => directoryText[p.language];
  function group(key: keyof SkinChoice, values: readonly string[]) {
    const label = () => (key === 'type' ? common().arm : key === 'route' ? common().route : l()[key]);
    return (
      <Options
        language={p.language}
        label={label()}
        color={key}
        values={values}
        icons={key === 'type'}
        value={p.choices[key]}
        word={(value) => catalogLabel(value, p.language)}
        set={(value) => p.change({ ...p.choices, [key]: value })}
      />
    );
  }
  if (p.toolbar) {
    return (
      <FilterRow language={p.language} label={common().filters}>
        {group('quality', ['5', '4', '3'])}
        {group('kind', skinKinds)}
        {group('theme', skinThemes)}
      </FilterRow>
    );
  }
  return (
    <div class="lo-catalog-filters lo-skin-filters" lang={p.language}>
      <FilterRow language={p.language} label={common().arm}>
        {group('type', types)}
      </FilterRow>
      <FilterRow language={p.language} label={common().route}>
        {group('route', skinRoutes)}
      </FilterRow>
    </div>
  );
}

export function MissingSkin(p: Local) {
  return (
    <span class="lo-placeholder">
      <ImageOff size={23} />
      {skinText[p.language].missing}
    </span>
  );
}

type Skin = Local & { entry: CatalogEntry; doll: (id: number) => string };
const skinPrefixes = [
  '涂装·', '危区涂装·',
  'Skin - ', 'Darkov Skin - ',
  'Aspecto - ', 'Aspecto: ', 'Aspecto de Darkov - ',
  'スキン・', '危険区域スキン・',
  '스킨 · 탐사 · ', '스킨 · ',
];

export function skinName(name: string) {
  const prefix = skinPrefixes.find((part) => name.startsWith(part));
  return prefix ? name.slice(prefix.length) : name;
}

export function SkinCard(
  p: Skin & { name: string; held: string; selected: boolean; pick: () => void; children: JSX.Element }
) {
  const row = () => weaponSkins.get(p.entry.id);
  const label = (v: string) => catalogLabel(v, p.language);
  const title = () =>
    [p.name, '#' + p.entry.id, ...skinOwners(p.entry).map(p.doll), ...(row()?.routes.map(label) ?? [])].join(
      ' · '
    );
  return (
    <button
      class="lo-tile lo-weapon-tile lo-skin-tile"
      type="button"
      aria-pressed={p.selected}
      onClick={p.pick}
      title={title()}
    >
      <span class="lo-art">{p.children}</span>
      <Show when={p.held}>
        <span class="lo-have">
          <Check size={11} />
          {p.held}
        </span>
      </Show>
      <code class="lo-id">#{p.entry.id}</code>
      <span class="lo-weapon-name">
        <strong>{skinName(p.name)}</strong>
        <Show when={row()}>
          {(s) => (
            <b class="lo-skin-kind" data-tone={s().quality}>
              {label(s().kind)}
            </b>
          )}
        </Show>
      </span>
      <Show when={row()}>
        {(s) => (
          <span class="lo-weapon-stats">
            <Trait value={s().type} label={label(s().type)} />
            <span>{label(s().routes[0])}</span>
          </span>
        )}
      </Show>
    </button>
  );
}

export function SkinInfo(p: Skin & { weapon?: string; portrait: (id: number) => JSX.Element }) {
  const l = () => skinText[p.language],
    common = () => directoryText[p.language];
  const label = (v: string) => catalogLabel(v, p.language);
  const owners = () => skinOwners(p.entry);
  return (
    <div class="lo-outfit-info lo-skin-info">
      <Show when={weaponSkins.get(p.entry.id)}>
        {(s) => (
          <>
            <h3>
              <Paintbrush size={17} />
              {l().info}
            </h3>
            <div class="lo-outfit-tags">
              <b data-tone={s().quality}>
                {l().quality} {s().quality}
              </b>
              <b>{label(s().kind)}</b>
              <b>
                <Trait value={s().type} label={label(s().type)} />
              </b>
            </div>
            <dl>
              <div>
                <dt>{l().theme}</dt>
                <dd>{label(s().theme)}</dd>
              </div>
              <div>
                <dt>{common().route}</dt>
                <dd>{s().routes.map(label).join(' · ')}</dd>
              </div>
              <Show when={p.entry.weaponId}>
                <div>
                  <dt>{l().weapon}</dt>
                  <dd>
                    {p.weapon}
                    <small>#{p.entry.weaponId}</small>
                  </dd>
                </div>
              </Show>
            </dl>
          </>
        )}
      </Show>
      <Show when={owners().length}>
        <h3>
          <UserRound size={17} />
          {common().owner}
        </h3>
        <div class="lo-weapon-owners">
          <For each={owners()}>
            {(id) => (
              <div class="lo-owner">
                <span class="lo-art lo-portrait">{p.portrait(id)}</span>
                <span>
                  {p.doll(id)}
                  <code>#{id}</code>
                </span>
              </div>
            )}
          </For>
        </div>
      </Show>
    </div>
  );
}
