import data from '../data/attachment-recommendations.json' with { type: 'json' };

export const { dolls, setEffects, attributes, weaponTypes, universal, clientTableVersion } = data;
export type Doll = typeof dolls[number];
export type Part = typeof weaponTypes[number]['parts'][number];
export type Mode = 'universal' | 'official' | 'community';
export type Roll = { propertyId: number; base: number; calibration: number };
export type Piece = { effectId: number | null; rolls: Roll[] };
export type Draft = Piece[];
export const attribute = (id: number) => attributes.find(a => a.propertyId === id)!;
export const effect = (id: number) => setEffects.find(s => s.effectId === id)!;
export const weapon = (doll: Doll) => weaponTypes.find(w => w.weaponTypeId === doll.weaponTypeId)!;
export const pool = (part: Part) => attributes.filter(a => !part.hasSet || a.setSlotAllowed);
export const recommendation = (doll: Doll, mode: Mode) => mode === 'universal' ? universal : doll[mode];

export function affixes(doll: Doll | undefined, mode: Mode, part: Part) {
  const ref = !doll || mode === 'universal' ? universal.affixRef
    : mode === 'official' ? doll.official.assembledAffixRef : doll.community.affixRef;
  const profile = data.affixProfiles[ref as keyof typeof data.affixProfiles];
  return part.hasSet ? profile.eachSetPart : profile.first;
}

export function maxRoll(propertyId: number): Roll {
  const { maxBase, maxCalibrationPermille } = attribute(propertyId);
  return { propertyId, base: maxBase, calibration: maxCalibrationPermille };
}

// An uncalibrated preview uses a stable middle roll from each stat's allowed tiers.
export function setPieceValues(draft: Draft, level: 'maxValues' | 'baseValues'): Draft {
  return draft.map(piece => ({
    ...piece,
    rolls: piece.rolls.map(({ propertyId }) => {
      if (level === 'maxValues') return maxRoll(propertyId);
      const tiers = attribute(propertyId).standardBaseRolls;
      return {propertyId, base: tiers[Math.floor(tiers.length / 2)], calibration: 0};
    }),
  }));
}

export function value(r: Roll) {
  return Math.ceil(r.base * (1000 + r.calibration) / 1000);
}

export function format(id: number, n: number) {
  return attribute(id).unit === 'flat' ? String(n) : n / 10 + '%';
}

export function isMax(piece: Piece) {
  return piece.rolls.every(r => r.base === attribute(r.propertyId).maxBase &&
    r.calibration === attribute(r.propertyId).maxCalibrationPermille);
}

export function recommendedPiece(doll: Doll | undefined, mode: Mode, setId: number, part: Part): Piece {
  return {
    effectId: part.hasSet ? setId : null,
    rolls: affixes(doll, mode, part).map(maxRoll),
  };
}

// A repeatable example for comparing edits, never populated from an account.
export function sample(doll: Doll, mode: Mode): Draft {
  return weapon(doll).parts.map((part, i) => {
    const piece = recommendedPiece(doll, mode, recommendation(doll, mode).effectId, part);
    return { ...piece, rolls: piece.rolls.map(({ propertyId }, j) => {
      const tiers = attribute(propertyId).standardBaseRolls;
      return { propertyId, base: tiers[1 + ((i + j) % 2)], calibration: 800 + ((i + j) % 4) * 200 };
    }) };
  });
}

export function applyPreset(draft: Draft, doll: Doll, mode: Mode, setId: number, index?: number) {
  return draft.map((piece, i) => index === undefined || i === index
    ? recommendedPiece(doll, mode, setId, weapon(doll).parts[i]) : piece);
}

export function activeSet(draft: Draft) {
  if (draft.length !== 4) return null;
  const id = draft[1].effectId;
  return id && draft.slice(1).every(piece => piece.effectId === id) ? id : null;
}

export function totals(draft: Draft) {
  const sums = new Map<number, number>();
  for (const r of draft.flatMap(piece => piece.rolls)) {
    sums.set(r.propertyId, (sums.get(r.propertyId) ?? 0) + value(r));
  }
  return attributes.filter(a => sums.has(a.propertyId)).map(a => ({
    id: a.propertyId, value: sums.get(a.propertyId)!,
  }));
}
