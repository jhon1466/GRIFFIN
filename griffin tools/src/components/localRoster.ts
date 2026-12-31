import data from '../data/local-roster.json' with { type: 'json' };

export const roster = new Map(data.dolls.map((d) => [d.id, d]));
export type Region = 'cn' | 'en';
export type Listing = {
  start: string;
  end: string;
  type: string;
  title?: string;
  featured?: number[];
  debut: boolean;
  preview?: boolean;
};

export function historyFor(id: number, region: Region): Listing[] {
  const rows: Listing[] = [];
  for (const pool of data.pools) {
    if (pool.region !== region) continue;
    const up = !!pool.up?.includes(id);
    if (!up && !pool.main.includes(id)) continue;
    rows.push({
      type: up ? '同期 UP' : pool.launch ? '开服' : pool.type,
      start: pool.start,
      end: pool.end,
      featured: pool.main,
      title: pool.theme,
      debut: !up && (pool.type === '首期' || pool.type === '常驻'),
    });
  }
  for (const e of data.debuts) {
    if (e.id === id && e.region === region)
      rows.push({
        start: e.start,
        end: e.end,
        type: e.method,
        title: e.name,
        debut: true,
        preview: e.method === '预告',
      });
  }
  return rows.sort(
    (a, b) => a.start.localeCompare(b.start) || Number(b.type === '开服') - Number(a.type === '开服')
  );
}

// A debut can predate a solo banner. Never infer a date from a rerun or another region.
export const regions = ['cn', 'en'] as const;
function debutsFor(region: Region) {
  return new Map(data.dolls.map((d) => [d.id, historyFor(d.id, region).find((row) => row.debut)]));
}
export const firstAppearance = { cn: debutsFor('cn'), en: debutsFor('en') };
export type Order = 'desc' | 'asc' | 'latest' | 'earliest' | 'globalLatest' | 'globalEarliest' | 'rank' | 'name';
export function compareDolls(a: { id: number; name: string }, b: { id: number; name: string }, order: Order) {
  const byId = b.id - a.id;
  if (order === 'asc') return -byId;
  if (order === 'rank') return (roster.get(b.id)?.rank ?? 0) - (roster.get(a.id)?.rank ?? 0) || byId;
  if (order === 'name') return a.name.localeCompare(b.name, 'zh') || byId;
  if (order === 'desc') return byId;
  const first = order === 'globalLatest' || order === 'globalEarliest' ? firstAppearance.en : firstAppearance.cn;
  const x = first.get(a.id),
    y = first.get(b.id);
  const knownX = x && !x.preview,
    knownY = y && !y.preview;
  if (!knownX || !knownY) return Number(!!knownY) - Number(!!knownX) || byId;
  const byDay = x.start.slice(0, 10).localeCompare(y.start.slice(0, 10));
  return (order === 'latest' || order === 'globalLatest' ? -byDay : byDay) || byId;
}

const facets = ['role', 'element', 'weapon', 'rank', 'squad', 'roles'] as const;
type Facet = (typeof facets)[number];
export type FacetChoice = Partial<Record<Facet, string[]>>;
export const facetOptions = (key: Facet) => {
  const values = data.dolls.flatMap((d) => (key === 'roles' ? d.roles : [String(d[key])]));
  return [...new Set(values)].sort((a, b) => (key === 'rank' ? Number(b) - Number(a) : Number(!a) - Number(!b)));
};

export function accepts(id: number, choice: FacetChoice) {
  const d = roster.get(id);
  return facets.every(
    (k) =>
      !choice[k]?.length ||
      (!!d &&
        choice[k]!.every((v) =>
          k === 'roles' ? d.roles.includes(v) : String(d[k]) === (k === 'squad' && v === '?' ? '' : v)
        ))
  );
}
