import { For, Show, type JSX } from 'solid-js';
import { Check, Shirt, UserRound } from 'lucide-solid';
import type { Language } from '../i18n';
import type { CatalogEntry } from './localCatalog';
import { directoryText, type DateVisibility } from './CatalogFilters';
import { OutfitTags } from './EquipmentInfo';
import { outfits, outfitGroups } from './localEquipment';
import { firstAppearance, regions, type Region } from './localRoster';
import { catalogLabel } from './catalogLabels';
import { offerLabel, referencePrice } from './outfitText';
import '../styles/wardrobe.css';

const text = {
  zh: {
    cn: '国服',
    en: '国际服',
    shop: '商城记录',
    notice: '开放公告',
    draw: '新装采购',
    event: '获取记录',
    debut: '随人形',
    preview: '预告',
    price: '国服标价',
    usd: '国际服标价',
    credits: '信用币',
    details: '衣装资料',
    unknown: '未收录',
  },
  en: {
    cn: 'CN',
    en: 'Global',
    shop: 'Shop record',
    notice: 'Notice',
    draw: 'Outfit draw',
    event: 'Availability',
    debut: 'Doll debut',
    preview: 'Preview',
    price: 'CN list',
    usd: 'Global list',
    credits: 'Credits',
    details: 'Outfit details',
    unknown: 'Unknown',
  },
  es: {
    cn: 'CN',
    en: 'Global',
    shop: 'Tienda',
    notice: 'Anuncio',
    draw: 'Adquisición de atuendos',
    event: 'Disponibilidad',
    debut: 'Con el personaje',
    preview: 'Avance',
    price: 'Precio CN',
    usd: 'Precio global',
    credits: 'Ficha de Crédito',
    details: 'Detalles del atuendo',
    unknown: 'Sin datos',
  },
  ko: {
    cn: '중국',
    en: '글로벌',
    shop: '상점 기록',
    notice: '공지',
    draw: '의상 모집',
    event: '획득 기간',
    debut: '인형 첫 등장',
    preview: '예고',
    price: '중국 정가',
    usd: '글로벌 정가',
    credits: '크레딧',
    details: '의상 상세',
    unknown: '미상',
  },
  ja: {
    cn: '中国版',
    en: '世界版',
    shop: 'ショップ記録',
    notice: '開催告知',
    draw: '衣装調達',
    event: '入手記録',
    debut: '人形登場',
    preview: '予告',
    price: '中国版価格',
    usd: '世界版価格',
    credits: 'クレジット',
    details: '衣装情報',
    unknown: '未収録',
  },
};

function release(entry: CatalogEntry, region: Region) {
  const row = outfits.get(entry.id);
  // Training suits can also have GM's default flag. Only use actual debut outfits.
  if (row?.kind === '默认衣装' && entry.gunId) {
    const first = firstAppearance[region].get(entry.gunId);
    return { day: first?.start.slice(0, 10), debut: true, preview: first?.preview };
  }
  return { day: row?.[region], source: region === 'cn' ? row?.cnSource : undefined };
}

export function byRelease(region: Region) {
  return (a: CatalogEntry, b: CatalogEntry) => {
    const x = release(a, region),
      y = release(b, region);
    const rank = (r: ReturnType<typeof release>) => (!r.day ? 2 : r.preview ? 1 : 0);
    return (
      rank(x) - rank(y) ||
      (y.day ?? '').localeCompare(x.day ?? '') ||
      Number(outfits.has(b.id)) - Number(outfits.has(a.id)) ||
      b.id - a.id
    );
  };
}

type Info = { entry: CatalogEntry; language: Language; dates: DateVisibility; owner?: string };
function OutfitDates(p: Info & { details?: boolean }) {
  const l = () => text[p.language];
  function record(region: Region) {
    const { day, source, debut, preview } = release(p.entry, region);
    const label = debut
      ? preview
        ? l().preview
        : l().debut
      : source === 'shop'
        ? l().shop
        : source === 'notice'
          ? l().notice
          : source === 'draw'
            ? l().draw
            : l().event;
    return { day, label, preview };
  }
  return (
    <For each={regions}>
      {(region) => {
        const date = () => record(region);
        return (
          <Show when={p.dates[region]}>
            <span class="lo-outfit-date" title={date().day ? date().label : l().unknown}>
              <span>{l()[region]}</span>
              <Show when={date().day && (p.details || date().preview)}>
                <small>{date().label}</small>
              </Show>
              <time>{date().day ?? l().unknown}</time>
            </span>
          </Show>
        );
      }}
    </For>
  );
}

