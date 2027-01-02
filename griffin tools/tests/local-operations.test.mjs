// Node 24: node --test local-operations.test.mjs
import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import {
  acceptsOutfit, acceptsWeapon, compareEquipment, equipmentKeywords, imprints, outfits, weapons,
  acceptsSkin, skinOwners, skinKinds, skinRoutes, skinThemes, types, grades, weaponSkins,
} from '../src/components/localEquipment.ts';
import { accepts, compareDolls, firstAppearance, historyFor, roster } from '../src/components/localRoster.ts';
import { buildChange, dollDefaults, matches, normalize, planDoll, validUid, planQuick, quickItems, defaultGrant, trainDolls, trainWeapons } from '../src/components/localOpsModel.ts';

const { characters, weaponSkins:skins, items } = JSON.parse(readFileSync(new URL('../src/data/gm-catalog.json', import.meta.url), 'utf8'));

test('quick resources use distinct, illustrated GM entries and the item path',()=>{
  const ids=Object.values(quickItems).flat();
  assert.equal(new Set(ids).size,24);
  for(const id of ids){
    assert.ok(items.find(item=>item.id===id)?.image?.startsWith('/catalog/'));
    assert.deepEqual(planQuick(7,id,30,1,defaultGrant),[{path:'accounts/7/items',body:{itemId:id,count:30}}]);
  }
  assert.ok([1,2,11,12,30,45,101,271,25,49,8301].every(id=>ids.includes(id)));
});
test('bundle previews four grants, with separate target and copy counts and no helix',()=>{
  const plans=planQuick(17,'bundle',2000,3,defaultGrant);
  assert.deepEqual(plans.map(s=>s.body),[{kind:'dolls',maxed:false},{kind:'items',count:2000},
    {kind:'weapons',count:3},{kind:'weaponSkins'}]);
  assert.ok(plans.every(s=>s.path==='accounts/17/give-all'));
  assert.deepEqual(planQuick(17,'bulkDolls',1,1,{...defaultGrant,level:true,segment:true})[0].body,{kind:'dolls',maxed:true});
  assert.deepEqual(planQuick(17,'bulkHelix',1,1,defaultGrant),[{path:'accounts/17/helix-max',body:{}}]);
});
test('invalid presets, destructive actions and over-limit amounts cannot produce a partial bundle',()=>{
  for(const args of [[0,'bundle',1,1],[1,'bundle',0,1],[1,'bundle',5,11],[1,'bundle',1.5,1],
    [1,1,1000001,1],[1,99999,3,1],[1,'cleanResources',1,1],[1,'cleanItems',1,1]]){
    assert.deepEqual(planQuick(...args,defaultGrant),[]);
  }
});

