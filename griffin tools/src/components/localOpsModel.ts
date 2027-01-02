import type { CatalogEntry, LocalCatalog } from './localCatalog';

import settings from '../data/local-catalog-settings.json' with { type: 'json' };

export type Kind = keyof LocalCatalog;
export type Job =
  | Kind
  | 'love'
  | 'helix'
  | 'bulkDolls'
  | 'bulkItems'
  | 'bulkWeapons'
  | 'bulkSkins'
  | 'bulkHelix'
  | 'cleanItems'
  | 'cleanResources';
export type AccountSnapshot = {
  loadoutApi?: number;
  account: { uid: number; email?: string };
  commander?: { level: number };
  inventory: {
    guns: { gunId: number; level: number; loveLevel: number }[];
    weapons: { id: number; weaponId: number; level: number; gunId: number }[];
    weaponModSkins?: number[];
    items: { itemId: number; count: number }[];
    costumes: number[];
    weaponSkins: number[];
  };
};

// Never treat a missing inventory as an empty one. Grant decisions depend on ownership.
export function hasInventory(
  snapshot: AccountSnapshot | null | undefined,
  uid: number
): snapshot is AccountSnapshot {
  const inv = snapshot?.inventory;
  return (
    snapshot?.account?.uid === uid &&
    !!inv &&
    [inv.guns, inv.weapons, inv.items, inv.costumes, inv.weaponSkins].every(Array.isArray) &&
    (inv.weaponModSkins === undefined || Array.isArray(inv.weaponModSkins))
  );
}

export function accountIndex(snapshot: AccountSnapshot) {
  const inv = snapshot.inventory;
  const weapons = new Map<number, number>();
  for (const w of inv.weapons) weapons.set(w.weaponId, (weapons.get(w.weaponId) ?? 0) + 1);
  return {
    characters: new Map(inv.guns.map((g) => [g.gunId, g])),
    weapons,
    items: new Map(inv.items.map((row) => [row.itemId, row.count])),
    costumes: new Set(inv.costumes),
    weaponSkins: new Set(inv.weaponSkins),
    weaponModSkins: new Set(inv.weaponModSkins),
  };
}

export function matches(entry: CatalogEntry, normalized: string) {
  return (
    !normalized ||
    [entry.id, entry.name, entry.displayName, ...Object.values(entry.names ?? {}), ...(entry.aliases ?? [])].some(
      (value) => value != null && normalize(String(value)).includes(normalized)
    )
  );
}

export function normalize(value: string) {
  return value
    .replace(/\s+/g, '')
    .toLowerCase()
    .normalize('NFD')
    .replace(/[\u0300-\u036f]/g, '');
}

const maxUint32 = 0xffff_ffff;
export function validUid(value: string) {
  return /^[1-9]\d{0,9}$/.test(value) && Number(value) <= maxUint32;
}

export const countLimits: Partial<Record<Job, number>> = {
  items: 1_000_000,
  weapons: 50,
  bulkItems: 999_999_999,
  bulkWeapons: 10,
};

type ChangeOptions = {
  count?: number;
  level?: number;
  segment?: string;
  maxed?: boolean;
};

