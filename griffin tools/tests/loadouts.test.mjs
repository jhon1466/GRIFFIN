import { test } from 'node:test';
import assert from 'node:assert/strict';
import { createRequire } from 'node:module';
import { fileURLToPath } from 'node:url';
const base = new URL('../',import.meta.url);
const { buildSync } = createRequire(new URL('package.json',base))('esbuild');
const result = buildSync({
  stdin:{contents:"export * from './loadoutModel';export * from './attachmentModel';export * from './loadoutSession';export * from './loadoutApi';export {planQuick, defaultGrant} from './localOpsModel';",
    resolveDir:fileURLToPath(new URL('src/components/',base)),loader:'ts'},
  bundle:true,format:'esm',platform:'node',write:false,
});
const { createLoadoutSession, prepareBatch, pendingParts, batchPayload, singlePayload, liveSteps, planQuick, defaultGrant, availableWeapons, addWeapon, validStats, applyKit, bulkKits, compatible, emptyArmory, linked, makeKit, models, preferred,
  supported, activeSet, attribute, value, isMax, weaponTypes, recommendation, sample } =
  await import('data:text/javascript;base64,'+Buffer.from(result.outputFiles[0].contents).toString('base64'));

test('every supported doll has a matching default and only compatible alternatives', () => {
  assert.equal(models.length,206);
  assert.equal(supported.size,71);
  assert.equal(models.filter(m=>linked(m).length===0).length,7);
  assert.equal(models.filter(m=>linked(m).length===2).length,4);
  let fallback=0;
  for(const d of supported.values()){
    const list=compatible(d);
    assert.ok(list.every(m=>m.type===d.weapon && !m.links.some(l=>l.doll===1091)));
    assert.equal(list[0].id,preferred(d));
    assert.ok(linked(list[0]).includes(d));
    if(list[0].rank!==5){assert.equal(list[0].rank,4);fallback++;}
  }
  assert.equal(fallback,10);
});

test('levels 1–60 and gold 1–5 apply to created and reused weapons without affecting bulk presets', () => {
  const doll=supported.get(1027);
  const weapon=compatible(doll)[0];
  const kit=makeKit(weapon,doll,'official');
  let armory=emptyArmory();
  for(let level=1;level<=60;level++)for(let tier=1;tier<=5;tier++) {
    armory=applyKit(armory,kit,'equip',{level,tier});
    assert.equal(armory.items.length,1);
    assert.equal(armory.items[0].level,level);
    assert.equal(armory.items[0].tier,tier);
  }
  for(const [level,tier] of [[0,5],[61,5],[1.5,2],[60,0],[60,6],[60,2.5],[NaN,5]]) {
    assert.equal(validStats({level,tier}),false);
    assert.throws(()=>applyKit(armory,kit,'install',{level,tier}));
  }
});

test('skipping parts grants a bare copy and keeps previous attachments and owner intact',()=>{
  const doll=supported.get(1027);
  const model=compatible(doll)[0];
  const kit=makeKit(model,doll,'community');
  const stats={level:26,tier:3};
  const before=applyKit(emptyArmory(),kit,'equip',stats);
  const stock=addWeapon(before,model,doll,{level:1,tier:2});
  assert.equal(stock.items[0],before.items[0]);
  assert.equal(stock.items[1].tier,2);
  assert.equal(stock.items[1].pieces.length,0);
  assert.equal(activeSet(stock.items[1].pieces),null);
  assert.equal(stock.loose.length,0);
  const bare=addWeapon(emptyArmory(),model,doll,stats);
  const equipped=applyKit(bare,kit,'equip',stats);
  assert.equal(equipped.items[0].pieces.length,4);
  assert.equal(equipped.loose.length,0);
});

for(const mode of ['official','community','universal'])test(mode+' bulk maxes all 206 distinct models and 824 parts',()=>{
  const kits=bulkKits(mode,{11008:1084});
  assert.equal(kits.length,206);
  assert.equal(kits.find(k=>k.model.id===11008).reference.gunId,1084);
  const stock=prepareBatch(emptyArmory(),kits,{copies:1,parts:true,maxParts:true,ownedParts:false,weaponLevel:true,refine:true});
  assert.equal(stock.items.length,206);
  assert.equal(new Set(stock.items.map(i=>i.model.id)).size,206);
  assert.equal(new Set(stock.items.map(i=>i.serial)).size,206);
  assert.equal(stock.items.flatMap(i=>i.pieces).length,824);
  for(const item of stock.items){
    assert.ok(!item.owner);
    assert.equal(item.tier,5);assert.equal(item.level,60);
    assert.equal(activeSet(item.pieces),item.reference ? recommendation(item.reference,mode).effectId:3);
    assert.equal(item.mode,item.reference ? mode : 'universal');
    const geometry=weaponTypes.find(a=>a.weapon===item.model.type);
    item.pieces.forEach((p,i)=>{
      assert.equal(p.rolls.length,geometry.parts[i].affixCount);
      assert.ok(isMax(p));
      for(const r of p.rolls){
        assert.equal(value(r),attribute(r.propertyId).maxFinal);
        assert.ok(i===0 || attribute(r.propertyId).setSlotAllowed);
      }
    });
  }
});

