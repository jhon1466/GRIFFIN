import settings from '../data/local-catalog-settings.json' with { type: 'json' };
import type { Language } from '../i18n';

export type CatalogEntry = {
  id: number;
  gunId?: number;
  weaponId?: number;
  default?: boolean;
  name: string;
  displayName?: string;
  names?: Partial<Record<Exclude<Language, 'zh'>, string>>;
  aliases?: string[];
  image?: string;
};
export type LocalCatalog = {
  characters: CatalogEntry[];
  weapons: CatalogEntry[];
  items: CatalogEntry[];
  costumes: CatalogEntry[];
  weaponSkins: CatalogEntry[];
};

export function catalogName(entry: CatalogEntry, language: Language) {
  if (language === 'zh') return entry.displayName || entry.name;
  return entry.names?.[language] || entry.names?.en || entry.name;
}

// Some portraits have a different focal point. A fallback inventory icon needs
// contain sizing, including when reused on a costume or weapon card.
type Frame = { icon?: boolean; left?: number; top?: number };
const frames: Record<string, Frame | undefined> = settings.portraits;
export function portraitFrame(src: string | undefined) {
  const id = src?.match(/^\/catalog\/characters\/(\d+)\.(?:webp|png|jpg)$/i)?.[1];
  const frame = id && frames[id];
  if (!frame) return;
  return {
    icon: frame.icon,
    style: {
      '--portrait-x': frame.left === undefined ? undefined : frame.left + '%',
      '--portrait-y': frame.top === undefined ? undefined : frame.top + '%',
    },
  };
}
