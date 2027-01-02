import { weapons, signatures } from './localEquipment';
import {
  dolls, isMax, recommendation, recommendedPiece, setPieceValues, universal, weaponTypes,
  type Doll, type Draft, type Mode,
} from './attachmentModel';
import { fullSignature } from './localOpsModel';

export const supported = new Map(dolls.map(d => [d.gunId, d]));
// Leave weapons tied only to an excluded doll out of both selectors and bulk grants.
export const models = [...weapons.values()].filter(w =>
  !w.links.length || w.links.some(l => supported.has(l.doll)));
export type Model = typeof models[number];
export const linked = (model: Model) => model.links.flatMap(l => {
  const d = supported.get(l.doll);
  return d && d.weapon === model.type ? [d] : [];
});
export const preferred = (d: Doll) => signatures.get(d.gunId) ??
  models.filter(w => linked(w).includes(d)).sort((a,b) => b.rank - a.rank)[0].id;
export function compatible(doll: Doll) {
  const best = preferred(doll);
  return models.filter(w => w.type === doll.weapon).sort((a,b) =>
    Number(b.id === best) - Number(a.id === best) || b.rank - a.rank || a.id - b.id);
}
export type Destination = 'equip' | 'install' | 'store';
export type Kit = {
  model: Model;
  reference?: Doll;
  mode: Mode | 'draft' | 'custom' | 'noParts';
  pieces: Draft;
};
export type WeaponStats = { level: number; tier: number };
export const maxWeapon: WeaponStats = { level: fullSignature.weaponLevel, tier: fullSignature.tier };
export function validStats(stats: WeaponStats) {
  return Number.isInteger(stats.level) && stats.level >= 1 && stats.level <= maxWeapon.level &&
    Number.isInteger(stats.tier) && stats.tier >= 1 && stats.tier <= maxWeapon.tier;
}
export type Instance = Kit & WeaponStats & {
  serial: number;
  owner?: number;
  attached?: number;
};
export type Armory = { items: Instance[]; loose: Kit[] };
export const emptyArmory = (): Armory => ({ items: [], loose: [] });

export function makeKit(model: Model, reference: Doll | undefined, requested: Mode,
  options: { draft?: Draft; setId?: number } = {}): Kit {
  if (reference && reference.weapon !== model.type) throw Error('Incompatible weapon type');
  const mode = reference ? requested : 'universal';
  const recommended = (reference ? recommendation(reference, mode) : universal).effectId;
  const setId = options.setId ?? recommended;
  const parts = weaponTypes.find(w => w.weapon === model.type)!.parts;
  const pieces = options.draft ?? parts.map(part => recommendedPiece(reference, mode, setId, part));
  return { model, reference, mode: options.draft ? 'draft' : setId !== recommended ? 'custom' : mode, pieces };
}

export function bulkKits(mode: Mode, choices: Record<number, number>) {
  return models.map(model => {
    const refs = linked(model);
    const ref = refs.find(d => d.gunId === choices[model.id]) ?? refs[0];
    return makeKit(model, ref, mode);
  });
}

function newInstance(kit: Kit, serial: number, stats: WeaponStats = maxWeapon): Instance {
  if (!validStats(stats)) throw Error('Invalid weapon level or refinement');
  return { ...kit, serial, level: stats.level, tier: stats.tier };
}

// A weapon-only grant adds a bare copy and leaves existing weapons and parts untouched.
export function addWeapon(state: Armory, model: Model, reference: Doll, stats: WeaponStats): Armory {
  if (model.type !== reference.weapon) throw Error('Incompatible weapon type');
  const item = newInstance({model, reference, pieces: [], mode: 'noParts'}, state.items.length + 1, stats);
  return {...state, items: [...state.items, item]};
}

export function reusable(state: Armory, modelId: number, dollId: number) {
  const copies = state.items.filter(i => i.model.id === modelId);
  return copies.find(i => i.owner === dollId) ?? copies.find(i => !i.owner);
}

export function applyKit(state: Armory, kit: Kit, destination: Destination, stats: WeaponStats = maxWeapon, fresh = false): Armory {
  if (destination === 'store') return { ...state, loose: [...state.loose, kit] };
  const id = kit.reference!.gunId;
  const old = fresh ? undefined : reusable(state, kit.model.id, id);
  const next = newInstance(kit, old?.serial ?? state.items.length + 1, stats);
  next.owner = destination === 'equip' ? id : old?.owner;
  const items = state.items.map(item => {
    if (item === old) return next;
    if (destination === 'equip' && item.owner === id) return { ...item, owner: undefined };
    return item;
  });
  if (!old) items.push(next);
  return { items, loose: old?.pieces.length ? [...state.loose, old] : state.loose };
}

export type BatchParts = { parts: boolean; maxParts: boolean; ownedParts: boolean };
export type BatchSettings = BatchParts & {
  addDolls?: boolean;
  copies: number;
  refine: boolean;
  weaponLevel: boolean;
};

export function pendingParts(state: Armory) {
  const count = (kits: Kit[]) => kits.reduce((n, kit) =>
    n + kit.pieces.filter(piece => !isMax(piece)).length, 0);
  return { fitted: count(state.items), loose: count(state.loose) };
}

// Plan all owned and new instances together so the preview and confirmation use the same counts.
export function prepareBatch(state: Armory, kits: Kit[], settings: BatchSettings): Armory {
  const { copies, refine, weaponLevel, parts, maxParts, ownedParts } = settings;
  if (!Number.isInteger(copies) || copies < 0 || copies > 10) throw Error('Invalid copy count');
  const upgrade = (pieces: Draft) => ownedParts && !pieces.every(isMax)
    ? setPieceValues(pieces, 'maxValues') : pieces;
  const loose = state.loose.map(kit => ({...kit, pieces:upgrade(kit.pieces)}));
  const plans = new Map(kits.map(kit => {
    const pieces = !parts ? [] : maxParts ? kit.pieces : setPieceValues(kit.pieces, 'baseValues');
    const plan: Kit = {...kit, mode:parts ? kit.mode : 'noParts', pieces};
    return [kit.model.id, plan];
  }));
  const items = state.items.map(item => {
    const pieces = upgrade(item.pieces);
    const stats = {
      level: weaponLevel ? Math.max(item.level, maxWeapon.level) : item.level,
      tier: refine ? Math.max(item.tier, maxWeapon.tier) : item.tier,
    };
    const plan = parts && plans.get(item.model.id);
    if (!plan) return {...item, ...stats, pieces};
    // Never discard a previous set or return extra duplicates on an identical retry.
    const same = pieces.length === plan.pieces.length && pieces.every((piece, i) => {
      const next = plan.pieces[i];
      return piece.effectId === next.effectId && piece.rolls.length === next.rolls.length &&
        piece.rolls.every(r => next.rolls.some(n => n.propertyId === r.propertyId &&
          n.base === r.base && n.calibration === r.calibration));
    });
    if (!same && pieces.length) {
      loose.push({model:item.model, reference:item.reference, mode:item.mode, pieces});
    }
    return {...item, ...plan, ...stats, pieces:same ? pieces : plan.pieces};
  });
  const stats = {level: weaponLevel ? maxWeapon.level : 1, tier: refine ? maxWeapon.tier : 1};
  let serial = items.reduce((max, item) => Math.max(max, item.serial), 0);
  for (let i = 0; i < copies; i++) {
    for (const kit of plans.values()) items.push(newInstance(kit, ++serial, stats));
  }
  return {items, loose};
}
