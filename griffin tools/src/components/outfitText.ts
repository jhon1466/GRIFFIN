import type { Language } from '../i18n';
import { grades, outfits } from './localEquipment';
import { catalogLabel } from './catalogLabels';

export function tierLabel(key: string, lang: Language) {
  const prices = grades.get(key);
  const label =
    prices?.usd && prices.cny
      ? '$' + prices.usd.toFixed(2) + ' / ¥' + prices.cny
      : catalogLabel(key === '0' ? '默认衣装' : key === '1' ? '奖励 / 兑换' : '新装采购', lang);
  return 'T' + key + ' · ' + label;
}

// Some outfits have a CN listing only. Derive a reference from matching
// full-price pairs, never from a discount, exchange rate or costume grade.
const pricesByCny = new Map<number, Set<number>>();
for (const row of outfits.values()) {
  if (!row.cny || !row.usd) continue;
  const prices = pricesByCny.get(row.cny) ?? new Set<number>();
  prices.add(row.usd);
  pricesByCny.set(row.cny, prices);
}

export const referencePrice = {
  zh: '同价档参考，未收录该衣装的国际服原价',
  en: 'Same-tier reference. Global list price unavailable for this outfit.',
  es: 'Precio orientativo de la misma categoría. No se conoce el precio original del atuendo en el servidor global.',
  ko: '같은 티어의 참고 가격입니다. 이 의상의 글로벌 서버 정가는 등록되지 않았습니다.',
  ja: '同価格帯の参考値。この衣装のグローバル版定価は未収録です。',
};

export function offerLabel(id: number, lang: Language) {
  const row = outfits.get(id);
  const pair = row?.cny ? pricesByCny.get(row.cny) : undefined;
  const usd = row?.usd ?? (pair?.size === 1 ? [...pair][0] : undefined);
  const estimated = !!usd && !row?.usd;
  const dollars = usd ? (estimated ? '≈$' : '$') + usd.toFixed(2) : '';
  const price = [dollars, row?.cny ? '¥' + row.cny : ''].filter(Boolean).join(' / ');
  const route = price ? '商城直购' : (row?.routes[0] ?? '未收录');
  return { method: catalogLabel(route, lang), price, estimated, dollars };
}