test('skipping materials drops the entire provision request even with an invalid hidden amount',()=>{
  for(const n of [0,NaN,9999,99999,1e10]){
    const steps=planQuick(7,'bundle',n,1,{...defaultGrant,materials:false});
    assert.deepEqual(steps.map(s=>s.body.kind),['dolls','weapons','weaponSkins']);
  }
  assert.deepEqual(planQuick(7,'bundle',0,2,{...defaultGrant,materials:false,dolls:false,weapons:false,bond:true}).map(s=>s.body),
    [{level:9},{kind:'weaponSkins'}]);
  assert.deepEqual(planQuick(7,'bulkItems',123,1,defaultGrant)[0].body,{kind:'items',count:123});
});
test('every combination of five doll toggles is independent',()=>{
  const keys=['dolls','level','segment','helix','bond'];
  const snapshot={account:{uid:7},inventory:{guns:[{gunId:1001,level:23},{gunId:1002,level:60}]}};
  for(let bits=0;bits<32;bits++){
    const opts={...defaultGrant};
    keys.forEach((key,i)=>opts[key]=!!(bits & 1<<i));
    for(const mode of ['bulkDolls','bundle']){
      const steps=planQuick(7,mode,9999,1,opts);
      const grant=steps.find(x=>x.body?.kind==='dolls');
      assert.equal(!!grant,opts.dolls);
      if(grant)assert.equal(grant.body.maxed,opts.level&&opts.segment);
      const train=steps.find(x=>x.train==='dolls');
      assert.equal(!!train,(opts.level||opts.segment)&&!grant?.body.maxed);
      if(train){
        const changes=trainDolls(7,train,snapshot);
        assert.equal(changes.length,opts.segment?2:1);
        assert.deepEqual(changes[0].body,{gunId:1001,level:opts.level?60:23,...(opts.segment?{segment:6}:{})});
        assert.equal(trainDolls(8,train,snapshot),undefined);
      }
      assert.equal(steps.some(s=>s.path==='accounts/7/helix-max'),opts.helix);
      assert.equal(steps.some(s=>s.path==='accounts/7/love-max' && s.body.level===9),opts.bond);
      if(!bits&&mode==='bulkDolls')assert.equal(steps.length,0);
    }
  }
});
test('weapon grant, refinement and level are independent and V6 is never lowered',()=>{
  const list={uid:7,weapons:[{weaponInstanceId:6,level:17,breakTimes:3},{weaponInstanceId:7,level:19,breakTimes:6},{weaponInstanceId:8,level:60,breakTimes:5}]};
  for(let mask=0;mask<8;mask++){
    const opts={...defaultGrant,weapons:!!(mask&1),refine:!!(mask&2),weaponLevel:!!(mask&4)};
    for(const mode of ['bundle','bulkWeapons']){
      const steps=planQuick(7,mode,77,4,opts);
      assert.equal(steps.some(s=>s.body?.kind==='weapons'&&s.body.count===4),opts.weapons);
      const train=steps.find(x=>x.train==='weapons');
      assert.equal(!!train,opts.refine||opts.weaponLevel);
      if(!train)continue;
      const updates=trainWeapons(7,train,list);
      assert.deepEqual(updates[0],{path:'accounts/7/weapons/6/stats',body:{level:opts.weaponLevel?60:17,breakTimes:opts.refine?5:3}});
      assert.equal(updates.length,opts.weaponLevel?2:1);
      if(opts.weaponLevel)assert.equal(updates[1].body.breakTimes,6);
      assert.equal(trainWeapons(8,train,list),undefined);
      assert.equal(trainWeapons(7,train,{...list,weapons:[...list.weapons,list.weapons[1]]}),undefined);
      assert.equal(trainWeapons(7,train,{...list,weapons:[...list.weapons,{weaponInstanceId:15,level:18}]}),undefined);
    }
  }
});
import {groupItems,itemTabs} from '../src/components/localItems.ts';
test('subgroups cover the 18 large categories without omissions and leave small ones unchanged',()=>{
  const sections=groupItems(items,'');
  assert.equal(sections.filter(s=>s.entries.length>=100).length,18);
  for(const {key,entries} of sections){
    const {ids,tabs}=itemTabs(key,entries,id=>weapons.get(id)?.type,id=>characters.some(c=>c.id===id));
    if(key==='units') assert.equal(ids.get(1001),'人形');
    if(entries.length<100){assert.equal(tabs.length,0);continue;}
    assert.equal(ids.size,entries.length);
    assert.equal(tabs.reduce((n,t)=>n+t.count,0),entries.length);
    if(key==='profile'){
      assert.equal(ids.get(21000),'人形头像');
      assert.equal(ids.get(24001),'头像框');
      assert.equal(ids.get(25001),'名片');
      assert.equal(ids.get(26001),'名片主题');
    }
  }
});
test('T0 denotes a default outfit, not an unclassified GM entry',()=>{
  assert.deepEqual([...grades.keys()],['0','1','4','5','6','8','9']);
  assert.equal([...outfits.values()].filter(o=>acceptsOutfit(o.id,{grade:'0'})).length,72);
  for(const o of outfits.values())assert.equal(o.kind==='默认衣装',o.grade===0);
  assert.equal(acceptsOutfit(-1,{grade:'0'}),false);
});
test('all GM weapon finishes have valid facets and local-only artwork is optional',()=>{
  assert.equal(weaponSkins.size,skins.length);
  assert.equal(skins.filter(s=>s.image).length,382);
  assert.equal(skins.filter(s=>!s.image && acceptsSkin(s,{})).length,31);
  for (const s of skins){
    const record=weaponSkins.get(s.id);
    assert.ok(types.includes(record.type)&&skinKinds.includes(record.kind)&&skinThemes.includes(record.theme));
    assert.ok(record.routes.length>0 && record.routes.every(r=>skinRoutes.includes(r)));
    if (s.weaponId) assert.equal(record.type,weapons.get(s.weaponId).type);
    for (const id of skinOwners(s))assert.ok(characters.some(c=>c.id===id));
    assert.ok(acceptsSkin(s,{kind:record.kind,theme:record.theme,type:record.type,quality:String(record.quality),route:record.routes[0]}));
  }
});
test('skin filters combine, preserve secondary sources and separate owner IDs from weapons',()=>{
  const count=f=>skins.filter(s=>acceptsSkin(s,f)).length;
  assert.deepEqual(skinKinds.map(kind=>count({kind})),[206,205,2]);
  assert.equal(count({route:'限时活动'}),49);
  assert.equal(count({route:'随武器获得',kind:'武器涂装'}),0);
  assert.deepEqual(skinOwners(skins.find(s=>s.id===3111045)),[1064]);
  assert.deepEqual(skinOwners(skins.find(s=>s.id===4132986)),[1056]);
  assert.ok(acceptsSkin({id:4131074},{type:'手枪',quality:'4',theme:'愚戏魅影',route:'新手考核'}));
  assert.equal(acceptsSkin({id:4131074},{quality:'3'}),false);
});

