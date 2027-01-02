import { setPieceValues, type Draft } from './attachmentModel';
import { models, type Armory, type BatchSettings, type Destination, type Kit, type WeaponStats } from './loadoutModel';
import type { PlanStep } from './localOpsModel';

export type LoadoutSnapshot = {
  uid: number;
  version: string;
  pending: number;
  weapons: (WeaponStats & {serial: number; weaponId: number; owner: number; attached: number})[];
  starters: Record<string, number>;
};
type Plan = {weaponId: number; pieces: Draft};
export type LoadoutPayload = {
  version: string;
  starters: number[];
} & ({
  single: WeaponStats & {gunId: number; destination: Destination; fresh: boolean; kit: Plan};
  batch?: never;
} | {
  single?: never;
  batch: Pick<BatchSettings,'copies' | 'refine' | 'weaponLevel' | 'ownedParts'> & { kits: Plan[] };
});
export type LiveReview = {source: LoadoutSnapshot; payload: LoadoutPayload; summary: string};
export type LoadoutResult = {
  createdWeapons: number;
  createdParts: number;
  upgradedParts: number;
  returnedParts: number;
};
export const isLoadoutStep = (step: PlanStep) => 'path' in step && step.path.endsWith('/loadouts');

const catalog = new Map(models.map(m => [m.id, m]));
export function availableWeapons(snapshot: LoadoutSnapshot, starters: number[] = []): Armory {
  const weapons = [...snapshot.weapons, ...starters.map(owner => ({
    serial: -owner, weaponId: snapshot.starters[owner], level: 1, tier: 1, owner, attached: 0,
  }))];
  return {loose: [], items: weapons.flatMap(item => {
    const model = catalog.get(item.weaponId);
    return model ? [{...item, model, pieces: [], mode: 'noParts' as const}] : [];
  })};
}

export function singlePayload(source: LoadoutSnapshot, kit: Kit, destination: Destination,
  stats: WeaponStats, fresh: boolean, starters: number[]): LoadoutPayload {
  return {version: source.version, starters, single: {
    gunId: kit.reference!.gunId, destination, fresh,
    level: stats.level, tier: stats.tier, kit: {weaponId: kit.model.id, pieces: kit.pieces},
  }};
}

export function batchPayload(source: LoadoutSnapshot, plans: Kit[], settings: BatchSettings, starters: number[]): LoadoutPayload {
  const {copies, refine, weaponLevel, ownedParts, parts, maxParts} = settings;
  const kits = plans.map(({model, pieces}) => ({
    weaponId: model.id, pieces: !parts ? [] : maxParts ? pieces : setPieceValues(pieces, 'baseValues'),
  }));
  return {version:source.version, starters, batch:{copies, refine, weaponLevel, ownedParts, kits}};
}

// The reviewed request creates/trains its own weapon instances. Preserve all
// unrelated grants, in particular character grants that create a starter weapon.
export function liveSteps(uid: number, steps: PlanStep[], review: LiveReview): PlanStep[] {
  if (uid !== review.source.uid || review.payload.version !== review.source.version) throw Error('Stale account');
  const remaining = steps.filter(step => {
    if ('train' in step) return !(review.payload.batch && step.train === 'weapons');
    if (review.payload.single) return !step.signature;
    return !(step.path.endsWith('/give-all') && (step.body as {kind?:string}).kind === 'weapons');
  });
  return [...remaining, {path:'accounts/' + uid + '/loadouts', body:review.payload}];
}