export function buildChange(job: Job, uid: number, id = 0, options: ChangeOptions = {}) {
  const { count = 1, level = 0, segment = '', maxed = false } = options;
  const valid = (value: number, max: number) => Number.isInteger(value) && value > 0 && value <= max;
  if (!validUid(String(uid))) return;
  const single = !job.startsWith('bulk') && !job.startsWith('clean');
  if (single && !valid(id, maxUint32)) return;
  const limit = countLimits[job];
  if (limit && !valid(count, limit)) return;
  const post = (op: string, body: object) => ({ path: `accounts/${uid}/${op}`, body });
  switch (job) {
    case 'characters':
      if (!valid(level, 60) || (segment !== '' && !/^[0-6]$/.test(segment))) return;
      // Grade is absent from the account response. Omitting segment preserves the current grade.
      return post('characters', { gunId: id, level, ...(segment === '' ? {} : { segment: Number(segment) }) });
    case 'weapons':
      return post('weapons', { weaponId: id, count });
    case 'items':
      return post('items', { itemId: id, count });
    case 'costumes':
      return post('costumes', { costumeId: id });
    case 'weaponSkins':
      return post('weapon-skins', { skinId: id });
    case 'love':
      return valid(level, 9) ? post('love-max', { gunId: id, level }) : undefined;
    case 'helix':
      return post('helix-max', { gunId: id });
    case 'bulkHelix':
      return post('helix-max', {});
    case 'bulkDolls':
      return post('give-all', { kind: 'dolls', maxed });
    case 'bulkItems':
      return post('give-all', { kind: 'items', count });
    case 'bulkWeapons':
      return post('give-all', { kind: 'weapons', count });
    case 'bulkSkins':
      return post('give-all', { kind: 'weaponSkins' });
    case 'cleanItems':
    case 'cleanResources':
      return post('clean', { confirmUid: uid, type: job === 'cleanItems' ? 'items' : 'resources' });
  }
}

type Change = NonNullable<ReturnType<typeof buildChange>> & {
  signature?: { weaponId: number; tier: number; level: 1 | 60 };
};

// Use the same IDs as the server's GiveCommand (notably #12 and free credits #11).
export const quickItems = settings.shortcuts;
const quickIds = new Set<number>(Object.values(quickItems).flat());
const grantKinds = ['bulkDolls', 'bulkItems', 'bulkWeapons', 'bulkSkins'] as const;
export type QuickGrant = (typeof grantKinds)[number] | 'bundle' | 'bulkHelix';
export type QuickPick = number | QuickGrant;

export const defaultGrant = {
  dolls: true,
  level: false,
  segment: false,
  helix: false,
  bond: false,
  materials: true,
  weapons: true,
  refine: false,
  weaponLevel: false,
};
export type GrantOptions = typeof defaultGrant;
type Training =
  | { train: 'dolls'; level: boolean; segment: boolean }
  | { train: 'weapons'; level: boolean; refine: boolean };
export type PlanStep = Change | Training;
export type WeaponList = {
  uid: number;
  weapons: {
    weaponInstanceId: number;
    weaponId: number;
    level: number;
    breakTimes: number;
  }[];
};

// The server only supports the combined 60/6 preset. Read the account after
// provisioning when applying one stat independently, including newly added dolls.
export function planQuick(
  uid: number,
  pick: QuickPick,
  amount: number,
  copies: number,
  opts: GrantOptions
): PlanStep[] {
  if (!validUid(String(uid))) return [];
  if (typeof pick === 'number') {
    if (!quickIds.has(pick)) return [];
    const step = buildChange('items', uid, pick, { count: amount });
    return step ? [step] : [];
  }
  const steps: PlanStep[] = [];
  for (const key of pick === 'bundle' ? grantKinds : [pick]) {
    if (key !== 'bulkHelix' && !grantKinds.includes(key)) return [];
    if (pick === 'bundle' && key === 'bulkItems' && !opts.materials) continue;
    const maxed = opts.dolls && opts.level && opts.segment;
    if ((key !== 'bulkDolls' || opts.dolls) && (key !== 'bulkWeapons' || opts.weapons)) {
      const step = buildChange(key, uid, 0, {
        count: key === 'bulkWeapons' ? copies : amount,
        maxed: key === 'bulkDolls' && maxed,
      });
      if (!step) return [];
      steps.push(step);
    }
    if (key === 'bulkDolls') {
      if (!maxed && (opts.level || opts.segment))
        steps.push({ train: 'dolls', level: opts.level, segment: opts.segment });
      if (opts.helix) steps.push(buildChange('bulkHelix', uid)!);
      if (opts.bond) steps.push({ path: 'accounts/' + uid + '/love-max', body: { level: 9 } });
    }
    if (key === 'bulkWeapons' && (opts.refine || opts.weaponLevel)) {
      steps.push({ train: 'weapons', level: opts.weaponLevel, refine: opts.refine });
    }
  }
  return steps;
}