test('alternate spellings from the English/Spanish pack resolve without rewriting the catalog', () => {
  for (const [query, id] of [['OPs-14',1074],['OTs-14',1074],['Jiang Xiao Ai',1091],['Jiang Xiaoai',1091],['维普蕾',1015],['Vepley',1015]]) {
    assert.equal(characters.find(e => matches(e, normalize(query)))?.id, id);
  }
});

test('UID must be a canonical positive server uint32', () => {
  for (const value of ['', '01', '0', '1.5', '-1', '2e3', '4294967296', '1/clean']) assert.equal(validUid(value), false);
  for (const value of ['1', '4294967295']) assert.equal(validUid(value), true);
});

test('leaving rank unchanged omits segment, explicit zero remains zero', () => {
  const change = segment => buildChange('characters', 5, 1015, {level:32,segment});
  assert.deepEqual(change(''), {path:'accounts/5/characters',body:{gunId:1015,level:32}});
  assert.equal(change('0').body.segment, 0);
  assert.equal(change('7'), undefined);
  assert.equal(buildChange('characters', 5, 1015, {level:61}), undefined);
  assert.equal(buildChange('characters', 5, 0, {level:45}), undefined);
});

test('item and weapon limits are distinct for individual and batch operations', () => {
  for (const [action, max] of [['items',1_000_000],['weapons',50],['bulkItems',999_999_999],['bulkWeapons',10]]) {
    const change = count => buildChange(action, 5, 1015, {count});
    assert.equal(change(max).body.count, max);
    for (const value of [max+1, 0, 1.5, NaN]) assert.equal(change(value), undefined);
  }
});

