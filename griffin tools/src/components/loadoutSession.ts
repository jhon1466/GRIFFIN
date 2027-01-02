import { createSignal } from 'solid-js';
import { emptyArmory, supported, type Armory } from './loadoutModel';
import { validUid, quickItems, type AccountSnapshot, type PlanStep } from './localOpsModel';
import type { LocalCatalog } from './localCatalog';
import { groupOf } from './localItems';

export type PreviewState = {
  armory: Armory;
  note: string;
  recent: number[];
  account: AccountSnapshot;
};
export type LoadoutReview = {
  uid: string;
  revision: number;
  before: PreviewState;
  armory: Armory;
  summary: string;
  note: string;
  recent: number[];
  loose?: boolean;
};

// Private to a single preview window. No API, storage or real credentials.
function emptyProfile(id: string): PreviewState {
  return {
    armory: emptyArmory(), note:'', recent:[],
    account: {
      account: {uid:Number(id)},
      inventory: {
        guns: Array.from(supported.keys(), gunId => ({gunId,level:1,loveLevel:1})),
        items:[], costumes:[], weapons:[], weaponSkins:[],
      },
    },
  };
}

const resourceGroups = new Set(['draws', 'stamina', 'currency', 'tokens', 'dollMaterials', 'weaponMaterials']);
const quickIds = new Set<number>(Object.values(quickItems).flat());
function reflectSteps(snapshot: AccountSnapshot, steps: PlanStep[], armory: Armory, catalog?: LocalCatalog) {
  const account = structuredClone(snapshot);
  const inv = account.inventory;
  inv.weapons = armory.items.map(item => ({
    id:item.serial, weaponId:item.model.id, level:item.level, gunId:item.owner ?? 0,
  }));
  // Only fields represented by the local catalog are reflected in the demo inventory.
  for (const step of steps) {
    if ('train' in step) {
      if (step.train === 'dolls' && step.level) for (const gun of inv.guns) gun.level = 60;
      continue;
    }
    // Weapon instances and their parts are already in the reviewed armory.
    if (step.path.endsWith('/give-all')) {
      const grant = step.body as {kind:string; count:number; maxed:boolean};
      if (grant.kind === 'dolls') {
        if (grant.maxed) for (const gun of inv.guns) gun.level = 60;
        const outfits = catalog?.costumes.filter(e => e.gunId && supported.has(e.gunId)) ?? [];
        inv.costumes = [...new Set([...inv.costumes, ...outfits.map(e => e.id)])];
      } else if (grant.kind === 'weaponSkins' && catalog) {
        inv.weaponSkins = [...new Set([...inv.weaponSkins, ...catalog.weaponSkins.map(e => e.id)])];
      } else if (grant.kind === 'items' && catalog) {
        const stock = new Map(inv.items.map(i => [i.itemId, i.count]));
        for (const {id} of catalog.items) {
          if (quickIds.has(id) || resourceGroups.has(groupOf(id))) stock.set(id, Math.max(stock.get(id) ?? 0, grant.count));
        }
        inv.items = [...stock].map(([itemId, count]) => ({itemId, count}));
      }
      continue;
    }
    const body = step.body as Record<string,number>;
    const doll = inv.guns.find(d => d.gunId === body.gunId);
    switch (step.path.split('/').at(-1)) {
      case 'characters':
        if (doll) doll.level = body.level;
        else inv.guns.push({gunId:body.gunId,level:body.level,loveLevel:1});
        break;
      case 'love-max':
        if (doll) doll.loveLevel = body.level;
        else if (!body.gunId) for (const gun of inv.guns) gun.loveLevel = body.level;
        break;
      case 'costumes': inv.costumes.push(body.costumeId); break;
      case 'weapon-skins': inv.weaponSkins.push(body.skinId); break;
      case 'items': {
        const item = inv.items.find(i => i.itemId === body.itemId);
        if (item) item.count += body.count;
        else inv.items.push({itemId:body.itemId,count:body.count});
        break;
      }
    }
  }
  return account;
}

export function createLoadoutSession() {
  const accounts = new Map<string, PreviewState[]>();
  const [active, setActive] = createSignal('');
  const [history, setHistory] = createSignal<PreviewState[]>([]);
  const empty = emptyProfile('0');
  const current = () => history().at(-1) ?? empty;
  let revision = 0;
  function select(uid: string) {
    if (uid && !validUid(uid)) throw Error('Invalid simulation UID');
    revision++;
    const list = uid ? accounts.get(uid) ?? [emptyProfile(uid)] : [];
    setActive(uid);
    setHistory(list);
    return current().account;
  }
  function save(next: PreviewState[]) {
    revision++;
    accounts.set(active(), next);
    setHistory(next);
    return current().account;
  }
  function prepare(armory: Armory, summary: string, note: string, recent: number[], loose = false): LoadoutReview {
    return {uid:active(),revision,before:current(),armory,summary,note,recent,loose};
  }
  const valid = (review: LoadoutReview) =>
    !!active() && active() === review.uid && review.revision === revision && review.before === current();
  function confirm(review: LoadoutReview, steps: PlanStep[], catalog?: LocalCatalog) {
    if (!valid(review)) throw Error('Stale preview');
    const {armory,note,recent} = review;
    const account = reflectSteps(current().account,steps,armory,catalog);
    return save([...history().slice(-19), {armory,note,recent,account}]);
  }
  function undo() {
    if (!active() || history().length < 2) return;
    return save(history().slice(0,-1));
  }
  return {active, select, current, prepare, valid, confirm, undo, canUndo:()=>history().length>1};
}