export function trainDolls(
  uid: number,
  action: Extract<Training, { train: 'dolls' }>,
  snapshot: AccountSnapshot
): Change[] | undefined {
  if (!validUid(String(uid)) || snapshot.account.uid !== uid) return;
  const changes: Change[] = [],
    seen = new Set<number>();
  for (const gun of snapshot.inventory.guns) {
    const { gunId, level } = gun;
    if (!validUid(String(gunId)) || seen.has(gunId) || !Number.isInteger(level) || level < 1 || level > 60) return;
    seen.add(gunId);
    if (!action.segment && (!action.level || level === 60)) continue;
    const step = buildChange('characters', uid, gunId, {
      level: action.level ? 60 : level,
      segment: action.segment ? '6' : '',
    });
    if (!step) return;
    changes.push(step);
  }
  return changes;
}

// The stats route requires BOTH fields. Preserve higher refinements and skip
// unchanged instances (writing stats also resets XP within the current level).
export function trainWeapons(
  uid: number,
  action: Extract<Training, { train: 'weapons' }>,
  list: WeaponList
): Change[] | undefined {
  if (!validUid(String(uid)) || list.uid !== uid || !Array.isArray(list.weapons)) return;
  const changes: Change[] = [],
    seen = new Set<number>();
  for (const weapon of list.weapons) {
    const id = weapon.weaponInstanceId;
    if (
      !validUid(String(id)) ||
      seen.has(id) ||
      !Number.isInteger(weapon.level) ||
      weapon.level < 1 ||
      weapon.level > 60 ||
      !Number.isInteger(weapon.breakTimes) ||
      weapon.breakTimes < 1 ||
      weapon.breakTimes > 6
    )
      return;
    seen.add(id);
    const level = action.level ? 60 : weapon.level;
    const breakTimes = action.refine ? Math.max(5, weapon.breakTimes) : weapon.breakTimes;
    if (level === weapon.level && breakTimes === weapon.breakTimes) continue;
    changes.push({ path: 'accounts/' + uid + '/weapons/' + id + '/stats', body: { level, breakTimes } });
  }
  return changes;
}
export type Reward = { entry: CatalogEntry; max: number; owned: boolean };
export type DollOptions = {
  id: number;
  signature?: CatalogEntry;
  groups: { key: string; rows: Reward[] }[];
};
export function rewardLimit(key: string) {
  if (key === 'key') return 100;
  return ['core', 'gift', 'souvenir'].includes(key) ? countLimits.items! : 1;
}
export type DollDraft = {
  level: string;
  segment: string;
  skins: number[];
  bond: string;
  changeBond: boolean;
  helix: boolean;
  tier: number;
  weaponLevel: 1 | 60;
  rewards: Record<number, string>;
};
type OwnedDoll = AccountSnapshot['inventory']['guns'][number];

export function dollDefaults(gun?: OwnedDoll): DollDraft {
  return {
    level: String(gun?.level ?? 1),
    segment: gun ? '' : '0',
    skins: [],
    bond: String(gun?.loveLevel || 1),
    changeBond: false,
    helix: false,
    tier: 0,
    weaponLevel: 1,
    rewards: {},
  };
}

// Each preset is a patch for one section of the currently selected doll only.
export const fullTraining = { level: '60', segment: '6', changeBond: true, bond: '9', helix: true } as const;
export const fullSignature = { tier: 5, weaponLevel: 60 } as const;

export function selectRewards(options: DollOptions, current: DollDraft['rewards']) {
  const rewards: DollDraft['rewards'] = {};
  for (const { rows } of options.groups) {
    for (const { entry, owned, max } of rows) {
      if (owned) continue;
      const value = current[entry.id];
      rewards[entry.id] = /^[1-9]\d*$/.test(value) && Number(value) <= max ? value : '1';
    }
  }
  return rewards;
}