test('individual helix cannot become a global operation and clean identifies the selected account and scope', () => {
  assert.equal(buildChange('helix', 5, 0), undefined);
  assert.deepEqual(buildChange('helix', 5, 1015).body, {gunId:1015});
  assert.deepEqual(buildChange('bulkHelix', 5, 0).body, {});
  assert.deepEqual(buildChange('cleanItems', 5, 0), {path:'accounts/5/clean',body:{confirmUid:5,type:'items'}});
  assert.deepEqual(buildChange('cleanResources', 5, 0).body, {confirmUid:5,type:'resources'});
});

test('numeric ordering, combined filters and matching multiple roles', () => {
  const ordered = [...characters].sort((a,b) => compareDolls(a,b,'desc'));
  assert.ok(ordered.every((c,i) => i === 0 || c.id < ordered[i-1].id));
  assert.ok(characters.every(c => roster.has(c.id)));
  assert.equal(accepts(1089,{role:['火力'],element:['电导'],rank:['5'],roles:['召唤','连击']}),true);
  assert.equal(accepts(1089,{roles:['连击','护盾']}),false);
  assert.equal(accepts(1089,{squad:['国安局']}),false);
  assert.equal(accepts(9999,{}),true);
  assert.equal(accepts(9999,{role:['火力']}),false);
});

test('regional debuts distinguish launch, free releases, previews and subsequent solo banners', () => {
  assert.equal(firstAppearance.cn.get(1039).start,'2024-06-25 17:00');
  assert.equal(firstAppearance.en.get(1039).start,'2024-12-03 07:30');
  assert.equal(firstAppearance.en.get(1025).type,'开服');
  assert.equal(historyFor(1025,'en').find(row=>row.type==='首期').start.slice(0,10),'2024-12-26');
  assert.equal(firstAppearance.en.get(1043).start,'2025-07-03');
  assert.equal(firstAppearance.cn.get(1091).preview,true);
  assert.equal(firstAppearance.en.get(1091),undefined);
  assert.ok(historyFor(1039,'cn').some(row=> row.type==='复刻'));
  assert.deepEqual(historyFor(9999,'cn'),[]);
});

test('both directions leave unknown dates and previews after confirmed releases in the selected region', () => {
  for (const [order,region,sign] of [['latest','cn',-1],['earliest','cn',1],['globalLatest','en',-1],['globalEarliest','en',1]]) {
    const list = [...characters,{id:9900,name:'test'}].sort((a,b)=>compareDolls(a,b,order));
    let unknown = false, previous;
    for (const entry of list) {
      const first = firstAppearance[region].get(entry.id);
      if (!first || first.preview) {unknown = true; continue;}
      assert.equal(unknown,false);
      const day = first.start.slice(0,10);
      if (previous) assert.ok(sign*day.localeCompare(previous)>=0);
      previous=day;
    }
  }
});

test('one reviewed plan keeps grade and omits owned and duplicate costumes', () => {
  const gun = {gunId:1015, level:38, loveLevel:5};
  const available = [1101500,1101501,1101502].map(id=>({id,gunId:1015}));
  const plan = change=>planDoll(42,1015,{...dollDefaults(gun),...change},gun,available,new Set([1101500]));
  assert.deepEqual(plan({}),[]);
  assert.deepEqual(plan({skins:[1101500,1101501,1101501]}),[{path:'accounts/42/costumes',body:{costumeId:1101501}}]);
  const combined = plan({level:'60',skins:[1101501,1101502],changeBond:true,bond:'8',helix:true});
  assert.deepEqual(combined.map(c=>c.path.split('/').pop()),['characters','costumes','costumes','love-max','helix-max']);
  assert.deepEqual(combined[0].body,{gunId:1015,level:60});
  assert.equal(plan({segment:'0'})[0].body.segment,0);
  assert.equal(plan({segment:'6'})[0].body.segment,6);
  for (const invalid of [{skins:[1101501,1100100]},{changeBond:true,bond:'10'},{level:''},{segment:'7'}]) {
    assert.equal(plan({helix:true,...invalid}),undefined);
  }
  assert.equal(planDoll(42,1001,dollDefaults(gun),gun,[],new Set()),undefined);
  assert.deepEqual(planDoll(42,1001,dollDefaults(),undefined,[],new Set())[0].body,{gunId:1001,level:1,segment:0});
});