export function OutfitCard(
  p: Info & { name: string; held: string; selected: boolean; pick: () => void; children: JSX.Element }
) {
  const row = () => outfits.get(p.entry.id);
  const offer = () => offerLabel(p.entry.id, p.language);
  const feature = () => row()?.tags.find((t) => outfitGroups.cut.includes(t)) ?? row()?.tags[0];
  return (
    <button
      type="button"
      class="lo-tile lo-look-tile"
      aria-pressed={p.selected}
      onClick={p.pick}
      title={[p.name, p.owner, '#' + p.entry.id, offer().method, offer().price, offer().estimated && referencePrice[p.language]].filter(Boolean).join(' · ')}
    >
      <span class="lo-art">
        {p.children}
        <span class="lo-outfit-features">
          <Show when={feature()}>{(tag) => <b>{catalogLabel(tag(), p.language)}</b>}</Show>
          <Show when={row()}>
            {(item) => (
              <b data-tier={item().grade}>
                T{item().grade} · {catalogLabel(item().kind, p.language)}
              </b>
            )}
          </Show>
        </span>
      </span>
      <Show when={p.held}>
        <span class="lo-have">
          <Check size={11} />
          {p.held}
        </span>
      </Show>
      <code class="lo-id">#{p.entry.id}</code>
      <span class="lo-outfit-caption">
        <strong>{p.name}</strong>
        <b data-tier={row()?.grade} classList={{ 'lo-price-pair': !!offer().price }}>{offer().price || offer().method}</b>
        <span>{p.owner ?? text[p.language].unknown}</span>
        <Show when={offer().price}>
          <span>{offer().method}</span>
        </Show>
      </span>
      <OutfitDates entry={p.entry} language={p.language} dates={p.dates} />
    </button>
  );
}

export function OutfitInfo(p: Info & { portrait: JSX.Element }) {
  const offer = () => offerLabel(p.entry.id, p.language);
  const l = () => text[p.language];
  return (
    <div class="lo-outfit-info">
      <h3>
        <UserRound size={17} />
        {directoryText[p.language].owner}
      </h3>
      <div class="lo-owner">
        <Show when={p.owner}>
          <span class="lo-art lo-portrait">{p.portrait}</span>
        </Show>
        <span>
          {p.owner ?? l().unknown}
          <Show when={p.entry.gunId}>
            <code>#{p.entry.gunId}</code>
          </Show>
        </span>
      </div>
      <Show when={outfits.get(p.entry.id)}>
        {(item) => (
          <>
            <h3>
              <Shirt size={17} />
              {l().details}
            </h3>
            <OutfitTags id={p.entry.id} language={p.language} />
            <Show when={item().cny || item().usd || item().credits}>
              <dl>
                <Show when={offer().dollars}>
                  {(usd) => (
                    <div>
                      <dt>{l().usd}</dt>
                      <dd>{usd()}</dd>
                    </div>
                  )}
                </Show>
                <Show when={item().cny}>
                  <div>
                    <dt>{l().price}</dt>
                    <dd>CN¥{item().cny}</dd>
                  </div>
                </Show>
                <Show when={item().credits}>
                  {(n) => (
                    <div>
                      <dt>{l().credits}</dt>
                      <dd>{n().toLocaleString()}</dd>
                    </div>
                  )}
                </Show>
              </dl>
              <Show when={offer().estimated}>
                <p class="lo-price-note">≈ {referencePrice[p.language]}</p>
              </Show>
            </Show>
          </>
        )}
      </Show>
      <OutfitDates entry={p.entry} language={p.language} dates={p.dates} details />
    </div>
  );
}