test('weapon reuse, independent copies, warehouse returns, and owner preservation',()=>{
  const d=supported.get(1027),s=supported.get(1022);
  const weapon=compatible(d)[0];
  const a=makeKit(weapon,d,'official');
  const b=makeKit(weapon,s,'community');
  const empty=emptyArmory();
  const first=applyKit(empty,a,'equip');
  const second=applyKit(first,b,'equip');
  assert.equal(first.items.length,1);
  assert.deepEqual(second.items.map(i=>i.owner),[1027,1022]);
  const changed=applyKit(second,makeKit(weapon,d,'community'),'install');
  assert.deepEqual(changed.items.map(i=>i.owner),[1027,1022]);
  assert.equal(activeSet(changed.loose[0].pieces),13);
  const switched=applyKit(changed,makeKit(compatible(d)[1],d,'official'),'equip');
  assert.deepEqual(switched.items.map(i=>i.owner),[undefined,1022,1027]);
  assert.equal(switched.items[0].pieces,changed.items[0].pieces);
  const draft=sample(d,'community');
  const stored=applyKit(switched,makeKit(weapon,d,'community',{draft}),'store');
  assert.deepEqual(stored.items,switched.items);
  assert.equal(stored.loose.at(-1).pieces,draft);
  assert.equal(makeKit(weapon,d,'official',{setId:9}).mode,'custom');
  assert.throws(()=>makeKit(weapon,supported.get(1001),'official'));
});

test('a prepared loadout is inert until the same account confirms it once',()=>{
  const session=createLoadoutSession();
  const d=supported.get(1027), kit=makeKit(compatible(d)[0],d,'official');
  const armory=applyKit(emptyArmory(),kit,'equip');
  const review=()=>session.prepare(armory,'preview','saved',[1]);
  assert.throws(()=>session.confirm(review(),[]));
  assert.throws(()=>session.select('not-a-uid'));
  session.select('567890');
  const initial=review();
  assert.equal(session.current().armory.items.length,0);
  session.select('791');
  assert.throws(()=>session.confirm(initial,[]));
  session.select('567890');
  const next=review();
  assert.equal(session.confirm(next,[]).inventory.weapons.length,1);
  assert.throws(()=>session.confirm(next,[]));
  assert.equal(session.select('791').inventory.weapons.length,0);
  assert.equal(session.canUndo(),false);
  assert.equal(session.select('567890').inventory.weapons.length,1);
  assert.equal(session.undo().inventory.weapons.length,0);
  assert.throws(()=>session.confirm(next,[]));
});

test('batch quantities and training are shared with the main weapon form',()=>{
  const d=supported.get(1027), kit=makeKit(compatible(d)[0],d,'official');
  const before=applyKit(emptyArmory(),kit,'equip',{level:13,tier:3});
  const setup={copies:2,refine:true,weaponLevel:false,parts:false,maxParts:true,ownedParts:false};
  const after=prepareBatch(before,[kit],setup);
  assert.equal(before.items[0].tier,3);
  assert.deepEqual(after.items.map(i=>[i.level,i.tier,i.pieces.length]),[[13,5,4],[1,5,0],[1,5,0]]);
  const withParts=prepareBatch(before,[kit],{...setup,parts:true,weaponLevel:true});
  assert.deepEqual(withParts.items.map(i=>[i.level,i.tier,i.pieces.length]),[[60,5,4],[60,5,4],[60,5,4]]);
  assert.deepEqual(withParts.items.map(i=>i.owner),[d.gunId,undefined,undefined]);
  assert.equal(prepareBatch(before,[kit],{...setup,copies:0}).items.length,1);
  for(const copies of [-1,1.5,11])assert.throws(()=>prepareBatch(before,[kit],{...setup,copies}));
});

test('explicit signature plus attachments grants just one new copy, even when already owned',()=>{
  const d=supported.get(1027), kit=makeKit(compatible(d)[0],d,'community');
  const before=applyKit(emptyArmory(),kit,'equip');
  const issued=applyKit(before,kit,'equip',{level:32,tier:2},true);
  assert.deepEqual(issued.items.map(i=>[i.owner,i.level,i.pieces.length]),[[undefined,60,4],[d.gunId,32,4]]);
  assert.equal(issued.loose.length,0);
});