test('weapon references are explicit, including shared weapons, imprints and generic models', () => {
  const catalog = JSON.parse(readFileSync(new URL('../src/data/gm-catalog.json', import.meta.url),'utf8'));
  for (const w of catalog.weapons) {
    const row = weapons.get(w.id);
    assert.ok([3,4,5].includes(row.rank));
    for (const link of row.links) assert.equal(roster.get(link.doll).weapon,row.type);
  }
  assert.equal(imprints.get(1015),'莫洛12');
  assert.equal(imprints.has(1088),false);
  assert.equal(acceptsWeapon(11016,{relation:'专属',rank:'5',owner:'1015',type:'霰弹枪'}),true);
  assert.equal(acceptsWeapon(11016,{relation:'初始'}),false);
  assert.equal(acceptsWeapon(11016,{owner:'1017'}),false);
  assert.equal(acceptsWeapon(10001,{relation:'通用'}),true);
  assert.equal(acceptsWeapon(11008,{owner:'1009'}),true);
  assert.equal(acceptsWeapon(11008,{owner:'1084'}),true);
  assert.equal(acceptsWeapon(999999,{rank:'4'}),false);
  assert.equal(acceptsWeapon(999999,{}),true);
  assert.ok(equipmentKeywords('characters',1090).includes('Kar98K'));
});

test('wardrobe facets stay tied to the right GM costume and search includes theme and parts', () => {
  const catalog = JSON.parse(readFileSync(new URL('../src/data/gm-catalog.json', import.meta.url),'utf8'));
  for (const c of catalog.costumes) {
    if (c.name === '测试人员') assert.equal(outfits.has(c.id),false);
    else assert.equal(outfits.has(c.id),true);
  }
  assert.ok(acceptsOutfit(1100101,{kind:'制式衣装',grade:'4',cut:'战术装',style:'兔耳',route:'限时'}));
  assert.ok(!acceptsOutfit(1100101,{season:'夏日'}));
  assert.ok(!acceptsOutfit(1100101,{parts:'可换部件'}));
  assert.ok(acceptsOutfit(1100200,{kind:'未收录'}));
  assert.ok(acceptsOutfit(1109100,{kind:'默认衣装'}));
  for (const row of outfits.values()) {
    assert.equal(equipmentKeywords('costumes',row.id).includes('可换部件'),row.parts);
  }
  for (const sort of ['cheap','expensive']) assert.ok(compareEquipment({id:1100101},{id:1100100},sort)<0);
});

import {dollExtras,signatures} from '../src/components/localEquipment.ts';
test('outfit tiers, regional dates and historical prices are independent',()=>{
  const row = outfits.get(1102101);
  assert.deepEqual([row.grade,row.cn,row.en,row.cny,row.sale,row.usd],[4,'2024-11-19','2025-03-20',88,68,12.99]);
  assert.equal(outfits.get(1100101).cn,'2023-12-25');
  assert.equal(outfits.get(1100103).cn,undefined);
  for (const o of outfits.values()) {
    assert.ok(!('quality' in o));
    if (o.grade) assert.ok([1,4,5,6,8,9].includes(o.grade));
    if (o.cny) assert.ok(o.routes.includes('商城直购'));
    if (o.sale) assert.ok(o.sale<o.cny);
    if (o.usd) assert.ok(o.en);
    if (o.cn) assert.ok(o.cnSource);
    for(const d of [o.cn,o.en].filter(Boolean))assert.equal(new Date(d).toISOString().slice(0,10),d);
  }
});
import {signatureUpgrade,rewardLimit} from '../src/components/localOpsModel.ts';