// The existing endpoints are independent. Validate the entire review before sending any step.
export function planDoll(
  uid: number,
  id: number,
  draft: DollDraft,
  gun: OwnedDoll | undefined,
  costumes: Pick<CatalogEntry, 'id' | 'gunId'>[],
  owned: Set<number>,
  options?: DollOptions
) {
  if (!validUid(String(uid)) || !validUid(String(id)) || (gun && gun.gunId !== id)) return;
  const steps: Change[] = [];
  const { level, segment, skins, changeBond, bond, helix } = draft;
  if (!gun || Number(level) !== gun.level || segment !== '') {
    const base = buildChange('characters', uid, id, { level: Number(level), segment });
    if (!base) return;
    steps.push(base);
  }
  for (const skin of new Set(skins)) {
    if (!costumes.some((e) => e.gunId === id && e.id === skin)) return;
    if (owned.has(skin)) continue;
    const grant = buildChange('costumes', uid, skin);
    if (!grant) return;
    steps.push(grant);
  }
  if (changeBond) {
    const love = buildChange('love', uid, id, { level: Number(bond) });
    if (!love) return;
    steps.push(love);
  }
  if (helix) steps.push(buildChange('helix', uid, id)!);
  if (options && options.id !== id) return;
  if (draft.weaponLevel !== 1 && (draft.weaponLevel !== 60 || draft.tier !== 5)) return;
  if (draft.tier !== 0) {
    const weaponId = options?.signature?.id;
    if (!weaponId || !Number.isInteger(draft.tier) || draft.tier < 1 || draft.tier > 5) return;
    const weapon = buildChange('weapons', uid, weaponId);
    if (!weapon) return;
    steps.push({ ...weapon, signature: { weaponId, tier: draft.tier, level: draft.weaponLevel } });
  }
  const selected = new Set(Object.keys(draft.rewards));
  for (const { key, rows } of options?.groups ?? []) {
    for (const { entry, owned, max } of rows) {
      if (!selected.delete(String(entry.id))) continue;
      const value = draft.rewards[entry.id];
      if (owned || !/^[1-9]\d*$/.test(value) || Number(value) > max) return;
      const grant = buildChange(key === 'skin' ? 'weaponSkins' : 'items', uid, entry.id, { count: Number(value) });
      if (!grant) return;
      steps.push(grant);
    }
  }
  if (selected.size) return;
  return steps;
}

// /weapons grants copies and does not return their instance IDs. Only the unique
// new, unassigned level-1 instance is eligible for /stats. Never guess by order.
export function signatureUpgrade(
  uid: number,
  signature: NonNullable<Change['signature']>,
  before: AccountSnapshot,
  after: AccountSnapshot
) {
  const { weaponId, tier, level = 1 } = signature;
  if (level !== 1 && (level !== 60 || tier !== 5)) return;
  if (
    before.account.uid !== uid ||
    after.account.uid !== uid ||
    !validUid(String(uid)) ||
    !validUid(String(weaponId)) ||
    !Number.isInteger(tier) ||
    tier < 2 ||
    tier > 5
  )
    return;
  const old = before.inventory.weapons,
    current = after.inventory.weapons;
  const previous = new Set(old.map((w) => w.id));
  if (
    old.some((w) => !validUid(String(w.id))) ||
    previous.size !== old.length ||
    current.length !== old.length + 1
  )
    return;
  if (new Set(current.map((w) => w.id)).size !== current.length) return;
  const added = current.filter((w) => !previous.has(w.id));
  const w = added[0];
  if (added.length !== 1 || !validUid(String(w.id)) || w.weaponId !== weaponId || w.level !== 1 || w.gunId !== 0)
    return;
  return { path: 'accounts/' + uid + '/weapons/' + w.id + '/stats', body: { level, breakTimes: tier } };
}
