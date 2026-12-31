import data from '../data/local-equipment.json' with { type: 'json' };

export const imprints = new Map(data.imprints.map((x) => [x.id, x.name]));
export const weapons = new Map(data.weapons.map((x) => [x.id, x]));
export const outfits = new Map(data.costumes.map((x) => [x.id, x]));
export const weaponSkins = new Map(data.weaponSkins.map((x) => [x.id, x]));
export const matchingModels = new Map(
  data.weapons.flatMap((w) =>
    w.links
      .filter((link) => link.relation === '契合' && !imprints.has(link.doll))
      .map((link) => [link.doll, w.id] as const)
  )
);
export const grades = new Map(data.grades.map((x) => [String(x.grade), x]));
export const types = [...new Set(data.weapons.map((x) => x.type))];
export const outfitGroups = {
  season: ['夏日', '冬装', '节日', '春节', '圣诞节', '万圣节'],
  cut: [
    '女仆装',
    '礼服',
    '泳装',
    '旗袍',
    '运动装',
    '制服',
    '训练服',
    '战术装',
    '休闲装',
    '西装',
    '婚纱',
    '睡衣',
    '浴衣',
    '风衣',
    '披风',
    '兔女郎',
  ],
  theme: ['校园', '舞会', '舞台', '芭蕾', '啦啦队', '咖啡厅', '医护', '温泉', '赛车', '骑手'],
  style: ['中式', '和风', '甜系', '童话', '奇幻', '武侠', '魔女', '恶魔', '机甲', '兔耳', '兽耳'],
};
export const routes = ['新装采购', '商城直购', '荣誉商行', '新手考核', '珍藏录', '活动', '限时', '随人形获得'];
export const kinds = ['制式衣装', '特化衣装', '默认衣装', '未收录'];
export const skinKinds = ['武器原装', '武器涂装', '危区涂装'];
export const skinThemes = ['经典时尚', '流行风潮', '愚戏魅影'];
export const skinRoutes = [
  '随武器获得',
  '契合度',
  '新手考核',
  '新手礼包',
  '主题套装',
  '单品直购',
  '新装采购',
  '荣誉商行',
  '心智统合',
  '人形堆栈',
  '兵棋推演',
  '限时活动',
  '赛季奖励',
];
export type GearChoice = Partial<Record<'type' | 'rank' | 'relation' | 'owner', string>>;
export type OutfitChoice = Partial<
  Record<'kind' | 'grade' | 'parts' | 'route' | keyof typeof outfitGroups, string>
>;
export type SkinChoice = Partial<Record<'type' | 'quality' | 'kind' | 'theme' | 'route', string>>;
type SkinEntry = { id: number; weaponId?: number };

// Base finishes inherit the weapon's links. Other skins can have their own explicit doll.
export function skinOwners(entry: SkinEntry): number[] {
  const doll = weaponSkins.get(entry.id)?.doll;
  return doll ? [doll] : (weapons.get(entry.weaponId ?? 0)?.links.map((link) => link.doll) ?? []);
}

export function acceptsSkin(entry: SkinEntry, f: SkinChoice) {
  const s = weaponSkins.get(entry.id);
  return (
    (!f.type || s?.type === f.type) &&
    (!f.quality || String(s?.quality) === f.quality) &&
    (!f.kind || s?.kind === f.kind) &&
    (!f.theme || s?.theme === f.theme) &&
    (!f.route || !!s?.routes.includes(f.route))
  );
}

export function acceptsWeapon(id: number, f: GearChoice) {
  const w = weapons.get(id);
  if ((f.type && f.type !== w?.type) || (f.rank && f.rank !== String(w?.rank))) return false;
  if (!f.owner && !f.relation) return true;
  if (!w) return false;
  if (f.relation === '通用') return !f.owner && !w.links.length;
  return w.links.some(
    (l) => (!f.owner || String(l.doll) === f.owner) && (!f.relation || f.relation === l.relation)
  );
}

export function acceptsOutfit(id: number, f: OutfitChoice) {
  const o = outfits.get(id);
  if (f.kind && f.kind !== (o?.kind ?? '未收录')) return false;
  if (f.grade && f.grade !== String(o?.grade)) return false;
  if ((f.parts && !o?.parts) || (f.route && !o?.routes.includes(f.route))) return false;
  return (
    (!f.season || !!o?.tags.includes(f.season)) &&
    (!f.cut || !!o?.tags.includes(f.cut)) &&
    (!f.theme || !!o?.tags.includes(f.theme)) &&
    (!f.style || !!o?.tags.includes(f.style))
  );
}

export function equipmentKeywords(kind: string, id: number) {
  if (kind === 'characters') return [imprints.get(id) ?? ''];
  if (kind === 'weapons') {
    const w = weapons.get(id);
    return w ? [w.type, ...w.links.map((l) => l.relation), w.links.length ? '' : '通用'] : [];
  }
  if (kind === 'weaponSkins') {
    const skin = weaponSkins.get(id);
    return skin ? [skin.type, skin.kind, skin.theme, ...skin.routes] : [];
  }
  const o = outfits.get(id);
  return o ? [o.kind, 'T' + o.grade, ...o.routes, ...o.tags, o.parts ? '可换部件' : ''] : [];
}

export type EquipmentOrder = 'catalog' | 'rarity' | 'desc' | 'owner' | 'cheap' | 'expensive';
export function compareEquipment(
  a: { id: number; gunId?: number },
  b: { id: number; gunId?: number },
  order: EquipmentOrder
) {
  if (order === 'rarity') return (weapons.get(b.id)?.rank ?? 0) - (weapons.get(a.id)?.rank ?? 0);
  if (order === 'desc') return b.id - a.id;
  if (order === 'owner') return (b.gunId ?? 0) - (a.gunId ?? 0);
  if (order === 'cheap' || order === 'expensive') {
    const x = outfits.get(a.id)?.credits,
      y = outfits.get(b.id)?.credits;
    if (x == null || y == null) return Number(x == null) - Number(y == null);
    return order === 'cheap' ? x - y : y - x;
  }
  return 0;
}

export const dollExtras = new Map<number, Record<string, number[]>>(
  data.extras.map((row) => [row.id, row.groups as Record<string, number[]>])
);
export const signatures = new Map(
  data.weapons.flatMap((w) =>
    w.links.filter((link) => link.relation === '专属' && w.rank === 5).map((link) => [link.doll, w.id] as const)
  )
);