test('all links resolve in bundled GM metadata without re-granting dolls or fixed keys',()=>{
  const catalog=JSON.parse(readFileSync(new URL('../src/data/gm-catalog.json',import.meta.url),'utf8'));
  const ids=new Set(catalog.items.map(x=>x.id));
  assert.equal(signatures.size,62);
  assert.equal(dollExtras.size,72);
  let furniture=0;
  for(const [id,groups] of dollExtras){
    assert.ok(catalog.characters.some(d=>d.id===id));
    const all=Object.values(groups).flat();
    assert.equal(all.length,new Set(all).size);
    for(const key of all)assert.ok(ids.has(key)&&key!==id);
    for(const key of groups.key??[])assert.ok(key>=900000);
    for(const key of groups.skin??[])assert.ok(catalog.weaponSkins.some(s=>s.id===key));
    furniture+=(groups.furniture??[]).length;
  }
  assert.equal(furniture,33);
  const n=dollExtras.get(1055);
  assert.deepEqual(n.frame,[24079,24136]);
  assert.deepEqual(n.title,[23076,23111]);
  assert.deepEqual(n.attachment,[7331215]);
  assert.deepEqual(n.skin,[4333225]);
  assert.deepEqual(n.gift,[121073,121074,121075,121076,300079]);
  assert.equal(n.furniture,undefined);
  assert.equal(signatures.get(1055),10553);
});

test('only explicit related rewards may be granted, with independent quantities and a single signature',()=>{
  const gun={gunId:1055,level:1,loveLevel:2};
  const group=(key,id,owned=false)=>({key,rows:[{entry:{id},max:rewardLimit(key),owned}]});
  const opts={id:1055,signature:{id:10553},groups:[group('frame',24079),group('core',4055),group('gift',300079),group('skin',4333225),group('attachment',7331215),group('avatar',21126,true)]};
  const plan=(params,options=opts)=>planDoll(42,1055,{...dollDefaults(gun),...params},gun,[],new Set(),options);
  assert.deepEqual(plan({}),[]);
  for(const tier of [1,2,3,4,5]) {
    const entries=plan({tier,rewards:{24079:'1',4055:'7',300079:'3',4333225:'1',7331215:'1'}});
    assert.equal(entries.length,6);
    assert.equal(entries[0].signature.tier,tier);
    assert.deepEqual(entries.map(x=>x.body),[{weaponId:10553,count:1},{itemId:24079,count:1},{itemId:4055,count:7},{itemId:300079,count:3},{skinId:4333225},{itemId:7331215,count:1}]);
  }
  for(const tier of [-1,6,1.1,NaN])assert.equal(plan({tier}),undefined);
  for(const rewards of [{24079:'2'},{1:'3'},{4055:'0'},{4055:'2.5'},{4055:'1000001'},{4055:''},{21126:'1'},{4333225:'2'}])assert.equal(plan({rewards}),undefined);
  assert.equal(plan({tier:1},{...opts,id:1015}),undefined);
  assert.equal(plan({tier:1},{...opts,signature:undefined}),undefined);
});

test('a new signature must be unique, fresh, and unassigned',()=>{
 const old={id:33,weaponId:10553,level:1,gunId:0},fresh={...old,id:34};
 const snap=(weapons,uid=42)=>({account:{uid},inventory:{weapons}});
 const check=(after,tier=5)=>signatureUpgrade(42,{weaponId:10553,tier},snap([old]),after);
 assert.deepEqual(check(snap([fresh,old])),{path:'accounts/42/weapons/34/stats',body:{level:1,breakTimes:5}});
 for(const after of [snap([]),snap([old]),snap([old,fresh],41),snap([old,fresh,{...fresh,id:35}]),snap([fresh,fresh]),snap([old,old]),
    ...[{level:2},{gunId:1055},{id:0},{weaponId:999}].map(p=>snap([old,{...fresh,...p}]))])assert.equal(check(after),undefined);
 for(const tier of [0,1,6])assert.equal(check(snap([fresh,old]),tier),undefined);
});