test('parts and weapon upgrades are independent across held, stored and new pieces',()=>{
  const d=supported.get(1027), model=compatible(d)[0];
  const kit=makeKit(model,d,'community',{draft:sample(d,'community')});
  const start=applyKit(applyKit(emptyArmory(),kit,'equip',{level:29,tier:2}),kit,'store');
  const recommendations=[makeKit(model,d,'official')];
  assert.deepEqual(pendingParts(start),{fitted:4,loose:4});
  const stats=k=>k.pieces.map(p=>[p.effectId,p.rolls.map(r=>r.propertyId)]);
  for (const copies of [0,1,2]) for(const refine of [false,true]) for(const weaponLevel of [false,true])
    for(const parts of [false,true]) for(const maxParts of [true,false]) for(const ownedParts of [false,true]) {
      const next=prepareBatch(start,recommendations,{copies,refine,weaponLevel,parts,maxParts,ownedParts});
      assert.equal(next.items.length,copies+1);
      const [held,...fresh]=next.items;
      assert.equal(held.owner,d.gunId);
      assert.equal(held.level,weaponLevel?60:29);
      assert.equal(held.tier,refine?5:2);
      assert.deepEqual(stats(held),stats(parts?recommendations[0]:kit));
      assert.equal(next.loose.length,parts?2:1);
      for(const stored of next.loose) assert.deepEqual(stats(stored),stats(kit));
      const fitted=parts?(maxParts?0:4*(copies+1)):(ownedParts?0:4);
      assert.deepEqual(pendingParts(next),{fitted,loose:ownedParts?0:4*next.loose.length});
      if(parts && !maxParts)assert.ok(held.pieces.every(p=>p.rolls.every(r=>r.calibration===0)));
      for(const item of fresh) {
        assert.equal(item.level,weaponLevel?60:1);
        assert.equal(item.tier,refine?5:1);
        assert.equal(item.pieces.length,parts?4:0);
      }
    }
  assert.deepEqual(pendingParts(start),{fitted:4,loose:4});
});
test('existing bare weapons get all four pieces without adding copies, matching retries preserve the inventory',()=>{
  const d=supported.get(1027), m=compatible(d)[0], kits=bulkKits('official',{});
  const settings={copies:0,refine:false,weaponLevel:false,parts:true,maxParts:true,ownedParts:false};
  const before=addWeapon(addWeapon(emptyArmory(),m,d,{level:2,tier:1}),m,d,{level:53,tier:4});
  const fitted=prepareBatch(before,kits,settings);
  assert.deepEqual(fitted.items.map(i=>[i.level,i.tier,i.pieces.length]),[[2,1,4],[53,4,4]]);
  assert.equal(before.items[0].pieces.length,0);
  assert.deepEqual(prepareBatch(fitted,kits,settings),fitted);
  const extra=prepareBatch(fitted,kits,{...settings,copies:1,maxParts:false});
  assert.equal(extra.items.length,208);
  assert.equal(extra.loose.length,2);
  assert.ok(extra.items.every(i=>i.pieces.length===4 && i.pieces.every(p=>!isMax(p))));
});

test('a live bundle replaces both legacy weapon steps, keeps non-weapon grants and counts starter weapons', () => {
  const model=compatible(supported.get(1027))[0];
  const source={uid:44,version:'first',weapons:[],starters:{1027:model.id}};
  const plans=bulkKits('official',{});
  const settings={copies:2,parts:true,maxParts:false,ownedParts:false,refine:true,weaponLevel:false};
  const payload=batchPayload(source,plans,settings,[1027]);
  const steps=planQuick(44,'bundle',100,settings.copies,{...defaultGrant,refine:true});
  const review={source,payload,summary:''};
  const result=liveSteps(44,steps,review);
  assert.deepEqual(result.map(s=>s.body.kind ?? s.path),['dolls','items','weaponSkins','accounts/44/loadouts']);
  assert.equal(payload.batch.kits.length,206);
  assert.equal(payload.batch.copies,2);
  assert.ok(payload.batch.kits.every(k=>k.pieces.every(p=>p.rolls.every(r=>r.calibration===0))));
  assert.equal(availableWeapons(source,payload.starters).items[0].owner,1027);
  assert.throws(()=>liveSteps(45,steps,review));
  assert.throws(()=>liveSteps(44,steps,{...review,source:{...source,version:'second'}}));
});

test('a checked signature and its loadout share one request, including loose and custom parts', () => {
  const d=supported.get(1027), model=compatible(d)[0], source={uid:44,version:'current'};
  const kit=makeKit(model,d,'official',{draft:sample(d,'official')});
  const signature={path:'accounts/44/weapons',signature:{weaponId:model.id,level:1,tier:3}};
  for(const destination of ['equip','install','store']){
    const payload=singlePayload(source,kit,destination,{level:1,tier:3},true,[]);
    const result=liveSteps(44,[signature],{source,payload,summary:''});
    assert.equal(result.length,1);
    assert.equal(result[0].path,'accounts/44/loadouts');
    assert.equal(payload.single.fresh,true);
    assert.equal(payload.single.destination,destination);
    assert.deepEqual(payload.single.kit.pieces,kit.pieces);
    assert.equal(payload.single.tier,3);
  }
});
